using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public sealed record ConversationResume(ChatBubble Bubble, ConversationNote Note);

public enum ConversationSource
{
    Transcript,
    History
}

public sealed record ConversationVerdict(ConversationSource Source, string Notice);

public static class ConversationPriority
{
    private static readonly string[] Cards =
    [
        ConversationNoteKinds.Progress,
        ConversationNoteKinds.Domain,
        ConversationNoteKinds.Approval,
        ConversationNoteKinds.Issue
    ];

    public static bool Carries(ConversationRecord record)
    {
        foreach (ConversationNote note in record.Notes)
        {
            if (Cards.Contains(note.Kind))
            {
                return true;
            }
        }

        return false;
    }

    public static ConversationVerdict Judge(ConversationSnapshot snapshot, GenerationHistory history)
    {
        return Judge(snapshot, history, ConversationPairing.Pair(snapshot.Record.Notes, history.Messages));
    }

    public static ConversationVerdict Judge(
        ConversationSnapshot snapshot,
        GenerationHistory history,
        ConversationPairs pairs)
    {
        if (snapshot.Format == ConversationFormat.Ahead)
        {
            return new ConversationVerdict(ConversationSource.History, WorksText.NoticeTranscriptAhead);
        }

        bool spoken = snapshot.Record.Notes.Any(note =>
            note.Kind == ConversationNoteKinds.User || note.Kind == ConversationNoteKinds.Assistant);

        if (!spoken)
        {
            return new ConversationVerdict(ConversationSource.History, string.Empty);
        }

        if (!history.Ready || history.Messages.Count == 0)
        {
            return new ConversationVerdict(ConversationSource.Transcript, string.Empty);
        }

        if (!pairs.Anchored)
        {
            return new ConversationVerdict(ConversationSource.Transcript, WorksText.NoticeTranscriptDrift);
        }

        if (!pairs.Behind)
        {
            return new ConversationVerdict(ConversationSource.Transcript, string.Empty);
        }

        return Carries(snapshot.Record)
            ? new ConversationVerdict(ConversationSource.Transcript, WorksText.NoticeTranscriptCarries)
            : new ConversationVerdict(ConversationSource.History, WorksText.NoticeTranscriptBehind);
    }
}

public sealed class ConversationRebuild
{
    private readonly WorkSessions _sessions;

    private readonly IGenerationRunner _runner;

    private readonly ConversationTranscript _transcript;

    private readonly IConfirm _confirm;

    private readonly ILogger _logger;

    public ConversationRebuild(
        WorkSessions sessions,
        IGenerationRunner runner,
        ConversationTranscript transcript,
        IConfirm confirm,
        ILogger logger)
    {
        _sessions = sessions;
        _runner = runner;
        _transcript = transcript;
        _confirm = confirm;
        _logger = logger;
    }

    public bool Blocked { get; private set; }

    public async Task<string> ShowAsync(
        string workId,
        ConversationChoice current,
        GenerationHistory history,
        Func<bool> live,
        CancellationToken token,
        ConversationSnapshot? snapshot = null)
    {
        Blocked = false;

        snapshot ??= await _sessions.SnapshotAsync(
            workId,
            current.SessionKey,
            current.ScopeId,
            token);

        if (!live())
        {
            return string.Empty;
        }

        ConversationPairs pairs = Paired(snapshot, history);

        pairs.Apply(snapshot.Record.Notes);

        ConversationVerdict verdict = current.IsDomain
            ? Domained(snapshot, history)
            : ConversationPriority.Judge(snapshot, history, pairs);

        GenerationRebuild rebuilt = await RebuiltAsync(workId, current, snapshot, history, pairs, token);

        if (!live())
        {
            return string.Empty;
        }

        if (verdict.Source == ConversationSource.Transcript)
        {
            _transcript.Restore(workId, snapshot.Record, current.IsDomain ? current.SessionKey : null);
        }
        else
        {
            GenerationHistory shown = await CurrentAsync(workId, current, history, rebuilt, token);

            if (!live())
            {
                return string.Empty;
            }

            _transcript.RenderHistory(workId, shown, current.IsDomain ? current.SessionKey : null);
        }

        await HealedAsync(workId, current, snapshot, pairs, token);

        if (!live())
        {
            return string.Empty;
        }

        Told(snapshot, rebuilt, current.IsDomain);

        return verdict.Notice;
    }

