using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed class ConversationTranscript
{
    private readonly ObservableCollection<ChatBubble> _messages;

    private readonly UsageMeter _usage;

    private readonly TimeProvider _clock;

    private readonly ILogger _logger;

    private readonly Action<string> _report;

    private readonly Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task> _approve;

    private readonly Func<GenerationApprovalScope, bool> _confirmScope;

    private readonly ConversationBubbles _bubbles;

    private readonly ConversationRestore _restore;

    private readonly ConversationReplay _replay;

    private readonly ConversationProgress _progress;

    private readonly ConversationThoughts _thoughts;

    private readonly Dictionary<string, ChatStepSlot> _steps = new(StringComparer.Ordinal);

    private readonly Dictionary<string, ConversationNoteStep> _stepNotes = new(StringComparer.Ordinal);

    private readonly Dictionary<string, ConversationCard> _cardsThisTurn = new(StringComparer.Ordinal);

    private readonly HashSet<string> _domainsThisTurn = new(StringComparer.Ordinal);

    private readonly List<ConversationNote> _notes = [];

    private static readonly HashSet<string> ReadOnlyTools = new(StringComparer.Ordinal)
    {
        GenerationTools.List,
        GenerationTools.Read,
        WorkLocateTool.ToolName,
        WebTools.Search,
        WebTools.Fetch
    };

    private static readonly HashSet<string> ContinuingTools = new(StringComparer.Ordinal)
    {
        WorkFetchTool.ToolName
    };

    private readonly ConversationStage _stage;

    private long _inputTokens;

    private int _inputBudget;

    private bool _toolThisRun;

    private bool _executedSourceToolThisRun;

    private bool _domainToolThisRun;

    private bool _replyThisRun;

    private bool _cardThisRun;

    private bool _approvalThisRun;

    private bool _exhaustedThisRun;

    private readonly HashSet<GenerationDiagnostic> _diagnostics = [];

    public GenerationDiagnostic? Termination { get; private set; }

    public bool HasDiagnostic => _diagnostics.Count > 0;

    public IReadOnlyCollection<GenerationDiagnostic> Diagnostics => _diagnostics;

    public bool HasReply => _replyThisRun;

    public bool HasApproval => _approvalThisRun;

    public void Diagnose(GenerationDiagnostic diagnostic)
    {
        if (_diagnostics.Add(diagnostic))
        {
            Notice(ConversationNoticeKeys.Diagnostic, GenerationDiagnostics.Pack(diagnostic));
        }
    }

    private bool _yielded;

    public bool Actionable
    {
        get => _bubbles.Actionable;
        set => _bubbles.Actionable = value;
    }

    public long Era { get; private set; }

    public Action<string>? Produced { get; set; }

    public Func<ConversationThinkingStance>? Stance { get; set; }

    private ConversationThinkingStance Stanced()
    {
        return Stance?.Invoke() ?? ConversationThinkingStance.Reasons;
    }

    public ConversationTranscript(
        ObservableCollection<ChatBubble> messages,
        UsageMeter usage,
        ConversationCards cards,
        TimeProvider clock,
        ILogger logger,
        Action<string> report,
        Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task> approve,
        Func<GenerationApprovalScope, bool> confirmScope)
    {
        _messages = messages;
        _usage = usage;
        _clock = clock;
        _logger = logger;
        _report = report;
        _approve = approve;
        _confirmScope = confirmScope;

        _bubbles = new ConversationBubbles(cards, clock);

        _stage = new ConversationStage(messages, _notes, clock, () => Actionable, Stanced);

        _restore = new ConversationRestore(messages, _notes, usage, _bubbles, clock, logger, approve, confirmScope);

        _replay = new ConversationReplay(messages, _notes, _bubbles, clock, Stanced);

        _progress = new ConversationProgress(
            _notes,
            usage,
            clock,
            report,
            _stage.Replace,
            _stage.Drop,
            () => _stage.Pondering());

        _thoughts = new ConversationThoughts(clock, _stage.Pondering);
    }

    public int Flagged { get; private set; }

    public int Stepped => _progress.Stepped;

    public bool Advanced => _progress.Advanced;

    public ChatBubble? Plan => _progress.Plan;

    public ConversationDirect? Direct => _progress.Direct;

    public bool Finished => _progress.Finished;

    public bool Carded(string domainKey)
    {
        return _cardsThisTurn.ContainsKey(domainKey);
    }

    public Action? PlanChanged
    {
        get => _progress.PlanChanged;
        set => _progress.PlanChanged = value;
    }

    public void Begin(GenerationTurn turn, ConversationDirect? direct = null)
    {
        Flagged = 0;
        _toolThisRun = false;
        _executedSourceToolThisRun = false;
        _domainToolThisRun = false;
        _replyThisRun = false;
        _cardThisRun = false;
        _approvalThisRun = false;
        _exhaustedThisRun = false;
        Termination = null;
        _diagnostics.Clear();

        _progress.Begin(turn, direct);

        _steps.Clear();
        _stepNotes.Clear();
        _thoughts.Clear();
        _domainsThisTurn.Clear();

        _stage.BeginTurn();
    }

    public IReadOnlyCollection<string> DomainsThisTurn => _domainsThisTurn;

    public bool ToolOnly => _toolThisRun && !_replyThisRun && !_cardThisRun && !_approvalThisRun;

    public bool ShouldContinue =>
        _executedSourceToolThisRun
        && !_cardThisRun
        && !_approvalThisRun
        && !_replyThisRun
        && !_exhaustedThisRun
        && Termination is null
        && !HasDiagnostic;

    public bool ShouldRecover => false;

    public bool Exhausted => _exhaustedThisRun;

    public void OfferToolOnlyNotice(bool cancelled = false)
    {
        if (cancelled)
        {
            Diagnose(new(GenerationCause.Cancelled));

            return;
        }

        if (HasDiagnostic || _approvalThisRun || Flagged > 0)
        {
            return;
        }

        if (_exhaustedThisRun)
        {
            Diagnose(new(GenerationCause.Unknown));
        }
        else if (_domainToolThisRun && !_cardThisRun)
        {
            Diagnose(new(GenerationCause.NoResult));
        }
        else if (!_replyThisRun && !_cardThisRun && !_progress.Advanced)
        {
            Diagnose(new(GenerationCause.NoReply));
        }
    }

    public void Fault(string detail = "")
    {
        Notice(ConversationNoticeKeys.Failed, detail);
    }

    public void Notice(string noticeKey, string detail = "")
    {
        Status(ConversationBubbles.Told(noticeKey, detail));

        _notes.Add(_bubbles.NoticeNote(noticeKey, detail));
    }

    private void Status(ChatNotice notice)
    {
        if (ConversationBubbles.Gathering(_messages) is { } open)
        {
            ConversationBubbles.Widen(open, notice);

            _stage.Drop();

            return;
        }

        _stage.Replace(_bubbles.Status(notice));
    }

    public void Clear()
    {
        Era++;

        _messages.Clear();

        _stage.Clear();

        _steps.Clear();
        _stepNotes.Clear();
        _thoughts.Clear();
        _cardsThisTurn.Clear();
        _domainsThisTurn.Clear();

        _progress.Clear();

        _notes.Clear();

        _inputTokens = 0;
        _inputBudget = 0;

        _yielded = false;
    }

    public void Flush(string workId)
    {
        if (!_yielded)
        {
            return;
        }

        _yielded = false;

        Produced?.Invoke(workId);
    }

    public void ReportSessionLost(string sessionKey)
    {
        _messages.Add(ConversationBubbles.Lost(_clock, sessionKey));

        _notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.Notice,
            NoticeKey = ConversationNoticeKeys.SessionLost,
            Detail = sessionKey,
            At = _clock.GetUtcNow()
        });
    }

    public void AddUser(
        string body,
        IReadOnlyList<GenerationReference>? references = null,
        IReadOnlyList<GenerationAttachment>? attachments = null,
        string messageId = "")
    {
        IReadOnlyList<GenerationReference> cited = references ?? [];

        _messages.Add(_bubbles.Said(body, ConversationOutbound.Mentions(cited), messageId));

        _notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.User,
            Id = messageId,
            Body = body,
            At = _clock.GetUtcNow(),
            Mentions = [.. ConversationOutbound.Mentions(cited)],
            References = ConversationOutbound.Cited(cited),
            Attachments = ConversationOutbound.Carried(attachments ?? [])
        });
    }

    public bool ForgetLocal(ChatBubble bubble)
    {
        if (!_messages.Remove(bubble))
        {
            return false;
        }

        _stage.Forget(bubble);

        string kind = bubble.IsUser ? ConversationNoteKinds.User : ConversationNoteKinds.Assistant;

        int found = _notes.FindLastIndex(note =>
            note.Kind == kind
            && note.Id.Length == 0
            && string.Equals(note.Body, bubble.Body, StringComparison.Ordinal));

        if (found >= 0)
        {
            _notes.RemoveAt(found);
        }

        return true;
    }

    public ConversationRecord Capture()
    {
        _stage.Noted();
        _thoughts.Flush();

        ConversationRecord record = new()
        {
            Notes =
            [
                .. _notes.Where(note =>
                    note.Kind != ConversationNoteKinds.Assistant || note.Body.Length > 0)
            ],
            InputTokens = _inputTokens,
            InputBudget = _inputBudget
        };

        record.TrimToLimit();

        return record;
    }

    public void Restore(string workId, ConversationRecord record, string? domainKey = null)
    {
        _inputTokens = record.InputTokens;
        _inputBudget = record.InputBudget;

        _progress.Restore(_restore.Apply(workId, record, domainKey), _messages);
    }

    public void RenderHistory(string workId, GenerationHistory history, string? domainKey = null)
    {
        _replay.Render(workId, history, domainKey);
    }

    public ConversationPairs Reconcile(IReadOnlyList<GenerationMessage> history)
    {
        return _replay.Reconcile(history);
    }

    public void Absorb(string workId, GenerationUpdate update)
    {
        switch (update)
        {
            case GenerationUpdate.Text text:
                if (text.Delta.Length > 0)
                {
                    _replyThisRun = true;
                }

                _stage.Speak(text.Delta, text.MessageId);

                break;

            case GenerationUpdate.Reasoning thinking:
                _stage.Think(thinking.Delta, thinking.MessageId);

                break;

            case GenerationUpdate.Thought thought:
                _stage.Sealed(thought.Seconds);

                break;

            case GenerationUpdate.Tool tool:
                Called(tool);

                break;

            case GenerationUpdate.Search search:
                Searched(search);

                break;

            case GenerationUpdate.Domain domain:
                Card(workId, domain);
                _yielded = true;

                break;

            case GenerationUpdate.Approval waiting:
                Waiting(waiting);

                break;

            case GenerationUpdate.Progress progress:
                _progress.Advance(progress);

                break;

            case GenerationUpdate.Plan plan:
                _progress.Planned(plan);

                break;

            case GenerationUpdate.Usage spent:
                Spend(spent);

                break;

            case GenerationUpdate.Issue issue:
                Reported(issue);

                break;

            case GenerationUpdate.Working working:
                Working(working);

                break;

            case GenerationUpdate.Waiting waiting:
                _report(waiting.Seconds > 0 ? WorksText.StatusModelWaiting(waiting.Seconds, waiting.Limit) : string.Empty);

                break;

            case GenerationUpdate.Diagnostic diagnosed:
                Diagnose(diagnosed.Detail);

                break;

            case GenerationUpdate.Completion closing:
                if (closing.Exhausted)
                {
                    _exhaustedThisRun = true;
                }

                _stage.Settled();
                Termination = closing.Stop ?? GenerationDiagnostics.Finished(closing.Reason);

                if (Termination is { } diagnostic)
                {
                    Diagnose(diagnostic);
                }

                _report(Termination is { } stopped ? WorkFeedback.Body(stopped) : Closing(closing));

                break;

            default:
                _logger.LogWarning("对话区没有认识这一档更新：{Update}", update.GetType().Name);

                break;
        }
    }

    public void Answered(string callId, bool approved)
    {
        if (callId.Length == 0)
        {
            return;
        }

        ConversationNote? note = _notes.LastOrDefault(candidate =>
            candidate.Kind == ConversationNoteKinds.Approval
            && string.Equals(candidate.CallId, callId, StringComparison.Ordinal));

        if (note is null)
        {
            return;
        }

        note.Answer = approved ? ConversationAnswers.Approved : ConversationAnswers.Rejected;
    }

    private void Working(GenerationUpdate.Working working)
    {
        _thoughts.Think(working.CallId, working.DomainKey, working.Delta);
    }

    private void Reported(GenerationUpdate.Issue issue)
    {
        if (issue.Detail.Severity != AgentIssueSeverity.Error)
        {
            return;
        }

        if (issue.Detail.Severity == AgentIssueSeverity.Error && issue.Detail.State == AgentIssueState.Open)
        {
            Flagged++;
        }

        Status(ConversationBubbles.Flagged(issue.Detail));

        _notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.Issue,
            At = _clock.GetUtcNow(),
            RuleKey = issue.Detail.RuleKey,
            Severity = issue.Detail.Severity.ToString(),
            State = issue.Detail.State.ToString(),
            Arguments = [.. issue.Detail.Arguments]
        });
    }

    private string Closing(GenerationUpdate.Completion closing)
    {
        if (closing.Cancelled)
        {
            return ChatText.StatusCancelled;
        }

        return _usage.IsCompacted ? ChatText.SummaryCompacted : string.Empty;
    }

    private void Called(GenerationUpdate.Tool tool)
    {
        _toolThisRun = true;

        if (tool.CallId.Length > 0 && _steps.TryGetValue(tool.CallId, out ChatStepSlot known))
        {
            if (tool.Summary.Length > 0 && _stepNotes.TryGetValue(tool.CallId, out ConversationNoteStep? noted))
            {
                noted.Body = tool.Summary;
            }

            known.Settle(tool.Summary);

            _steps.Remove(tool.CallId);
            _stepNotes.Remove(tool.CallId);
            _thoughts.Seal(tool.CallId);

            return;
        }

        if (tool.Name.Length > 0 && !ReadOnlyTools.Contains(tool.Name))
        {
            if (WorkDomains.Find(tool.Name) is not null)
            {
                _domainToolThisRun = true;

                _domainsThisTurn.Add(tool.Name);
            }
            else if (ContinuingTools.Contains(tool.Name))
            {
                _executedSourceToolThisRun = true;
            }
        }

        ChatBubble panel = _stage.Thinking();

        _stage.SealNote();

        string name = tool.Name.Length > 0 ? tool.Name : tool.CallId;
        string asked = ConversationBubbles.ToolAsk(name, tool.Arguments, tool.Summary);

        ChatStepSlot step = panel.Call(
            ConversationBubbles.ToolName(name),
            tool.Summary,
            busy: true,
            ConversationBubbles.ToolIcon(name),
            asked);

        ConversationNoteStep note = new()
        {
            Kind = ConversationStepKinds.Tool,
            Name = name,
            Arguments = tool.Arguments,
            Summary = asked,
            Body = tool.Summary
        };

        ConversationNote activity = _stage.Panelled();

        activity.Steps.Add(note);

        if (tool.CallId.Length > 0)
        {
            _steps[tool.CallId] = step;
            _stepNotes[tool.CallId] = note;
        }

        _thoughts.Track(tool.CallId, panel, activity);
    }

    private void Searched(GenerationUpdate.Search search)
    {
        _toolThisRun = true;

        string key = ConversationBubbles.SearchKey(search.Keywords);

        string body = search.Results.Count > 0
            ? string.Join(Environment.NewLine, search.Results)
            : string.Empty;

        if (_steps.TryGetValue(key, out ChatStepSlot known))
        {
            if (body.Length > 0 && _stepNotes.TryGetValue(key, out ConversationNoteStep? noted))
            {
                noted.Body = body;
            }

            known.Settle(body);

            _steps.Remove(key);
            _stepNotes.Remove(key);

            return;
        }

        ChatBubble panel = _stage.Thinking();

        _stage.SealNote();

        ChatStepSlot step = panel.Search(
            search.Keywords,
            body,
            search.Results.Count == 0,
            ConversationBubbles.ToolIcon(WebTools.Search));

        ConversationNoteStep note = new()
        {
            Kind = ConversationStepKinds.Search,
            Keywords = [.. search.Keywords],
            Body = body
        };

        _stage.Panelled().Steps.Add(note);

        if (search.Results.Count == 0)
        {
            _steps[key] = step;
            _stepNotes[key] = note;
        }
    }

    private void Waiting(GenerationUpdate.Approval waiting)
    {
        _approvalThisRun = true;

        _stage.Narrated();

        _stage.Replace(new ChatBubble(
            ChatBubbleKind.Approval,
            _clock,
            ChatText.NoticeApproval(ConversationBubbles.ToolName(waiting.Name)),
            waiting.Arguments,
            waiting.CallId,
            _approve,
            confirmScope: _confirmScope));

        _notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.Approval,
            At = _clock.GetUtcNow(),
            CallId = waiting.CallId,
            Header = waiting.Name,
            Body = waiting.Arguments
        });
    }

    public void Offer()
    {
        _progress.Offer();
    }

    public void Resuming()
    {
        _progress.Resuming();
    }

    private void Spend(GenerationUpdate.Usage spent)
    {
        _thoughts.Rest();

        _usage.Measure(spent.InputTokens, spent.InputBudget);

        _inputTokens = spent.InputTokens;
        _inputBudget = spent.InputBudget;

        _progress.Spent();

        if (_usage.IsCompacted)
        {
            _report(ChatText.SummaryCompacted);
        }
    }

    private void Card(string workId, GenerationUpdate.Domain domain)
    {
        _cardThisRun = true;

        _domainsThisTurn.Add(domain.DomainKey);

        if (_cardsThisTurn.TryGetValue(domain.DomainKey, out ConversationCard? open))
        {
            _bubbles.Widen(open, workId, domain.Entries, domain.Tokens);

            _stage.Drop();

            return;
        }

        ConversationCard opened = _bubbles.Opened(workId, domain.DomainKey, domain.Entries, domain.Tokens);

        _stage.Replace(opened.Bubble);

        _notes.Add(opened.Note);

        _cardsThisTurn[domain.DomainKey] = opened;
    }

    public void Await()
    {
        _cardsThisTurn.Clear();

        _stage.Await();
    }

    public void Settle()
    {
        _thoughts.Clear();

        _stage.Settle();

        _progress.Settle();
    }

    public void FinishStreaming()
    {
        _stage.Settled();
    }
}
