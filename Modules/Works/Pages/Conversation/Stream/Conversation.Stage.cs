using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public enum ConversationThinkingStance
{
    Reasons,
    NoTier
}

public sealed class ConversationStage
{
    private readonly ObservableCollection<ChatBubble> _messages;

    private readonly List<ConversationNote> _notes;

    private readonly TimeProvider _clock;

    private readonly Func<bool> _actionable;

    private readonly Func<ConversationThinkingStance> _stance;

    private ChatBubble? _streaming;

    private ChatBubble? _skeleton;

    private ChatBubble? _reasoning;

    private ChatStep? _note;

    private ConversationNote? _streamingNote;

    private ConversationNote? _reasoningNote;

    private ConversationNoteStep? _thinkingStep;

    private ChatStep? _thought;

    private ConversationNoteStep? _thoughtStep;

    private string _blank = string.Empty;

    private string _messageId = string.Empty;

    private DateTimeOffset _spokenAt;

    private DateTimeOffset _askedAt;

    private DateTimeOffset _openedAt;

    private ChatBubble? _lead;

    private ConversationNote? _leadNote;

    private bool _panelled;

    private bool _led;

    public ConversationStage(
        ObservableCollection<ChatBubble> messages,
        List<ConversationNote> notes,
        TimeProvider clock,
        Func<bool> actionable,
        Func<ConversationThinkingStance>? stance = null)
    {
        _messages = messages;
        _notes = notes;
        _clock = clock;
        _actionable = actionable;
        _stance = stance ?? (() => ConversationThinkingStance.Reasons);
    }

    public void Speak(string delta, string messageId)
    {
        Arrived(messageId);

        _blank = string.Empty;

        if (delta.Length > 0 && Interrupted())
        {
            Narrated();
        }

        if (_streaming is null && _reasoning is not null)
        {
            if (delta.Length == 0)
            {
                return;
            }

            SealNote();

            ChatBubble panel = Panel();

            if (!panel.Speaking)
            {
                _spokenAt = _clock.GetUtcNow();
            }

            panel.Speak(delta);

            return;
        }

        if (delta.Length > 0)
        {
            SealNote();
        }

        ChatBubble bubble = Streaming();

        bubble.Append(delta);

        if (_streamingNote is not null)
        {
            _streamingNote.Body = bubble.Body;
        }
    }

    private ChatBubble Streaming()
    {
        if (_streaming is null)
        {
            SealNote();

            _streaming = new ChatBubble(ChatBubbleKind.Assistant, _clock)
            {
                Id = _messageId,
                CanCopy = _actionable(),
                CanDelete = _actionable(),
                ShowsName = _reasoning is null && !_led
            };

            Replace(_streaming);

            _streamingNote = new ConversationNote
            {
                Kind = ConversationNoteKinds.Assistant,
                Id = _messageId,
                At = _clock.GetUtcNow(),
                ShowsName = _streaming.ShowsName
            };

            _notes.Add(_streamingNote);

            if (ReferenceEquals(_lead, _streaming))
            {
                _leadNote = _streamingNote;
            }
        }

        return _streaming;
    }

    public void Think(string delta, string messageId)
    {
        Arrived(messageId);

        if (delta.Length == 0)
        {
            return;
        }

        if (_note is null && string.IsNullOrWhiteSpace(delta))
        {
            _blank += delta;

            return;
        }

        if (Interrupted())
        {
            Narrated();
        }

        ChatBubble panel = _streaming is null ? Panel() : Ahead();

        panel.MarkThinking();

        ConversationNote note = Panelled();

        note.Thought = true;

        if (_note is null)
        {
            if (_thought is not null && _thoughtStep is not null)
            {
                _note = _thought;
                _thinkingStep = _thoughtStep;
            }
            else
            {
                _note = new ChatStep(
                    ChatStepKind.Note,
                    header: ChatText.Thought,
                    clock: _clock,
                    iconKey: IconKeys.Think);

                panel.Steps.Add(_note);

                _thinkingStep = new ConversationNoteStep { Kind = ConversationStepKinds.Note };

                note.Steps.Add(_thinkingStep);

                _thought = _note;
                _thoughtStep = _thinkingStep;
            }

            if (_blank.Length > 0)
            {
                _note.Append(_blank);
            }
        }

        _blank = string.Empty;

        _note.Append(delta);
    }

    public void Noted()
    {
        if (_note is null || _thinkingStep is null)
        {
            return;
        }

        _note.Done();

        _thinkingStep.Body = _note.Body;
    }

    public ChatBubble Thinking()
    {
        Narrated();

        return Panel();
    }

    public (ChatBubble Panel, ConversationNote Note) Pondering()
    {
        if (_reasoning is { } standing && _reasoningNote is { } noted)
        {
            return (standing, noted);
        }

        Narrated();

        ChatBubble panel = Panel();

        return (panel, _reasoningNote!);
    }

