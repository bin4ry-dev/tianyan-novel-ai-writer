using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed record ConversationDirect(string TargetKey, IReadOnlyList<string> EntryIds)
{
    public bool Listed { get; init; } = true;
}

public sealed class ConversationProgress
{
    private readonly List<ConversationNote> _notes;

    private readonly UsageMeter _usage;

    private readonly TimeProvider _clock;

    private readonly Action<string> _report;

    private readonly Action<ChatBubble> _place;

    private readonly Action _drop;

    private readonly Action _ponder;

    private readonly ConversationPlan _plan = new();

    private ChatBubble? _card;

    private ConversationNote? _note;

    public ConversationProgress(
        List<ConversationNote> notes,
        UsageMeter usage,
        TimeProvider clock,
        Action<string> report,
        Action<ChatBubble> place,
        Action drop,
        Action ponder)
    {
        _notes = notes;
        _usage = usage;
        _clock = clock;
        _report = report;
        _place = place;
        _drop = drop;
        _ponder = ponder;
    }

    public int Stepped { get; private set; }

    public bool Advanced { get; private set; }

    public ChatBubble? Plan { get; private set; }

    public Action? PlanChanged { get; set; }

    private ConversationDirect? _direct;

    public ConversationDirect? Direct =>
        _note is { TargetKey.Length: > 0 } note ? new ConversationDirect(note.TargetKey, note.EntryIds) : null;

    public bool Finished =>
        _card is { HasTodos: true } card && ConversationPlan.Tone(card) is ConversationPlanTone.Done
            or ConversationPlanTone.Short;

    private bool Unlisted => _direct is { Listed: false };

    public void Begin(GenerationTurn turn, ConversationDirect? direct = null)
    {
        Stepped = 0;
        Advanced = false;

        if (turn is GenerationTurn.Resume || (turn is GenerationTurn.Approval && _plan.IsResuming))
        {
            return;
        }

        if (_card is not null && turn is GenerationTurn.Message)
        {
            ConversationPlan.Retire(_card, _note);
        }

        _card = null;
        _note = null;
        _direct = direct;

        _plan.Clear();
    }

    public void Clear()
    {
        _card = null;
        _note = null;

        _plan.Clear();

        Plan = null;
    }

    public void Restore(ConversationResume? resumed, IEnumerable<ChatBubble> messages)
    {
        if (resumed is not null)
        {
            _card = resumed.Bubble;
            _note = resumed.Note;
        }

        Plan = messages.LastOrDefault(bubble => bubble is { Kind: ChatBubbleKind.Progress, HasTodos: true });
    }

    public void Offer()
    {
        if (_card is null)
        {
            return;
        }

        _card.Action = WorksText.MenuResumeHere;

        if (_note is not null)
        {
            _note.Resumable = true;
        }

        Settle();
    }

    public void Resuming()
    {
        if (_card is not null)
        {
            _plan.Resuming(_card);
        }
    }

    public void Settle()
    {
        if (_card is { HasTodos: true } && _plan.Settle(_card, _note))
        {
            PlanChanged?.Invoke();
        }
    }

    public void Spent()
    {
        if (_card is { HasTodos: false })
        {
            _card.Body = ChatText.SummaryUsage(_usage.Display);
        }
    }

    public void Planned(GenerationUpdate.Plan plan)
    {
        Advanced = true;

        if (Unlisted)
        {
            return;
        }

        ChatBubble card = Card();

        if (_note is not null)
        {
            _note.Resumable = false;
        }

        _report(_plan.Apply(card, _note, plan));

        Plan = card;

        PlanChanged?.Invoke();
    }

    public void Advance(GenerationUpdate.Progress progress)
    {
        Advanced = true;

        if (Unlisted)
        {
            return;
        }

        ChatBubble card = Card();

        if (card.HasTodos)
        {
            return;
        }

        card.Action = ConversationBubbles.ProgressStop(progress.Unit);

        card.Header = ConversationBubbles.ProgressHeader(
            progress.Unit,
            progress.Completed,
            progress.Total,
            progress.Label);
        card.Body = ChatText.SummaryUsage(_usage.Display);

        if (_note is not null)
        {
            _note.Completed = progress.Completed;
            _note.Total = progress.Total;
            _note.Label = progress.Label;
            _note.Unit = progress.Unit == GenerationProgressUnit.Chapter ? string.Empty : progress.Unit.ToString();
            _note.Resumable = false;
        }

        if (progress.Unit == GenerationProgressUnit.Chapter)
        {
            Stepped = progress.Completed;
        }

        _report(ConversationBubbles.ProgressSummary(progress.Unit, progress.Completed, progress.Total));
    }

    private ChatBubble Card()
    {
        if (_card is not null)
        {
            _drop();

            return _card;
        }

        if (_direct is not null)
        {
            _ponder();
        }

        _card = new ChatBubble(ChatBubbleKind.Progress, _clock) { IsExpanded = true };

        _place(_card);

        _note = new ConversationNote
        {
            Kind = ConversationNoteKinds.Progress,
            At = _clock.GetUtcNow(),
            TargetKey = _direct?.TargetKey ?? string.Empty,
            EntryIds = [.. _direct?.EntryIds ?? []]
        };

        _notes.Add(_note);

        return _card;
    }
}
