using System;
using System.Collections.Generic;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public sealed class ConversationThoughts
{
    private readonly TimeProvider _clock;

    private readonly Func<(ChatBubble Panel, ConversationNote Note)> _pondering;

    private readonly Dictionary<string, Opened> _calls = new(StringComparer.Ordinal);

    private readonly Dictionary<string, Thought> _thoughts = new(StringComparer.Ordinal);

    public ConversationThoughts(
        TimeProvider clock,
        Func<(ChatBubble Panel, ConversationNote Note)> pondering)
    {
        _clock = clock;
        _pondering = pondering;
    }

    public void Track(string callId, ChatBubble panel, ConversationNote activity)
    {
        if (callId.Length == 0)
        {
            return;
        }

        _calls[callId] = new Opened(panel, activity);
    }

    public void Think(string callId, string domainKey, string delta)
    {
        if (delta.Length == 0)
        {
            return;
        }

        Thought? thought = callId.Length == 0 ? Direct(domainKey) : Note(callId, domainKey);

        if (thought is null)
        {
            return;
        }

        thought.Step.Append(delta);

        if (!thought.Timed)
        {
            return;
        }

        DateTimeOffset now = _clock.GetUtcNow();

        thought.Since ??= now;
        thought.Last = now;

        Measured(thought);
    }

    public void Rest()
    {
        foreach (Thought thought in _thoughts.Values)
        {
            if (thought.Since is not { } since || thought.Last is not { } last)
            {
                continue;
            }

            thought.Spent += last - since;
            thought.Since = null;
            thought.Last = null;
        }
    }

    public void Seal(string callId)
    {
        if (callId.Length == 0 || !_calls.ContainsKey(callId))
        {
            return;
        }

        foreach (string key in Keyed(callId))
        {
            if (_thoughts.TryGetValue(key, out Thought? thought))
            {
                Sealed(thought);
            }
        }
    }

    public void Flush()
    {
        foreach (Thought thought in _thoughts.Values)
        {
            Sealed(thought);
        }
    }

    public void Clear()
    {
        Flush();

        _thoughts.Clear();
        _calls.Clear();
    }

    private Thought? Note(string callId, string domainKey)
    {
        if (domainKey.Length == 0)
        {
            return null;
        }

        string key = Key(callId, domainKey);

        if (_thoughts.TryGetValue(key, out Thought? standing))
        {
            return standing;
        }

        if (!_calls.TryGetValue(callId, out Opened? opened))
        {
            return null;
        }

        Thought thought = Started(opened.Panel, opened.Activity, domainKey, timed: false);

        _thoughts[key] = thought;

        return thought;
    }

    private Thought? Direct(string domainKey)
    {
        if (domainKey.Length == 0)
        {
            return null;
        }

        string key = Key(string.Empty, domainKey);

        (ChatBubble panel, ConversationNote activity) = _pondering();

        if (_thoughts.TryGetValue(key, out Thought? standing))
        {
            if (ReferenceEquals(standing.Panel, panel))
            {
                return standing;
            }

            Sealed(standing);
        }

        panel.MarkThinking();
        activity.Thought = true;

        Thought thought = Started(panel, activity, domainKey, timed: true);

        _thoughts[key] = thought;

        return thought;
    }

    private Thought Started(ChatBubble panel, ConversationNote activity, string domainKey, bool timed)
    {
        ChatStep step = new(
            ChatStepKind.Note,
            header: ConversationBubbles.Pondered(domainKey),
            clock: _clock,
            iconKey: IconKeys.Think);

        ConversationNoteStep noted = new()
        {
            Kind = ConversationStepKinds.Note,
            Name = domainKey
        };

        panel.Steps.Add(step);
        activity.Steps.Add(noted);

        return new Thought(step, noted, panel) { Timed = timed };
    }

    private IReadOnlyList<string> Keyed(string callId)
    {
        string prefix = callId + "\u0001";
        List<string> keys = [];

        foreach (string key in _thoughts.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private static string Key(string callId, string domainKey)
    {
        return string.Concat(callId, "\u0001", domainKey);
    }

    private static void Sealed(Thought thought)
    {
        thought.Step.Done();
        thought.Noted.Body = thought.Step.Body;

        if (thought.Timed)
        {
            Measured(thought);

            thought.Step.Suffix = ChatText.SummarySeconds(thought.Step.Seconds);
        }
    }

    private static void Measured(Thought thought)
    {
        TimeSpan burst = thought.Since is { } since && thought.Last is { } last ? last - since : TimeSpan.Zero;

        int seconds = (int)Math.Round((thought.Spent + burst).TotalSeconds, MidpointRounding.AwayFromZero);

        thought.Step.Seconds = seconds;
        thought.Noted.Seconds = seconds;
    }

    private sealed record Opened(ChatBubble Panel, ConversationNote Activity);

    private sealed record Thought(ChatStep Step, ConversationNoteStep Noted, ChatBubble Panel)
    {
        public bool Timed { get; init; }

        public DateTimeOffset? Since { get; set; }

        public DateTimeOffset? Last { get; set; }

        public TimeSpan Spent { get; set; }
    }
}
