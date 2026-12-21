using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentOrchestrator : IGenerationRunner
{
    public const string TitleArgument = "title";

    private readonly AgentGroup _group;

    private readonly IAgentDirectives _directives;

    private readonly IAgentCheckpointStore _checkpoints;

    private readonly TimeProvider _clock;

    private readonly ILogger<AgentOrchestrator> _logger;

    private readonly AgentUpdates _updates;

    private readonly AgentInbound _inbound;

    private readonly AgentRebuild _rebuild;

    private readonly AgentChapterRunner _chapters;

    private readonly AgentPlanRunner _plans;

    private readonly AgentPassRunner _passes;

    private readonly IGenerationScope _scope;

    private readonly IAgentDomainSource _domains;

    public AgentOrchestrator(
        AgentGroup group,
        AgentSessions sessions,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        IEnumerable<IAgentTool> tools,
        IAgentCheckpointStore checkpoints,
        IGenerationScope scope,
        TimeProvider clock,
        ILogger<AgentOrchestrator> logger)
    {
        _group = group;
        _domains = domains;
        _directives = directives;
        _checkpoints = checkpoints;
        _scope = scope;
        _clock = clock;
        _logger = logger;
        _updates = new AgentUpdates(Indexed(tools), domains, directives);
        _inbound = new AgentInbound(domains, directives, logger);
        _rebuild = new AgentRebuild(_inbound);
        _chapters = new AgentChapterRunner(group, domains, checkpoints, directives, scope, logger);
        _plans = new AgentPlanRunner(group, domains, directives, logger);
        _passes = new AgentPassRunner(group, sessions, _updates, directives, logger);
    }

    private static IReadOnlyDictionary<string, IAgentTool> Indexed(IEnumerable<IAgentTool> tools)
    {
        Dictionary<string, IAgentTool> byName = new(StringComparer.Ordinal);

        foreach (IAgentTool tool in tools)
        {
            byName[tool.Name] = tool;
        }

        return byName;
    }

    public IAsyncEnumerable<GenerationUpdate> RunAsync(GenerationRequest request, CancellationToken token)
    {
        if (request.OperationId.Trim().Length == 0)
        {
            throw new ArgumentException("这次生成没有操作标识，不进生成", nameof(request));
        }

        return AgentStream.Pumped(
            stop => Chaptered(request) ? _chapters.RunAsync(request, stop) : ScopedAsync(request, stop),
            token,
            _logger);
    }

    public ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token)
    {
        foreach (IAgentDomain domain in _domains.All)
        {
            domain.Complete(request.WorkId, request.OperationId.Trim());
        }

        return ValueTask.CompletedTask;
    }

    private static bool Chaptered(GenerationRequest request)
    {
        return AgentContext.Known(request.ModeKey) == GenerationModes.Plan && request.TargetKey.Length > 0;
    }

    private async IAsyncEnumerable<GenerationUpdate> ScopedAsync(
        GenerationRequest request,
        [EnumeratorCancellation] CancellationToken token)
    {
        using IDisposable lease = _group.Hold(request.WorkId);
        using IDisposable operation = _scope.Begin(request.OperationId.Trim());

        ExecutionContext? scoped = ExecutionContext.Capture();

        IAsyncEnumerator<GenerationUpdate> steps = StepAsync(request, token).GetAsyncEnumerator(token);

        AgentCleanup cleanup = new(_logger);

        try
        {
            while (true)
            {
                bool moved;

                try
                {
                    moved = await Within(scoped, () => steps.MoveNextAsync());
                }
                catch (Exception failure)
                {
                    cleanup.Failed(failure);
                    throw;
                }

                if (!moved)
                {
                    break;
                }

                yield return steps.Current;
            }
        }
        finally
        {
            await cleanup.AttemptAsync(() => Within(scoped, () => steps.DisposeAsync()));
            cleanup.Finish();
        }
    }

    private static ValueTask<bool> Within(ExecutionContext? scoped, Func<ValueTask<bool>> step)
    {
        if (scoped is null)
        {
            return step();
        }

        ValueTask<bool> pending = default;

        ExecutionContext.Run(scoped, _ => pending = step(), null);

        return pending;
    }

    private static ValueTask Within(ExecutionContext? scoped, Func<ValueTask> step)
    {
        if (scoped is null)
        {
            return step();
        }

        ValueTask pending = default;

        ExecutionContext.Run(scoped, _ => pending = step(), null);

        return pending;
    }

    public async ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return await _group.HistoryAsync(workId, sessionKey, scopeId, token);
    }

    public async ValueTask<GenerationRebuild> RebuildAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationMessage> messages,
        CancellationToken token)
    {
        return await _group.RebuildAsync(_rebuild, workId, sessionKey, scopeId, messages, token);
    }

    public async ValueTask<GenerationRebuild> MendAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationGap> gaps,
        CancellationToken token)
    {
        return await _group.MendAsync(_rebuild, workId, sessionKey, scopeId, gaps, token);
    }

    public async ValueTask RememberAsync(GenerationRequest request, CancellationToken token)
    {
        await _group.RememberAsync(request, token);
    }

    public async ValueTask DiagnoseAsync(
        GenerationRequest request,
        GenerationDiagnostic diagnostic,
        CancellationToken token)
    {
        using IDisposable lease = _group.Hold(request.WorkId);
        AgentHandle? handle = _domains.Find(request.SessionKey) is { } domain
            ? await _group.DomainAsync(domain, request.WorkId, request.ScopeId, token)
            : await _group.MainAsync(request, token);

        if (handle is not null && AgentFeedback.Remember(handle, diagnostic, _directives))
        {
            await _group.SaveAsync(handle, token);
        }
    }

    public async ValueTask ClearAsync(string workId, CancellationToken token)
    {
        await _group.ClearAsync(workId, token);

        _checkpoints.Clear(workId);
    }

    public void Release(string workId, string? sessionKey = null, string? scopeId = null)
    {
        _group.Release(workId, sessionKey, scopeId);
    }

    public void Forget()
    {
        _group.Forget();
    }

    public async ValueTask<bool> RemoveAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token)
    {
        return await _group.RemoveAsync(workId, sessionKey, scopeId, messageId, includeReply, token);
    }

    private async IAsyncEnumerable<GenerationUpdate> StepAsync(
        GenerationRequest request,
        [EnumeratorCancellation] CancellationToken token)
    {
        AgentHandle? handle;
        bool cancelled = false;
        ThoughtMeter meter = new(_clock);

        try
        {
            handle = await _group.MainAsync(request, token);
        }
        catch (OperationCanceledException)
        {
            handle = null;
            cancelled = true;
        }

        if (handle is null)
        {
            yield return new GenerationUpdate.Completion(cancelled, string.Empty)
            {
                Stop = new(cancelled ? GenerationCause.Cancelled : GenerationCause.ModelUnavailable)
            };

            yield break;
        }

        handle.Saved = false;

        if (request.Turn is not GenerationTurn.Approval)
        {
            handle.Sink.Begin();
        }

        if (request.Turn is GenerationTurn.Message spokenTurn)
        {
            handle.Dispatch?.Begin(spokenTurn.Attachments);
        }

        if (request.Turn is not GenerationTurn.Message)
        {
            IReadOnlyList<ToolApprovalRequestContent> standing = AgentInbound.Unanswered(handle);

            if (standing.Count > 0 && request.Turn is not GenerationTurn.Approval)
            {
                _logger.LogInformation(
                    "还有 {Count} 个调用确认等着作者答复，这一轮不叫模型，把确认重新交回界面",
                    standing.Count);

                foreach (ToolApprovalRequestContent pending in standing)
                {
                    handle.Pending[pending.ToolCall.CallId] = pending;

                    yield return new GenerationUpdate.Approval(
                        pending.ToolCall.CallId,
                        AgentUpdates.Named(pending.ToolCall),
                        _updates.Intended(request.WorkId, pending.ToolCall, handle.Dispatch));
                }

                yield return new GenerationUpdate.Completion(false, string.Empty);

                yield break;
            }
        }

        string mode = GenerationModes.Step;

        try
        {
            mode = await AgentGroup.ModeAsync(handle, token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        if (cancelled)
        {
            yield return new GenerationUpdate.Completion(true, string.Empty);

            yield break;
        }

        if (handle.Dispatch is { } dispatch)
        {
            dispatch.Planning = mode == GenerationModes.Plan;
        }

        ChatMessage? message = _inbound.Compose(handle, request);

        if (request.Turn is GenerationTurn.Resume { Plan: true }
            && handle.Dispatch is { } resuming
            && resuming.Pending is { } stopped)
        {
            resuming.Begin();

            _logger.LogInformation("作者点了接着跑，直接接着上一次停在第 {Ordinal} 步的计划往下做", stopped.Ordinal);

            AgentPass resumed = new(meter);

            await foreach (GenerationUpdate update in PlanAsync(
                handle,
                request.WorkId,
                AgentPlanOrder.Resuming(stopped.CallId, stopped),
                resumed,
                token))
            {
                yield return update;
            }

            yield return new GenerationUpdate.Usage(resumed.Tally.Input, resumed.Tally.Output, handle.Budget);

            yield return new GenerationUpdate.Completion(resumed.Cancelled || token.IsCancellationRequested, resumed.Tally.Reason)
            {
                Exhausted = resumed.Exhausted,
                Stop = resumed.Diagnostic
            };

            yield break;
        }

        if (message is null && request.Turn is not GenerationTurn.Resume)
        {
            yield return new GenerationUpdate.Completion(false, string.Empty);

            yield break;
        }

        AgentPass pass = new(meter);

        ChatMessage? spoken = request.Turn is GenerationTurn.Message ? message : null;

        await foreach (GenerationUpdate update in _passes.RunAsync(
            handle,
            request.WorkId,
            message,
            pass,
            token,
            spoken))
        {
            yield return update;
        }

        AgentPlanOrder? order = handle.Dispatch?.TakeScheduled();

        if (order is not null && (pass.Cancelled || pass.Exhausted || token.IsCancellationRequested))
        {
            _logger.LogWarning("排好的计划还没开始这一轮就收尾了，{Count} 步都没有执行", order.Steps.Count);

            GenerationDiagnostic notStarted = new(GenerationCause.PlanNotStarted) { Count = order.Steps.Count };
            Settle(handle, order.CallId, _directives.Feedback(notStarted));
            AgentFeedback.Remember(handle, notStarted, _directives);
            yield return new GenerationUpdate.Diagnostic(notStarted);

            await _group.SaveAsync(handle, CancellationToken.None);
        }
        else if (order is not null)
        {
            await foreach (GenerationUpdate update in PlanAsync(handle, request.WorkId, order, pass, token))
            {
                yield return update;
            }
        }

        yield return new GenerationUpdate.Usage(pass.Tally.Input, pass.Tally.Output, handle.Budget);

        yield return new GenerationUpdate.Completion(pass.Cancelled || token.IsCancellationRequested, pass.Tally.Reason)
        {
            Exhausted = pass.Exhausted,
            Stop = pass.Diagnostic
        };
    }

    private async IAsyncEnumerable<GenerationUpdate> PlanAsync(
        AgentHandle handle,
        string workId,
        AgentPlanOrder order,
        AgentPass pass,
        [EnumeratorCancellation] CancellationToken token)
    {
        order = order.Resumed is { } pending
            ? AgentPlanOrder.Resuming(order.CallId, pending.Fitted(_domains, workId))
            : order with { Steps = ComposeFunction.Fitted(order.Steps, _domains, workId) };
        AgentPlanRun run = new(order);
        bool written = false;
        string outcome = string.Empty;

        try
        {
            await foreach (GenerationUpdate update in _plans.RunAsync(workId, run, handle.Dispatch, token))
            {
                if (update is GenerationUpdate.Diagnostic diagnosed)
                {
                    AgentFeedback.Remember(handle, diagnosed.Detail, _directives);
                    pass.Diagnostic = diagnosed.Detail;
                }

                yield return update;
            }
        }
        finally
        {
            (written, outcome) = await ConcludeAsync(handle, order, run);
        }

        if (run.Cancelled || token.IsCancellationRequested)
        {
            pass.Cancelled = true;

            yield break;
        }

        if (_directives.Recap is not { Length: > 0 } recap)
        {
            yield break;
        }

        pass.Meter = new ThoughtMeter(_clock);

        ChatMessage asked = AgentHistory.Directed(written ? recap : string.Concat(outcome, "\n\n", recap));

        await foreach (GenerationUpdate update in _passes.RunAsync(handle, workId, asked, pass, token))
        {
            yield return update;
        }

        if (handle.Dispatch?.TakeScheduled() is { } stray)
        {
            _logger.LogWarning("汇报这一轮模型又排了一份 {Count} 步的计划，没有执行", stray.Steps.Count);

            Settle(handle, stray.CallId, _directives.Repeated(ComposeFunction.ToolName));

            await _group.SaveAsync(handle, CancellationToken.None);
        }
    }

    private async Task<(bool Written, string Outcome)> ConcludeAsync(
        AgentHandle handle,
        AgentPlanOrder order,
        AgentPlanRun run)
    {
        string outcome = _directives.Outcome(run.Report());
        bool written = Settle(handle, order.CallId, outcome);

        if (handle.Dispatch is { } dispatch)
        {
            AgentPlanPending? pending = run.Pending();

            dispatch.Pending = pending;

            if (pending is not null)
            {
                _logger.LogInformation(
                    "计划停在第 {Ordinal} 步，没做完的部分记进会话，作者让接着做时从这里接",
                    pending.Ordinal);
            }
        }

        await _group.SaveAsync(handle, CancellationToken.None);

        return (written, outcome);
    }

    private bool Settle(AgentHandle handle, string callId, string outcome)
    {
        if (callId.Length == 0
            || !handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history)
            || history is null)
        {
            _logger.LogWarning("计划的执行结果没有地方写回：{CallId}", callId);

            return false;
        }

        for (int index = history.Count - 1; index >= 0; index--)
        {
            foreach (AIContent content in history[index].Contents)
            {
                if (content is FunctionResultContent result
                    && string.Equals(result.CallId, callId, StringComparison.Ordinal))
                {
                    result.Result = outcome;

                    handle.Session.SetInMemoryChatHistory(history);

                    return true;
                }
            }
        }

        _logger.LogWarning("历史里找不到这份计划的调用，执行结果没有写回：{CallId}", callId);

        return false;
    }
}