    private async Task<GenerationHistory> CurrentAsync(
        string workId,
        ConversationChoice current,
        GenerationHistory history,
        GenerationRebuild rebuilt,
        CancellationToken token)
    {
        if (rebuilt.State != GenerationRebuildState.Mended && rebuilt.State != GenerationRebuildState.Rebuilt)
        {
            return history;
        }

        GenerationHistory reread = await _runner.HistoryAsync(workId, current.SessionKey, current.ScopeId, token);

        return reread.Ready ? reread : history;
    }

    private static ConversationPairs Paired(ConversationSnapshot snapshot, GenerationHistory history)
    {
        return snapshot.Format == ConversationFormat.Ahead || !history.Ready
            ? ConversationPairs.Empty
            : ConversationPairing.Pair(snapshot.Record.Notes, history.Messages);
    }

    private async Task HealedAsync(
        string workId,
        ConversationChoice current,
        ConversationSnapshot snapshot,
        ConversationPairs pairs,
        CancellationToken token)
    {
        if (current.IsDomain || !pairs.Healed)
        {
            return;
        }

        if (pairs.Realigned > 0)
        {
            _logger.LogWarning(
                "显示记录里有 {Count} 条消息记错了身份，已照模型历史重新认领：{Session}",
                pairs.Realigned,
                current.SessionKey);
        }

        await _sessions.SaveTranscriptAsync(
            workId,
            current.SessionKey,
            snapshot.Record,
            current.ScopeId,
            token);
    }

    private static ConversationVerdict Domained(ConversationSnapshot snapshot, GenerationHistory history)
    {
        if (snapshot.Format != ConversationFormat.Ahead && ConversationPriority.Carries(snapshot.Record))
        {
            return new ConversationVerdict(ConversationSource.Transcript, string.Empty);
        }

        return history.Ready && history.Messages.Count > 0
            ? new ConversationVerdict(ConversationSource.History, string.Empty)
            : new ConversationVerdict(ConversationSource.Transcript, string.Empty);
    }

    private async Task<GenerationRebuild> RebuiltAsync(
        string workId,
        ConversationChoice current,
        ConversationSnapshot snapshot,
        GenerationHistory history,
        ConversationPairs pairs,
        CancellationToken token)
    {
        if (!history.Ready || snapshot.Format == ConversationFormat.Ahead)
        {
            return GenerationRebuild.Skipped;
        }

        if (history.Messages.Count == 0)
        {
            IReadOnlyList<GenerationMessage> replayable =
                ConversationOutbound.Replayable(snapshot.Record.Notes);

            if (replayable.Count == 0)
            {
                return GenerationRebuild.Skipped;
            }

            _logger.LogWarning(
                "会话里一条历史都没有，显示记录里还有 {Count} 条，改从显示记录重建：{Session}",
                replayable.Count,
                current.SessionKey);

            return await _runner.RebuildAsync(
                workId,
                current.SessionKey,
                current.ScopeId,
                replayable,
                token);
        }

        IReadOnlyList<GenerationGap> gaps = pairs.Gaps();

        if (gaps.Count == 0)
        {
            return GenerationRebuild.Skipped;
        }

        _logger.LogWarning(
            "模型记得的历史缺了 {Count} 处共 {Messages} 条，照显示记录按位置补回：{Session}",
            gaps.Count,
            gaps.Sum(gap => gap.Messages.Count),
            current.SessionKey);

        return await _runner.MendAsync(
            workId,
            current.SessionKey,
            current.ScopeId,
            gaps,
            token);
    }