    private ChatBubble Panel()
    {
        if (_reasoning is { } standing && _streaming is null && !Last(standing))
        {
            SealNote();
            Close(standing);

            _reasoning = null;
            _reasoningNote = null;
            _thought = null;
            _thoughtStep = null;
        }

        if (_reasoning is null)
        {
            DateTimeOffset started = _skeleton?.Started ?? _clock.GetUtcNow();

            _reasoning = Opened(started);

            Replace(_reasoning);

            _reasoningNote = new ConversationNote
            {
                Kind = ConversationNoteKinds.Activity,
                At = started
            };

            _notes.Add(_reasoningNote);
        }

        return _reasoning;
    }

    private ChatBubble Ahead()
    {
        if (_reasoning is not null || _streaming is not { } streaming)
        {
            return Panel();
        }

        int slot = _messages.IndexOf(streaming);

        if (slot < 0)
        {
            return Panel();
        }

        _reasoning = Opened(streaming.Started);

        _messages.Insert(slot, _reasoning);

        _reasoningNote = new ConversationNote
        {
            Kind = ConversationNoteKinds.Activity,
            At = streaming.Started
        };

        int noted = _streamingNote is null ? -1 : _notes.IndexOf(_streamingNote);

        if (noted < 0)
        {
            _notes.Add(_reasoningNote);
        }
        else
        {
            _notes.Insert(noted, _reasoningNote);
        }

        return _reasoning;
    }

    private ChatBubble Opened(DateTimeOffset started)
    {
        _openedAt = _clock.GetUtcNow();
        _panelled = true;

        return new ChatBubble(
            ChatBubbleKind.Reasoning,
            _clock,
            ChatText.StatusThinking,
            started: started,
            busy: true);
    }

    public ConversationNote Panelled()
    {
        Panel();

        return _reasoningNote!;
    }

    public void Narrated()
    {
        _thought = null;
        _thoughtStep = null;
        _blank = string.Empty;

        if (_reasoning is { Speaking: true } speaking)
        {
            Narrate(speaking, speaking.Hush().Trim());
        }

        if (_streaming is not { } streaming)
        {
            return;
        }

        streaming.Finish();

        string narration = streaming.Body.Trim();
        int slot = _messages.IndexOf(streaming);
        ConversationNote? spoken = _streamingNote;
        int noted = spoken is null ? -1 : _notes.IndexOf(spoken);

        _streaming = null;
        _streamingNote = null;

        if (narration.Length > 0 && _reasoning is null && slot >= 0)
        {
            if (spoken is not null)
            {
                spoken.Body = streaming.Body;
            }

            _led = true;

            return;
        }

        _messages.Remove(streaming);

        if (noted >= 0)
        {
            _notes.RemoveAt(noted);
        }

        if (narration.Length > 0)
        {
            Narrate(_reasoning ?? Panel(), narration);
        }
    }

