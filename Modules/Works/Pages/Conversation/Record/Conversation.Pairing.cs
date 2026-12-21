using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record ConversationIdentity(int Index, string Id);

public sealed record ConversationHole(string BeforeId, IReadOnlyList<ConversationNote> Notes);

public sealed class ConversationPairs
{
    public IReadOnlyList<ConversationIdentity> Identities { get; init; } = [];

    public IReadOnlyList<ConversationHole> Holes { get; init; } = [];

    public bool Anchored { get; init; }

    public bool Behind { get; init; }

    public int Realigned { get; init; }

    public static ConversationPairs Empty { get; } = new();

    public bool Healed => Identities.Count > 0;

    public void Apply(IReadOnlyList<ConversationNote> notes)
    {
        foreach (ConversationIdentity identity in Identities)
        {
            if (identity.Index >= 0 && identity.Index < notes.Count)
            {
                notes[identity.Index].Id = identity.Id;
            }
        }
    }

    public IReadOnlyList<GenerationGap> Gaps()
    {
        List<GenerationGap> gaps = [];

        foreach (ConversationHole hole in Holes)
        {
            List<GenerationMessage> spoken = [];

            foreach (GenerationMessage message in ConversationOutbound.Replayable(hole.Notes))
            {
                if (message.Role == GenerationRoles.User)
                {
                    spoken.Add(message);
                }
                else if (message.Body.Length > 0)
                {
                    spoken.Add(message with { Steps = [] });
                }
            }

            if (spoken.Exists(message => message.Role == GenerationRoles.User))
            {
                gaps.Add(new GenerationGap(hole.BeforeId, spoken));
            }
        }

        return gaps;
    }
}

public static class ConversationPairing
{
    private sealed class DisplayTurn
    {
        public int UserIndex { get; init; } = -1;

        public List<int> Answers { get; } = [];

        public List<ConversationNote> Notes { get; } = [];

        public int Matched { get; set; } = -1;
    }

    private sealed class HistoryTurn
    {
        public GenerationMessage Spoken { get; init; } = new(GenerationRoles.User, string.Empty);

        public List<GenerationMessage> Answers { get; } = [];

        public bool Taken { get; set; }
    }

    public static ConversationPairs Pair(
        IReadOnlyList<ConversationNote> notes,
        IReadOnlyList<GenerationMessage> history)
    {
        List<DisplayTurn> display = Displayed(notes);
        List<HistoryTurn> remembered = Remembered(history);

        if (display.Count == 0 || remembered.Count == 0)
        {
            return ConversationPairs.Empty;
        }

        Anchor(notes, display, remembered);
        Fill(notes, display, remembered);

        HashSet<string> known = new(
            history.Where(message => message.Id.Length > 0).Select(message => message.Id),
            StringComparer.Ordinal);

        List<ConversationIdentity> identities = [];
        int realigned = 0;

        foreach (DisplayTurn turn in display)
        {
            if (turn.Matched < 0)
            {
                realigned += Named(notes, turn, known, identities);

                continue;
            }

            HistoryTurn paired = remembered[turn.Matched];

            realigned += Claim(notes, turn.UserIndex, paired.Spoken.Id, identities);
            realigned += Answered(notes, turn, paired, identities);
        }

        int last = display.FindLastIndex(turn => turn.Matched >= 0);

        return new ConversationPairs
        {
            Identities = identities,
            Holes = Holes(display, remembered),
            Anchored = last >= 0,
            Behind = Behind(notes, display, remembered, last),
            Realigned = realigned
        };
    }

    private static int Named(
        IReadOnlyList<ConversationNote> notes,
        DisplayTurn turn,
        HashSet<string> known,
        List<ConversationIdentity> identities)
    {
        int realigned = Owned(notes, turn.UserIndex, known, identities);

        foreach (int index in turn.Answers)
        {
            realigned += Owned(notes, index, known, identities);
        }

        return realigned;
    }

