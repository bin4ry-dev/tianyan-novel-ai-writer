using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Shell;

namespace TY.Modules.Works;

public sealed class ConversationTurns
{
    private static readonly TimeSpan FirstResponseTimeout = TimeSpan.FromMinutes(10);

    private const int MaxAttempts = 3;

    private const int MaxContinues = 1;

    private static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(600);

    private readonly IGenerationRunner _runner;

    private readonly WorkSessions _sessions;

    private readonly IBusyRegistry _busy;

    private readonly INotifier _notifier;

    private readonly ConversationTranscript _transcript;

    private readonly ConversationHandoff _handoff;

    private readonly ILogger _logger;

    private readonly ObservableCollection<GenerationReference> _references;

    private readonly ObservableCollection<GenerationAttachment> _attachments;

    private readonly Func<string> _getDraft;

    private readonly Action<string> _setDraft;

    private readonly Action<bool> _setRunning;

    private readonly Action<string> _setStatus;

    private readonly Func<(string Provider, string Model)> _endpoint;

    private readonly Action _planFinished;

    private CancellationTokenSource? _running;

    private readonly object _pendingGate = new();

    private readonly HashSet<Task> _pending = [];

    private bool _stopping;

    public async Task StopAsync(CancellationToken token)
    {
        Task[] pending;

        lock (_pendingGate)
        {
            _stopping = true;
            pending = [.. _pending];
        }

        try
        {
            Stop();
        }
        catch (Exception failure)
        {
            _logger.LogWarning(failure, "退出时取消生成的回调失败，仍等待本轮结束");
        }

        try
        {
            await Task.WhenAll(pending).WaitAsync(token);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            _logger.LogInformation("退出前本轮生成已取消并完成收尾");
        }
    }

    public void ResumeAfterBlockedExit()
    {
        lock (_pendingGate)
        {
            _stopping = false;
        }
    }

    private bool _abandoning;

    private bool _listed = true;

    private IReadOnlyList<GenerationReference> _reclaimReferences = [];

    public ConversationTurns(
        IGenerationRunner runner,
        WorkSessions sessions,
        IBusyRegistry busy,
        INotifier notifier,
        ConversationTranscript transcript,
        ConversationHandoff handoff,
        ILogger logger,
        ObservableCollection<GenerationReference> references,
        ObservableCollection<GenerationAttachment> attachments,
        Func<string> getDraft,
        Action<string> setDraft,
        Action<bool> setRunning,
        Action<string> setStatus,
        Func<(string Provider, string Model)> endpoint,
        Action planFinished)
    {
        _runner = runner;
        _sessions = sessions;
        _busy = busy;
        _notifier = notifier;
        _transcript = transcript;
        _handoff = handoff;
        _logger = logger;
        _references = references;
        _attachments = attachments;
        _getDraft = getDraft;
        _setDraft = setDraft;
        _setRunning = setRunning;
        _setStatus = setStatus;
        _endpoint = endpoint;
        _planFinished = planFinished;
    }

    public void Stop()
    {
        _running?.Cancel();
    }

    public void Abandon()
    {
        if (_running is null)
        {
            return;
        }

        _abandoning = true;

        _running.Cancel();
    }

    private readonly record struct TurnOutcome(bool Produced, bool Failed, bool TimedOut, GenerationDiagnostic? Diagnostic);

    public Task RunAsync(
        GenerationRequest request,
        ConversationChoice current,
        CancellationToken token,
        bool listed = true)
    {
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        lock (_pendingGate)
        {
            if (_stopping)
            {
                return Task.CompletedTask;
            }

            _pending.Add(completion.Task);
        }

        _ = CompleteTurnAsync();

        return completion.Task;

        async Task CompleteTurnAsync()
        {
            try
            {
                await RunCoreAsync(request, current, token, listed);
                completion.TrySetResult();
            }
            catch (OperationCanceledException failure)
            {
                completion.TrySetCanceled(failure.CancellationToken);
            }
            catch (Exception failure)
            {
                completion.TrySetException(failure);
            }
            finally
            {
                lock (_pendingGate)
                {
                    _pending.Remove(completion.Task);
                }
            }
        }
    }

