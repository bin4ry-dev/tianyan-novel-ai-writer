using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed class ConversationReplay
{
    private readonly ObservableCollection<ChatBubble> _messages;

    private readonly List<ConversationNote> _notes;

    private readonly ConversationBubbles _bubbles;

    private readonly TimeProvider _clock;

    private readonly Func<ConversationThinkingStance> _stance;

    public ConversationReplay(
        ObservableCollection<ChatBubble> messages,
        List<ConversationNote> notes,
        ConversationBubbles bubbles,
        TimeProvider clock,
        Func<ConversationThinkingStance>? stance = null)
    {
        _messages = messages;
        _notes = notes;
        _bubbles = bubbles;
        _clock = clock;
        _stance = stance ?? (() => ConversationThinkingStance.Reasons);
    }

    public void Render(string workId, GenerationHistory history, string? domainKey = null)
    {
        ConversationCard? card = domainKey is { Length: > 0 } carrier
            ? _bubbles.OpenedFor(workId, carrier)
            : null;

        bool suppress = card is not null;

        List<GenerationMessage> run = [];

        foreach (GenerationMessage message in history.Messages)
        {
            if (message.Role == GenerationRoles.User)
            {
                Rendered(workId, run, suppress, domainKey);
                run.Clear();

                _messages.Add(_bubbles.Said(
                    message.Body,
                    message.Mentions,
                    message.Id,
                    ConversationBubbles.Moment(message.CreatedAt)));

                _notes.Add(new ConversationNote
                {
                    Kind = ConversationNoteKinds.User,
                    Id = message.Id,
                    Body = message.Body,
                    At = message.CreatedAt,
                    Mentions = [.. message.Mentions]
                });

                continue;
            }

            if (message.Role == GenerationRoles.Assistant || message.Diagnostic is not null)
            {
                run.Add(message);
            }
        }

        Rendered(workId, run, suppress, domainKey);

        if (card is not null)
        {
            _messages.Add(card.Bubble);
            _notes.Add(card.Note);
        }
    }

    private void Rendered(
        string workId,
        IReadOnlyList<GenerationMessage> run,
        bool suppress = false,
        string? domainKey = null)
    {
        if (run.Count == 0)
        {
            return;
        }

        int answer = -1;

        for (int index = 0; index < run.Count; index++)
        {
            if (WorkProseText.Display(run[index].Body, domainKey).Length > 0)
            {
                answer = index;
            }
        }

        ChatBubble panel = Panel(run[0].CreatedAt);
        ConversationNote activity = Activity(run[0].CreatedAt);
        Dictionary<string, ConversationCard> cards = new(StringComparer.Ordinal);
        bool led = false;
        bool calledTools = false;
        bool domainCalled = false;

        void Close()
        {
            bool introduces = !led && !suppress && answer >= 0;

            if (panel.Unthought && (panel.Steps.Count > 0 || introduces))
            {
                ConversationThinkingStance stance = _stance();

                panel.Withhold(ConversationBubbles.Withheld(stance), 0);

                activity.Withheld = stance.ToString();
            }

            panel.Reasoned();

            if (panel.Steps.Count == 0 && panel.Body.Length == 0)
            {
                return;
            }

            led = true;

            _messages.Add(panel);
            _notes.Add(activity);
        }

        for (int index = 0; index < run.Count; index++)
        {
            GenerationMessage message = run[index];

            if (message.Reasoning.Length > 0)
            {
                panel.MarkThinking();
                panel.Steps.Add(ConversationBubbles.Recalled(message.Reasoning, message.ThoughtSeconds));

                activity.Thought = true;
                activity.Steps.Add(new ConversationNoteStep
                {
                    Kind = ConversationStepKinds.Note,
                    Body = message.Reasoning,
                    Seconds = message.ThoughtSeconds
                });
            }

            if (!suppress && message.Body.Length > 0 && index != answer)
            {
                panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: message.Body) { Plain = true });

                activity.Steps.Add(new ConversationNoteStep
                {
                    Kind = ConversationStepKinds.Note,
                    Body = message.Body,
                    Plain = true
                });
            }

            foreach (GenerationStep step in message.Steps)
            {
                calledTools = true;

                bool searched = step.Kind == GenerationStepKind.Search;
                string asked = searched
                    ? string.Empty
                    : ConversationBubbles.ToolAsk(step.Name, step.Arguments, string.Empty);

                if (searched)
                {
                    panel.Search(
                        step.Keywords,
                        step.Body,
                        busy: false,
                        ConversationBubbles.ToolIcon(WebTools.Search));
                }
                else
                {
                    panel.Call(
                        ConversationBubbles.ToolName(step.Name),
                        step.Body,
                        busy: false,
                        ConversationBubbles.ToolIcon(step.Name),
                        asked);
                }

                activity.Steps.Add(new ConversationNoteStep
                {
                    Kind = searched ? ConversationStepKinds.Search : ConversationStepKinds.Tool,
                    Name = step.Name,
                    Keywords = [.. step.Keywords],
                    Arguments = step.Arguments,
                    Summary = asked,
                    Body = step.Body
                });

                if (WorkDomains.Find(step.Name) is null)
                {
                    continue;
                }

                domainCalled = true;

                if (step.Entries.Count == 0)
                {
                    continue;
                }

                if (cards.TryGetValue(step.Name, out ConversationCard? open))
                {
                    _bubbles.Widen(open, workId, step.Entries, 0);

                    continue;
                }

                Close();

                ConversationCard opened = _bubbles.Opened(workId, step.Name, step.Entries, 0);

                _messages.Add(opened.Bubble);
                _notes.Add(opened.Note);

                cards[step.Name] = opened;

                panel = Panel(message.CreatedAt);
                activity = Activity(message.CreatedAt);
            }
        }

        Close();

        bool domainEmpty = domainCalled && cards.Count == 0;

        if (!suppress && answer >= 0)
        {
            GenerationMessage last = run[answer];

            _messages.Add(_bubbles.Replied(
                last.Body,
                last.Mentions,
                last.Id,
                !led,
                ConversationBubbles.Moment(last.CreatedAt),
                domainKey));

            _notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.Assistant,
                Id = last.Id,
                Body = last.Body,
                At = last.CreatedAt,
                ShowsName = !led,
                Mentions = [.. last.Mentions]
            });
        }

        bool diagnosed = false;

        foreach (GenerationMessage message in run)
        {
            if (message.Diagnostic is not { } diagnostic)
            {
                continue;
            }

            diagnosed = true;
            string packed = GenerationDiagnostics.Pack(diagnostic);
            _messages.Add(_bubbles.Noticed(ConversationNoticeKeys.Diagnostic, detail: packed));
            _notes.Add(_bubbles.NoticeNote(ConversationNoticeKeys.Diagnostic, packed));
        }

        if (diagnosed)
        {
            return;
        }

        if (domainEmpty)
        {
            string packed = GenerationDiagnostics.Pack(new(GenerationCause.NoResult));
            _messages.Add(_bubbles.Noticed(ConversationNoticeKeys.Diagnostic, detail: packed));
            _notes.Add(_bubbles.NoticeNote(ConversationNoticeKeys.Diagnostic, packed));
        }
        else if (!suppress && answer < 0 && calledTools && cards.Count == 0)
        {
            string packed = GenerationDiagnostics.Pack(new(GenerationCause.NoReply));
            _messages.Add(_bubbles.Noticed(ConversationNoticeKeys.Diagnostic, detail: packed));
            _notes.Add(_bubbles.NoticeNote(ConversationNoticeKeys.Diagnostic, packed));
        }
    }

    private ChatBubble Panel(DateTimeOffset at)
    {
        return new ChatBubble(
            ChatBubbleKind.Reasoning,
            _clock,
            ChatText.Reasoning,
            started: ConversationBubbles.Moment(at));
    }

    private static ConversationNote Activity(DateTimeOffset at)
    {
        return new ConversationNote
        {
            Kind = ConversationNoteKinds.Activity,
            At = at
        };
    }

    public ConversationPairs Reconcile(IReadOnlyList<GenerationMessage> history)
    {
        ConversationPairs pairs = ConversationPairing.Pair(_notes, history);

        pairs.Apply(_notes);

        Identify();

        return pairs;
    }

    private void Identify()
    {
        int slot = 0;

        foreach (ChatBubble bubble in _messages)
        {
            if (bubble.Kind != ChatBubbleKind.User && bubble.Kind != ChatBubbleKind.Assistant)
            {
                continue;
            }

            while (slot < _notes.Count && !Spoken(_notes[slot].Kind))
            {
                slot++;
            }

            if (slot >= _notes.Count)
            {
                break;
            }

            if (Mirrors(_notes[slot], bubble))
            {
                bubble.Id = _notes[slot].Id;
            }

            slot++;
        }
    }

    private static bool Spoken(string kind)
    {
        return kind == ConversationNoteKinds.User || kind == ConversationNoteKinds.Assistant;
    }

    private static bool Mirrors(ConversationNote note, ChatBubble bubble)
    {
        string kind = bubble.Kind == ChatBubbleKind.User
            ? ConversationNoteKinds.User
            : ConversationNoteKinds.Assistant;

        return note.Kind == kind && string.Equals(note.Body, bubble.Body, StringComparison.Ordinal);
    }
}