    private void Told(ConversationSnapshot snapshot, GenerationRebuild rebuilt, bool isDomain)
    {
        switch (rebuilt.State)
        {
            case GenerationRebuildState.Failed:
                _transcript.Notice(ConversationNoticeKeys.RebuildFailed);

                if (isDomain)
                {
                    break;
                }

                Blocked = !_confirm.Ask(new ConfirmRequest(
                    WorksText.StatusRebuildFailedTitle,
                    WorksText.MessageRebuildFailed,
                    WorksText.MenuRebuildAnyway));

                break;

            case GenerationRebuildState.Rebuilt:
                _transcript.Notice(
                    ConversationNoticeKeys.Rebuilt,
                    rebuilt.Messages.ToString(System.Globalization.CultureInfo.CurrentCulture));

                if (Spoken(snapshot.Record) >= ConversationRecord.TurnLimit)
                {
                    _transcript.Notice(ConversationNoticeKeys.RebuildTrimmed);
                }

                break;

            case GenerationRebuildState.Mended:
                _transcript.Notice(
                    ConversationNoticeKeys.Mended,
                    rebuilt.Messages.ToString(System.Globalization.CultureInfo.CurrentCulture));

                break;
        }
    }

    private static int Spoken(ConversationRecord record)
    {
        return record.Notes.Count(note => note.Kind == ConversationNoteKinds.User);
    }
}

public sealed class ConversationRestore
{
    private readonly ObservableCollection<ChatBubble> _messages;

    private readonly List<ConversationNote> _notes;

    private readonly UsageMeter _usage;

    private readonly ConversationBubbles _bubbles;

    private readonly TimeProvider _clock;

    private readonly ILogger _logger;

    private readonly Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task> _approve;

    private readonly Func<GenerationApprovalScope, bool> _confirmScope;

    public ConversationRestore(
        ObservableCollection<ChatBubble> messages,
        List<ConversationNote> notes,
        UsageMeter usage,
        ConversationBubbles bubbles,
        TimeProvider clock,
        ILogger logger,
        Func<ChatBubble, bool, GenerationApprovalScope, CancellationToken, Task> approve,
        Func<GenerationApprovalScope, bool> confirmScope)
    {
        _messages = messages;
        _notes = notes;
        _usage = usage;
        _bubbles = bubbles;
        _clock = clock;
        _logger = logger;
        _approve = approve;
        _confirmScope = confirmScope;
    }

    public ConversationResume? Apply(string workId, ConversationRecord record, string? domainKey = null)
    {
        if (record.InputBudget > 0)
        {
            _usage.Measure(record.InputTokens, record.InputBudget);
        }

        ConversationResume? resumed = null;

        foreach (ConversationNote note in record.Notes)
        {
            _notes.Add(note);

            switch (note.Kind)
            {
                case ConversationNoteKinds.User:
                    _messages.Add(_bubbles.Said(
                        note.Body,
                        note.Mentions,
                        note.Id,
                        ConversationBubbles.Moment(note.At)));

                    break;

                case ConversationNoteKinds.Assistant:
                    if (WorkProseText.Display(note.Body, domainKey).Length > 0)
                    {
                        _messages.Add(_bubbles.Replied(
                            note.Body,
                            note.Mentions,
                            note.Id,
                            note.ShowsName,
                            ConversationBubbles.Moment(note.At),
                            domainKey));
                    }

                    break;

                case ConversationNoteKinds.Activity:
                    Activity(note);

                    break;

                case ConversationNoteKinds.Domain:
                    _messages.Add(_bubbles.Domain(
                        workId,
                        note.DomainKey,
                        Entries(note),
                        note.Tokens));

                    break;

                case ConversationNoteKinds.Approval:
                    Asked(note);

                    break;

                case ConversationNoteKinds.Progress:
                    resumed = Resumed(note);

                    break;

                case ConversationNoteKinds.Issue:
                    if (Issue(note) is { Severity: AgentIssueSeverity.Error } raised)
                    {
                        Gather(ConversationBubbles.Flagged(raised), ConversationBubbles.Moment(note.At));
                    }

                    break;

                case ConversationNoteKinds.Notice:
                    if (note.NoticeKey == ConversationNoticeKeys.SessionLost)
                    {
                        _messages.Add(_bubbles.Noticed(note.NoticeKey, detail: note.Detail));

                        break;
                    }

                    Gather(ConversationBubbles.Told(note.NoticeKey, note.Detail), ConversationBubbles.Moment(note.At));

                    break;

                default:
                    _logger.LogWarning("对话记录里有一档认不出来的内容：{Kind}", note.Kind);

                    break;
            }
        }

        return resumed;
    }