    private async Task RunCoreAsync(
        GenerationRequest request,
        ConversationChoice current,
        CancellationToken token,
        bool listed)
    {
        string workId = request.WorkId;

        _setRunning(true);
        _setStatus(string.Empty);

        _abandoning = false;
        _listed = listed;
        _reclaimReferences = request.References;

        using CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(token);
        using IDisposable ticket = _busy.Enter(current.Title);

        _running = source;

        bool abandoned = false;
        bool producedAny = false;
        bool advanced = false;
        bool handing = false;
        TurnOutcome outcome = default;
        ConversationHandoffMark? mark = null;
        long era = _transcript.Era;

        _transcript.Await();

        try
        {
            mark = _handoff.Mark(workId);

            GenerationRequest turn = request;

            for (int continuation = 0; ; continuation++)
            {
                outcome = await StreamTurnAsync(workId, turn, source, era);

                producedAny |= outcome.Produced;
                advanced |= _transcript.Era == era && _transcript.Advanced;

                await KeepAsync(request, current, era, token);

                if (source.IsCancellationRequested || _abandoning || _transcript.Era != era)
                {
                    break;
                }

                if (outcome.Failed || outcome.TimedOut)
                {
                    _logger.LogWarning("这一轮失败了，不再自动续跑：{Work}", workId);

                    break;
                }

                if (continuation < MaxContinues && (_transcript.ShouldContinue || _transcript.ShouldRecover))
                {
                    _logger.LogInformation(
                        _transcript.ShouldRecover
                            ? "这一轮抓到了原文却卡在半路收尾，自动续跑第 {Round} 次接着拆书：{Work}"
                            : "这一轮只执行了工具还没收口，自动续跑第 {Round} 次：{Work}",
                        continuation + 1,
                        workId);

                    turn = request with { Turn = new GenerationTurn.Resume() };

                    continue;
                }

                break;
            }
        }
        finally
        {
            if (_transcript.Era == era)
            {
                _transcript.Settle();

                _transcript.FinishStreaming();
            }

            try
            {
                await _runner.ConcludeAsync(request, producedAny, CancellationToken.None);
            }
            finally
            {
                abandoned = _abandoning || _transcript.Era != era;

                handing = !abandoned
                    && !source.IsCancellationRequested
                    && mark is not null
                    && _transcript.Carded(WorkDomains.BlueprintKey);

                if (!handing)
                {
                    Release();
                }
            }
        }

        try
        {
            if (abandoned)
            {
                return;
            }

            bool faulted = !source.IsCancellationRequested && (outcome.Failed || outcome.TimedOut);

            if (!faulted)
            {
                _transcript.OfferToolOnlyNotice(source.IsCancellationRequested);
            }

            if (source.IsCancellationRequested)
            {
                _setStatus(ChatText.StatusCancelled);

                _transcript.Offer();
            }
            else if (faulted || !producedAny)
            {
                GenerationDiagnostic diagnostic = outcome.Diagnostic ?? _transcript.Termination ?? new(GenerationCause.NoReply);
                _setStatus(WorkFeedback.Body(diagnostic));

                if (faulted || !_transcript.HasDiagnostic)
                {
                    _transcript.Diagnose(diagnostic);
                }

                if (!advanced)
                {
                    Reclaim(request.Turn);
                }
            }

            Flag();

            await RecordAsync(request, current, token);

            _transcript.Flush(workId);

            if (_transcript.Finished)
            {
                _planFinished();
            }

            if (handing && mark is { } marked)
            {
                await _handoff.OfferAsync(marked, Host(), source.Token);
            }
        }
        finally
        {
            if (handing)
            {
                Release();
            }
        }
    }

    private ConversationHandoffHost Host()
    {
        return new ConversationHandoffHost(
            value =>
            {
                if (!_abandoning)
                {
                    _setStatus(value);
                }
            },
            () => !_abandoning);
    }

    private void Release()
    {
        _running = null;
        _abandoning = false;
        _setRunning(false);
    }

