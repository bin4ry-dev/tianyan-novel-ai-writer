using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public enum ConversationPlanTone
{
    Running,
    Done,
    Short,
    Halted
}

public sealed class ConversationPlan
{
    private int _offset;

    private bool _resuming;

    public bool IsResuming => _resuming;

    public void Clear()
    {
        _offset = 0;
        _resuming = false;
    }

    public void Resuming(ChatBubble card)
    {
        _resuming = card.HasTodos;
    }

    public string Apply(ChatBubble card, ConversationNote? note, GenerationUpdate.Plan plan)
    {
        if (_resuming)
        {
            _resuming = false;
            _offset = Settled(card);

            if (!Fits(card, plan) && plan.Lines.Count == card.Todos.Count)
            {
                _offset = 0;
            }
        }

        if (Fits(card, plan))
        {
            for (int index = 0; index < plan.Lines.Count; index++)
            {
                card.Todos[_offset + index].Absorb(plan.Lines[index]);
            }

            card.Restanding();
        }
        else
        {
            card.Retodo([.. card.Todos.Take(_offset), .. plan.Lines.Select(ChatTodo.From)]);
        }

        card.Header = Header(card);
        card.Action = card.Todos.Any(todo => !todo.IsSettled) ? WorksPlanText.MenuStopStep : string.Empty;

        Record(card, note);

        return WorksPlanText.SummaryPlanProgress(Ordinal(card), card.Todos.Count);
    }

    public bool Settle(ChatBubble card, ConversationNote? note)
    {
        if (!Halt(card) && card.Todos.All(todo => todo.State != AgentPlanLineState.Stopped))
        {
            return false;
        }

        card.Header = Header(card);
        card.Action = WorksText.MenuResumeHere;

        if (note is not null)
        {
            note.Resumable = true;
        }

        Record(card, note);

        return true;
    }

    public static void Retire(ChatBubble card, ConversationNote? note)
    {
        if (!card.HasTodos || card.Action != WorksText.MenuResumeHere)
        {
            return;
        }

        card.Action = string.Empty;

        if (note is not null)
        {
            note.Resumable = false;
        }
    }

    public static void Hydrate(ChatBubble card, ConversationNote note)
    {
        card.Retodo(note.Lines.Select(Stored));

        if (Halt(card))
        {
            note.Resumable = true;

            Record(card, note);
        }

        card.Header = Header(card);
        card.Action = note.Resumable ? WorksText.MenuResumeHere : string.Empty;
        card.IsExpanded = true;
    }

    public static int Ordinal(ChatBubble card)
    {
        int live = Index(card, todo => todo.State is AgentPlanLineState.Running or AgentPlanLineState.Stopped);

        if (live >= 0)
        {
            return live + 1;
        }

        int next = Index(card, todo => todo.State == AgentPlanLineState.Pending);

        return next >= 0 ? next + 1 : card.Todos.Count;
    }

    public static ConversationPlanTone Tone(ChatBubble card)
    {
        if (card.Todos.Any(todo => todo.State == AgentPlanLineState.Stopped))
        {
            return ConversationPlanTone.Halted;
        }

        if (!card.Todos.All(todo => todo.IsSettled))
        {
            return ConversationPlanTone.Running;
        }

        return card.Todos.All(todo => todo.State == AgentPlanLineState.Done)
            ? ConversationPlanTone.Done
            : ConversationPlanTone.Short;
    }

    public static string Header(ChatBubble card)
    {
        int total = card.Todos.Count;
        int done = card.Todos.Count(todo => todo.State == AgentPlanLineState.Done);

        return Tone(card) switch
        {
            ConversationPlanTone.Halted => WorksPlanText.SummaryPlanHalted(Ordinal(card), total),
            ConversationPlanTone.Done => WorksPlanText.SummaryPlanFinished(total),
            ConversationPlanTone.Short => WorksPlanText.SummaryPlanShort(done, total - done),
            _ => WorksPlanText.SummaryPlanProgress(Ordinal(card), total)
        };
    }

    private bool Fits(ChatBubble card, GenerationUpdate.Plan plan)
    {
        if (card.Todos.Count != _offset + plan.Lines.Count)
        {
            return false;
        }

        for (int index = 0; index < plan.Lines.Count; index++)
        {
            if (!card.Todos[_offset + index].Matches(plan.Lines[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Halt(ChatBubble card)
    {
        bool halted = false;

        foreach (ChatTodo todo in card.Todos)
        {
            if (!halted && todo.State is AgentPlanLineState.Running or AgentPlanLineState.Pending)
            {
                todo.State = AgentPlanLineState.Stopped;
                halted = true;

                continue;
            }

            if (halted && todo.State == AgentPlanLineState.Pending)
            {
                todo.State = AgentPlanLineState.Skipped;
            }
        }

        if (halted)
        {
            card.Restanding();
        }

        return halted;
    }

    private static void Record(ChatBubble card, ConversationNote? note)
    {
        if (note is null)
        {
            return;
        }

        note.Completed = Ordinal(card);
        note.Total = card.Todos.Count;
        note.Unit = GenerationProgressUnit.Step.ToString();
        note.Label = (card.Standing ?? card.Todos.LastOrDefault())?.Title ?? string.Empty;
        note.Lines =
        [
            .. card.Todos.Select(todo => new ConversationNoteLine
            {
                DomainKey = todo.DomainKey,
                Title = todo.Title,
                State = todo.State.ToString(),
                Reason = todo.Detail
            })
        ];
    }

    private static ChatTodo Stored(ConversationNoteLine line)
    {
        AgentPlanLineState state = Enum.TryParse(line.State, out AgentPlanLineState parsed)
            ? parsed
            : AgentPlanLineState.Pending;

        return new ChatTodo(line.DomainKey, line.Title, state, line.Reason ?? string.Empty);
    }

    private static int Settled(ChatBubble card)
    {
        int kept = 0;

        while (kept < card.Todos.Count && card.Todos[kept].State == AgentPlanLineState.Done)
        {
            kept++;
        }

        return kept;
    }

    private static int Index(ChatBubble card, Func<ChatTodo, bool> match)
    {
        for (int index = 0; index < card.Todos.Count; index++)
        {
            if (match(card.Todos[index]))
            {
                return index;
            }
        }

        return -1;
    }
}