    private void Narrate(ChatBubble panel, string narration)
    {
        if (narration.Length == 0)
        {
            return;
        }

        SealNote();

        panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: narration) { Plain = true });

        ConversationNote note = ReferenceEquals(panel, _reasoning) && _reasoningNote is not null
            ? _reasoningNote
            : Panelled();

        note.Steps.Add(new ConversationNoteStep
        {
            Kind = ConversationStepKinds.Note,
            Body = narration,
            Plain = true
        });
    }

    public void Settled()
    {
        _thought = null;
        _thoughtStep = null;
        _blank = string.Empty;

        if (_reasoning is { Speaking: true } speaking
            && speaking.Hush() is { } spoken
            && !string.IsNullOrWhiteSpace(spoken))
        {
            Promote(spoken);
        }

        if (_streaming is null)
        {
            return;
        }

        _streaming.Finish();

        if (_streamingNote is not null)
        {
            _streamingNote.Body = _streaming.Body;
        }

        _streaming = null;
        _streamingNote = null;
    }

    private void Promote(string body)
    {
        bool showsName = !_led && (_reasoning is null || !Led(_reasoning));

        ChatBubble answer = new(ChatBubbleKind.Assistant, _clock, body: body, started: _spokenAt)
        {
            Id = _messageId,
            CanCopy = _actionable(),
            CanDelete = _actionable(),
            ShowsName = showsName
        };

        answer.Finish();

        Replace(answer);

        _notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.Assistant,
            Id = _messageId,
            At = _spokenAt,
            Body = body,
            ShowsName = showsName
        });
    }

    private void Close(ChatBubble panel)
    {
        if (Led(panel))
        {
            Withheld(panel);

            _led = true;

            panel.Reasoned();

            return;
        }

        _messages.Remove(panel);

        int noted = _reasoningNote is null || !ReferenceEquals(panel, _reasoning)
            ? -1
            : _notes.IndexOf(_reasoningNote);

        if (noted >= 0)
        {
            _notes.RemoveAt(noted);
        }
    }

    private static bool Led(ChatBubble panel)
    {
        return panel.Steps.Count > 0 || panel.Body.Length > 0;
    }

    private void Withheld(ChatBubble panel)
    {
        ConversationThinkingStance stance = _stance();
        int seconds = Seconds(panel.Started, _openedAt);

        if (!panel.Withhold(ConversationBubbles.Withheld(stance), seconds))
        {
            return;
        }

        if (_reasoningNote is not { } noted || !ReferenceEquals(panel, _reasoning))
        {
            return;
        }

        noted.Withheld = stance.ToString();
        noted.Waited = panel.WaitedSeconds;
    }

    private static int Seconds(DateTimeOffset from, DateTimeOffset to)
    {
        return Math.Max(0, (int)Math.Round((to - from).TotalSeconds, MidpointRounding.AwayFromZero));
    }

    public void Sealed(int seconds)
    {
        if (_thinkingStep is not null)
        {
            _thinkingStep.Seconds += seconds;
        }

        if (_note is not null)
        {
            _note.Seconds += seconds;
            _note.Suffix = ChatText.SummarySeconds(_note.Seconds);
        }

        SealNote();
    }

    public void SealNote()
    {
        Noted();

        _note = null;
        _thinkingStep = null;
    }

    public void Await()
    {
        _skeleton = new ChatBubble(
            ChatBubbleKind.Skeleton,
            _clock,
            ChatText.StatusRunning,
            busy: true);
        _reasoning = null;
        _reasoningNote = null;
        _thought = null;
        _thoughtStep = null;
        _blank = string.Empty;
        _messageId = string.Empty;
        _led = false;
        _lead = null;
        _leadNote = null;
        _panelled = false;
        _askedAt = _skeleton.Started;

        _messages.Add(_skeleton);
    }

    public void Settle()
    {
        Settled();

        Reasoned();

        Introduce();

        Drop();
    }

    private void Introduce()
    {
        if (_panelled
            || _lead is not { Kind: ChatBubbleKind.Assistant, ShowsName: true } lead
            || _leadNote is not { } spoken)
        {
            return;
        }

        int slot = _messages.IndexOf(lead);
        int noted = _notes.IndexOf(spoken);

        if (slot < 0 || noted < 0)
        {
            return;
        }

        ConversationThinkingStance stance = _stance();

        ChatBubble panel = new(ChatBubbleKind.Reasoning, _clock, ChatText.Reasoning, started: _askedAt);

        panel.Withhold(ConversationBubbles.Withheld(stance), Seconds(_askedAt, lead.Started));
        panel.Reasoned();

        _messages.Insert(slot, panel);

        _notes.Insert(noted, new ConversationNote
        {
            Kind = ConversationNoteKinds.Activity,
            At = _askedAt,
            Withheld = stance.ToString(),
            Waited = panel.WaitedSeconds
        });

        lead.ShowsName = false;
        spoken.ShowsName = false;
    }

    private void Reasoned()
    {
        SealNote();

        if (_reasoning is { } panel)
        {
            Close(panel);
        }

        _reasoning = null;
        _reasoningNote = null;
        _thought = null;
        _thoughtStep = null;
    }

    public void Drop()
    {
        if (_skeleton is null)
        {
            return;
        }

        _messages.Remove(_skeleton);

        _skeleton = null;
    }

    public void Replace(ChatBubble bubble)
    {
        int slot = _skeleton is null ? -1 : _messages.IndexOf(_skeleton);

        _skeleton = null;

        if (slot < 0)
        {
            _messages.Add(bubble);

            return;
        }

        _messages[slot] = bubble;
        _lead = bubble;
    }

    public void BeginTurn()
    {
        _note = null;
        _thinkingStep = null;
        _thought = null;
        _thoughtStep = null;
        _blank = string.Empty;
        _messageId = string.Empty;
    }

    public void Clear()
    {
        _streaming = null;
        _skeleton = null;
        _reasoning = null;

        _streamingNote = null;
        _reasoningNote = null;
        _thinkingStep = null;
        _note = null;
        _thought = null;
        _thoughtStep = null;
        _blank = string.Empty;
        _messageId = string.Empty;
        _led = false;
        _lead = null;
        _leadNote = null;
        _panelled = false;
    }

    public void Forget(ChatBubble bubble)
    {
        if (ReferenceEquals(_streaming, bubble))
        {
            _streaming = null;
            _streamingNote = null;
        }
    }

    private void Arrived(string messageId)
    {
        if (messageId.Length == 0)
        {
            return;
        }

        if (_messageId.Length > 0 && !string.Equals(_messageId, messageId, StringComparison.Ordinal))
        {
            Narrated();
            SealNote();
        }

        _messageId = messageId;

        if (_streaming is { Id.Length: 0 })
        {
            _streaming.Id = messageId;
        }

        if (_streamingNote is { Id.Length: 0 })
        {
            _streamingNote.Id = messageId;
        }
    }

    private bool Interrupted()
    {
        return _reasoning is { Speaking: true } panel && !Last(panel);
    }

    private bool Last(ChatBubble bubble)
    {
        return _messages.Count > 0 && ReferenceEquals(_messages[^1], bubble);
    }
}