    private async Task<TurnOutcome> StreamTurnAsync(
        string workId,
        GenerationRequest request,
        CancellationTokenSource source,
        long era)
    {
        _transcript.Begin(request.Turn, Directed(request, _listed));

        bool failed = false;
        bool timedOut = false;
        bool produced = false;
        GenerationDiagnostic? diagnostic = null;

        GenerationRequest attempt = request;

        for (int round = 1; ; round++)
        {
            using CancellationTokenSource deadline = new();
            using CancellationTokenSource linked =
                CancellationTokenSource.CreateLinkedTokenSource(source.Token, deadline.Token);

            bool received = false;
            bool attemptFailed = false;

            deadline.CancelAfter(FirstResponseTimeout);

            try
            {
                await foreach (GenerationUpdate update in _runner.RunAsync(attempt, linked.Token))
                {
                    if (_transcript.Era != era)
                    {
                        break;
                    }

                    if (linked.IsCancellationRequested)
                    {
                        if (_abandoning)
                        {
                            break;
                        }

                        if (Landed(update))
                        {
                            produced = true;

                            _transcript.Absorb(workId, update);
                        }

                        continue;
                    }

                    if (!received && update is not (GenerationUpdate.Waiting or GenerationUpdate.Usage
                        or GenerationUpdate.Completion or GenerationUpdate.Diagnostic))
                    {
                        received = true;

                        deadline.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);
                    }

                    if (Produced(update))
                    {
                        produced = true;
                    }

                    _transcript.Absorb(workId, update);
                }
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                _logger.LogInformation("本次生成等待已取消：{Work}", workId);
            }
            catch (Exception error)
            {
                attemptFailed = true;
                diagnostic = GenerationDiagnostics.FromException(error);

                _logger.LogWarning(
                    "对话生成失败，类型 {Type}，原因 {Cause}：{Work}",
                    error.GetType().Name,
                    diagnostic.Cause,
                    workId);
            }

            timedOut = deadline.IsCancellationRequested && !source.IsCancellationRequested;
            diagnostic = timedOut
                ? new GenerationDiagnostic(GenerationCause.FirstResponseTimeout) { Limit = (int)FirstResponseTimeout.TotalSeconds }
                : source.IsCancellationRequested
                    ? new(GenerationCause.Cancelled)
                    : attemptFailed
                        ? diagnostic
                        : _transcript.Termination;

            if (diagnostic is null && !produced)
            {
                diagnostic = new(GenerationCause.NoReply);
            }

            if (!_abandoning && _transcript.Era == era)
            {
                foreach (GenerationDiagnostic notice in _transcript.Diagnostics)
                {
                    await RememberDiagnosticAsync(request, notice);
                }

                if (diagnostic is not null && !_transcript.Diagnostics.Contains(diagnostic))
                {
                    await RememberDiagnosticAsync(request, diagnostic);
                }
            }

            bool terminal = diagnostic is { Cause: not (GenerationCause.NoReply or GenerationCause.FirstResponseTimeout
                or GenerationCause.RequestTimeout or GenerationCause.NetworkFailure) };

            if (source.IsCancellationRequested || produced || terminal || _transcript.Era != era)
            {
                failed = attemptFailed || terminal;

                break;
            }

            if (round < MaxAttempts)
            {
                _setStatus(WorkFeedback.Retrying);

                _logger.LogWarning("本轮尚无产出就失败或空返，第 {Round} 次退避重试：{Work}", round, workId);

                try
                {
                    await Task.Delay(Backoff(round), source.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                _setStatus(string.Empty);

                attempt = request with { Turn = new GenerationTurn.Resume { Previous = diagnostic } };

                continue;
            }

            failed = attemptFailed;

            break;
        }

        return new TurnOutcome(produced, failed, timedOut, diagnostic);
    }

    private async Task RememberDiagnosticAsync(GenerationRequest request, GenerationDiagnostic diagnostic)
    {
        try
        {
            await _runner.DiagnoseAsync(request, diagnostic, CancellationToken.None);
        }
        catch (Exception failure)
        {
            _logger.LogWarning("本轮原因没有写进模型历史，界面仍保留原原因；类型 {Type}，原因 {Cause}",
                failure.GetType().Name, diagnostic.Cause);
        }
    }

    private static ConversationDirect? Directed(GenerationRequest request, bool listed)
    {
        return request.EntryIds.Count > 0 && request.TargetKey.Length > 0
            ? new ConversationDirect(request.TargetKey, request.EntryIds) { Listed = listed }
            : null;
    }

    private static bool Landed(GenerationUpdate update)
    {
        return update is GenerationUpdate.Domain or GenerationUpdate.Plan;
    }

    private static bool Produced(GenerationUpdate update)
    {
        return update is GenerationUpdate.Text
            or GenerationUpdate.Reasoning
            or GenerationUpdate.Tool
            or GenerationUpdate.Search
            or GenerationUpdate.Domain
            or GenerationUpdate.Approval
            or GenerationUpdate.Progress
            or GenerationUpdate.Plan
            or GenerationUpdate.Issue;
    }

    private static TimeSpan Backoff(int attempt)
    {
        double doubled = RetryBaseDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));