    private void Gather(ChatNotice notice, DateTimeOffset? started)
    {
        if (ConversationBubbles.Gathering(_messages) is { } open)
        {
            ConversationBubbles.Widen(open, notice);

            return;
        }

        _messages.Add(_bubbles.Status(notice, started));
    }

    private static IReadOnlyList<AgentEntryRef> Entries(ConversationNote note)
    {
        return [.. note.Entries.Select(entry => new AgentEntryRef(entry.DomainKey, entry.EntryId, entry.Title))];
    }

    private static AgentIssue Issue(ConversationNote note)
    {
        return new AgentIssue(
            note.RuleKey,
            Enum.TryParse(note.Severity, out AgentIssueSeverity severity)
                ? severity
                : AgentIssueSeverity.Warning)
        {
            Arguments = [.. note.Arguments],
            State = Enum.TryParse(note.State, out AgentIssueState state) ? state : AgentIssueState.Open
        };
    }

    private void Activity(ConversationNote note)
    {
        ChatBubble panel = new(
            ChatBubbleKind.Reasoning,
            _clock,
            ChatText.Reasoning,
            started: ConversationBubbles.Moment(note.At));

        if (note.Thought)
        {
            panel.MarkThinking();
        }

        foreach (ConversationNoteStep step in note.Steps)
        {
            switch (step.Kind)
            {
                case ConversationStepKinds.Tool:
                    panel.Call(
                        ConversationBubbles.ToolName(step.Name),
                        step.Body,
                        busy: false,
                        ConversationBubbles.ToolIcon(step.Name),
                        step.Summary.Length > 0
                            ? step.Summary
                            : ConversationBubbles.ToolAsk(step.Name, step.Arguments, string.Empty));

                    break;

                case ConversationStepKinds.Search:
                    panel.Search(
                        step.Keywords,
                        step.Body,
                        busy: false,
                        ConversationBubbles.ToolIcon(WebTools.Search));

                    break;

                default:
                    panel.Steps.Add(step.Plain
                        ? new ChatStep(ChatStepKind.Note, body: step.Body) { Plain = true }
                        : step.Name.Length > 0
                            ? new ChatStep(
                                ChatStepKind.Note,
                                header: ConversationBubbles.Pondered(step.Name),
                                body: step.Body,
                                iconKey: IconKeys.Think)
                            {
                                Seconds = step.Seconds,
                                Suffix = ChatText.SummarySeconds(step.Seconds)
                            }
                            : ConversationBubbles.Recalled(step.Body, step.Seconds));

                    break;
            }
        }

        if (Enum.TryParse(note.Withheld, out ConversationThinkingStance stance))
        {
            panel.Withhold(ConversationBubbles.Withheld(stance), note.Waited);
        }

        panel.Reasoned();

        if (panel.Steps.Count > 0 || panel.Body.Length > 0)
        {
            _messages.Add(panel);
        }
    }

    private void Asked(ConversationNote note)
    {
        bool pending = note.Answer == ConversationAnswers.Pending;

        ChatBubble bubble = new(
            ChatBubbleKind.Approval,
            _clock,
            ChatText.NoticeApproval(ConversationBubbles.ToolName(note.Header)),
            note.Body,
            note.CallId,
            pending ? _approve : null,
            ConversationBubbles.Moment(note.At),
            confirmScope: _confirmScope);

        if (!pending)
        {
            bubble.IsAnswered = true;
            bubble.Header = note.Answer == ConversationAnswers.Approved
                ? ChatText.StatusApproved
                : ChatText.StatusRejected;
        }

        _messages.Add(bubble);
    }

    private ConversationResume Resumed(ConversationNote note)
    {
        ChatBubble bubble = new(
            ChatBubbleKind.Progress,
            _clock,
            started: ConversationBubbles.Moment(note.At));

        if (note.Lines.Count > 0)
        {
            ConversationPlan.Hydrate(bubble, note);
        }
        else
        {
            bubble.Header = ConversationBubbles.ProgressHeader(
                ConversationBubbles.Unit(note.Unit),
                note.Completed,
                note.Total,
                note.Label);
            bubble.Body = ChatText.SummaryUsage(_usage.Display);
            bubble.Action = note.Resumable ? WorksText.MenuResumeHere : string.Empty;
        }

        _messages.Add(bubble);

        return new ConversationResume(bubble, note);
    }
}