    private static int Owned(
        IReadOnlyList<ConversationNote> notes,
        int index,
        HashSet<string> known,
        List<ConversationIdentity> identities)
    {
        if (index < 0 || index >= notes.Count)
        {
            return 0;
        }

        string standing = notes[index].Id;

        if (standing.Length > 0 && !known.Contains(standing))
        {
            return 0;
        }

        identities.Add(new ConversationIdentity(index, Guid.NewGuid().ToString("N")));

        return standing.Length > 0 ? 1 : 0;
    }

    private static int Claim(
        IReadOnlyList<ConversationNote> notes,
        int index,
        string id,
        List<ConversationIdentity> identities)
    {
        if (index < 0 || index >= notes.Count || string.Equals(notes[index].Id, id, StringComparison.Ordinal))
        {
            return 0;
        }

        identities.Add(new ConversationIdentity(index, id));

        return notes[index].Id.Length > 0 ? 1 : 0;
    }

    private static int Answered(
        IReadOnlyList<ConversationNote> notes,
        DisplayTurn turn,
        HistoryTurn paired,
        List<ConversationIdentity> identities)
    {
        List<GenerationMessage> open = [.. paired.Answers];
        List<int> pending = [];
        int realigned = 0;

        foreach (int index in turn.Answers)
        {
            ConversationNote note = notes[index];

            GenerationMessage? said =
                open.FirstOrDefault(answer => Same(note.Body, answer.Body) && Owns(note, answer))
                ?? open.FirstOrDefault(answer => Same(note.Body, answer.Body));

            if (said is null)
            {
                pending.Add(index);

                continue;
            }

            open.Remove(said);

            realigned += Claim(notes, index, said.Id, identities);
        }

        List<int> unclaimed = [];

        foreach (int index in pending)
        {
            GenerationMessage? owned = open.FirstOrDefault(answer => Owns(notes[index], answer));

            if (owned is null)
            {
                unclaimed.Add(index);

                continue;
            }

            open.Remove(owned);

            realigned += Claim(notes, index, owned.Id, identities);
        }

        if (unclaimed.Count == 1 && open.Count == 1)
        {
            return realigned + Claim(notes, unclaimed[0], open[0].Id, identities);
        }

        foreach (int index in unclaimed)
        {
            if (notes[index].Id.Length > 0)
            {
                identities.Add(new ConversationIdentity(index, string.Empty));

                realigned++;
            }
        }

        return realigned;
    }

    private static bool Owns(ConversationNote note, GenerationMessage answer)
    {
        return answer.Id.Length > 0 && string.Equals(answer.Id, note.Id, StringComparison.Ordinal);
    }

    private static void Anchor(
        IReadOnlyList<ConversationNote> notes,
        List<DisplayTurn> display,
        List<HistoryTurn> remembered)
    {
        int floor = -1;

        foreach (DisplayTurn turn in display)
        {
            string id = notes[turn.UserIndex].Id;

            if (id.Length == 0)
            {
                continue;
            }

            int found = remembered.FindIndex(
                floor + 1,
                candidate => string.Equals(candidate.Spoken.Id, id, StringComparison.Ordinal));

            if (found < 0 || !Spoken(notes[turn.UserIndex], remembered[found].Spoken))
            {
                continue;
            }

            turn.Matched = found;
            remembered[found].Taken = true;
            floor = found;
        }
    }

    private static void Fill(
        IReadOnlyList<ConversationNote> notes,
        List<DisplayTurn> display,
        List<HistoryTurn> remembered)
    {
        int floor = -1;

        for (int index = 0; index < display.Count; index++)
        {
            DisplayTurn turn = display[index];

            if (turn.Matched >= 0)
            {
                floor = turn.Matched;

                continue;
            }

            int ceiling = Ceiling(display, index, remembered.Count);

            for (int candidate = floor + 1; candidate < ceiling; candidate++)
            {
                if (remembered[candidate].Taken
                    || !Spoken(notes[turn.UserIndex], remembered[candidate].Spoken))
                {
                    continue;
                }

                turn.Matched = candidate;
                remembered[candidate].Taken = true;
                floor = candidate;

                break;
            }
        }
    }