        return TimeSpan.FromMilliseconds(doubled * (0.5d + Random.Shared.NextDouble()));
    }

    private async Task KeepAsync(
        GenerationRequest request,
        ConversationChoice conversation,
        long era,
        CancellationToken token)
    {
        if (conversation.IsDomain || _transcript.Era != era)
        {
            return;
        }

        string[] domains = [.. _transcript.DomainsThisTurn];

        await ReconcileAsync(request, conversation, era, token);

        if (_transcript.Era != era)
        {
            _logger.LogWarning("这一轮的显示已经换成别的内容，不再把它写回：{Session}", conversation.SessionKey);

            return;
        }

        await _sessions.SaveTranscriptAsync(
            request.WorkId,
            conversation.SessionKey,
            _transcript.Capture(),
            conversation.ScopeId,
            CancellationToken.None);

        await KeepDomainsAsync(request, domains);
    }

    private async Task KeepDomainsAsync(GenerationRequest request, IReadOnlyList<string> domains)
    {
        if (domains.Count == 0)
        {
            return;
        }

        foreach (string domainKey in domains)
        {
            try
            {
                GenerationHistory history = await _runner.HistoryAsync(
                    request.WorkId,
                    domainKey,
                    null,
                    CancellationToken.None);

                if (!history.Ready || history.Messages.Count == 0)
                {
                    continue;
                }

                await _sessions.SaveTranscriptAsync(
                    request.WorkId,
                    domainKey,
                    ConversationOutbound.Recorded(history.Messages),
                    null,
                    CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    private async Task ReconcileAsync(
        GenerationRequest request,
        ConversationChoice conversation,
        long era,
        CancellationToken token)
    {
        if (conversation.IsDomain)
        {
            return;
        }

        try
        {
            GenerationHistory history = await _runner.HistoryAsync(
                request.WorkId,
                conversation.SessionKey,
                conversation.ScopeId,
                token);

            if (_transcript.Era != era)
            {
                return;
            }

            ConversationPairs pairs = _transcript.Reconcile(history.Messages);

            if (pairs.Realigned > 0)
            {
                _logger.LogWarning(
                    "这一轮对完发现 {Count} 条消息身份对不上，已照模型历史改过来：{Session}",
                    pairs.Realigned,
                    conversation.SessionKey);
            }

            if (pairs.Holes.Count > 0)
            {
                _logger.LogWarning(
                    "这一轮对完模型历史仍缺 {Count} 处，下次打开会照显示记录补回：{Session}",
                    pairs.Holes.Count,
                    conversation.SessionKey);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("这一轮的身份核对被取消，下次打开时再对：{Session}", conversation.SessionKey);
        }
    }

    private void Reclaim(GenerationTurn turn)
    {
        if (turn is not GenerationTurn.Message spoken || _getDraft().Length > 0)
        {
            return;
        }

        _setDraft(spoken.Body);

        if (_references.Count == 0)
        {
            foreach (GenerationReference reference in _reclaimReferences)
            {
                _references.Add(reference);
            }
        }

        if (_attachments.Count == 0)
        {
            foreach (GenerationAttachment attachment in spoken.Attachments)
            {
                _attachments.Add(attachment);
            }
        }
    }

    private void Flag()
    {
        if (_transcript.Stepped == 0 || _transcript.Flagged == 0)
        {
            return;
        }

        _notifier.Show(
            NotificationLevel.Warning,
            WorksText.StatusBatchIssuesTitle,
            WorksText.StatusBatchIssuesMessage(_transcript.Stepped, _transcript.Flagged));
    }

    private async Task RecordAsync(
        GenerationRequest request,
        ConversationChoice conversation,
        CancellationToken token)
    {
        if (conversation.IsDomain)
        {
            return;
        }

        bool recorded = await _sessions.SaveTranscriptAsync(
            request.WorkId,
            conversation.SessionKey,
            _transcript.Capture(),
            conversation.ScopeId,
            token);

        if (!recorded)
        {
            _logger.LogWarning("显示记录比当前版本新，这一轮没有写进去：{Session}", conversation.SessionKey);

            _setStatus(WorksText.StatusTranscriptAhead);
        }

        (string provider, string model) = _endpoint();

        int turns = _sessions.Rows(request.WorkId)
            .FirstOrDefault(row => row.Id == conversation.SessionKey)?.Turns ?? 0;

        await _sessions.TouchAsync(
            request.WorkId,
            conversation.SessionKey,
            request.Turn is GenerationTurn.Message ? turns + 1 : turns,
            provider,
            model,
            token);
    }
}