    private static int Ceiling(List<DisplayTurn> display, int index, int total)
    {
        for (int ahead = index + 1; ahead < display.Count; ahead++)
        {
            if (display[ahead].Matched >= 0)
            {
                return display[ahead].Matched;
            }
        }

        return total;
    }

    private static IReadOnlyList<ConversationHole> Holes(
        List<DisplayTurn> display,
        List<HistoryTurn> remembered)
    {
        if (!display.Exists(turn => turn.Matched >= 0))
        {
            return [];
        }

        List<ConversationHole> holes = [];
        List<ConversationNote> pending = [];

        foreach (DisplayTurn turn in display)
        {
            if (turn.Matched < 0)
            {
                pending.AddRange(turn.Notes);

                continue;
            }

            if (pending.Count > 0)
            {
                string anchor = remembered[turn.Matched].Spoken.Id;

                if (anchor.Length > 0)
                {
                    holes.Add(new ConversationHole(anchor, [.. pending]));
                }

                pending.Clear();
            }
        }

        if (pending.Count > 0)
        {
            holes.Add(new ConversationHole(string.Empty, [.. pending]));
        }

        return holes;
    }

    private static bool Behind(
        IReadOnlyList<ConversationNote> notes,
        List<DisplayTurn> display,
        List<HistoryTurn> remembered,
        int last)
    {
        if (last < 0)
        {
            return false;
        }

        int tail = display[last].Matched;

        if (tail < remembered.Count - 1)
        {
            return true;
        }

        HistoryTurn paired = remembered[tail];

        if (paired.Answers.Count == 0)
        {
            return false;
        }

        string spoken = paired.Answers[^1].Body;

        return spoken.Length > 0
            && !display[last].Answers.Exists(index => Same(notes[index].Body, spoken));
    }

    private static List<DisplayTurn> Displayed(IReadOnlyList<ConversationNote> notes)
    {
        List<DisplayTurn> display = [];
        DisplayTurn? open = null;

        for (int index = 0; index < notes.Count; index++)
        {
            ConversationNote note = notes[index];

            if (note.Kind == ConversationNoteKinds.User)
            {
                open = new DisplayTurn { UserIndex = index };

                open.Notes.Add(note);
                display.Add(open);

                continue;
            }

            if (open is null)
            {
                continue;
            }

            open.Notes.Add(note);

            if (note.Kind == ConversationNoteKinds.Assistant && note.Body.Length > 0)
            {
                open.Answers.Add(index);
            }
        }

        return display;
    }

    private static List<HistoryTurn> Remembered(IReadOnlyList<GenerationMessage> history)
    {
        List<HistoryTurn> remembered = [];
        HistoryTurn? open = null;

        foreach (GenerationMessage message in history)
        {
            if (message.Role == GenerationRoles.User)
            {
                open = new HistoryTurn { Spoken = message };

                remembered.Add(open);

                continue;
            }

            if (open is null || message.Role != GenerationRoles.Assistant || message.Body.Length == 0)
            {
                continue;
            }

            open.Answers.Add(message);
        }

        return remembered;
    }

    private static bool Spoken(ConversationNote note, GenerationMessage message)
    {
        if (note.Attachments.Count == 0)
        {
            return Same(note.Body, message.Body);
        }

        string body = Norm(message.Body);
        string shown = Norm(note.Body);
        int split = shown.LastIndexOf('\n');
        string said = split < 0 ? string.Empty : shown[..split].TrimEnd();

        if (said.Length > 0 && !body.StartsWith(said, StringComparison.Ordinal))
        {
            return false;
        }

        return note.Attachments.All(attachment =>
            attachment.Text.Trim().Length == 0
            || body.Contains(Norm(attachment.Text), StringComparison.Ordinal));
    }

    private static bool Same(string left, string right)
    {
        return string.Equals(Norm(left), Norm(right), StringComparison.Ordinal);
    }

    private static string Norm(string text)
    {
        return text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();
    }
}
