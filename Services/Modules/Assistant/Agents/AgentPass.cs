using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentPass
{
    public AgentPass(ThoughtMeter meter)
    {
        Meter = meter;
    }

    public ThoughtMeter Meter { get; set; }

    public UsageTally Tally { get; } = new();

    public bool Cancelled { get; set; }

    public bool Exhausted { get; set; }

    public GenerationDiagnostic? Diagnostic { get; set; }
}

internal sealed class AgentWaiting
{
    private readonly object _gate = new();

    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    public bool Shown { get; set; }

    public bool Calling
    {
        get
        {
            lock (_gate)
            {
                return _open.Count > 0;
            }
        }
    }

    public void Expect(IEnumerable<string> callIds)
    {
        lock (_gate)
        {
            foreach (string callId in callIds)
            {
                _open.Add(callId);
            }
        }
    }

    public void Track(AgentResponseUpdate update)
    {
        lock (_gate)
        {
            foreach (AIContent content in update.Contents)
            {
                switch (content)
                {
                    case FunctionCallContent { CallId.Length: > 0 } call:
                        _open.Add(call.CallId);

                        break;

                    case FunctionResultContent { CallId.Length: > 0 } result:
                        _open.Remove(result.CallId);

                        break;
                }
            }
        }
    }
}

internal sealed class AgentPassRunner
{
    private const int MaxSpinRounds = 6;

    private readonly AgentGroup _group;

    private readonly AgentSessions _sessions;

    private readonly AgentUpdates _updates;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    public AgentPassRunner(
        AgentGroup group,
        AgentSessions sessions,
        AgentUpdates updates,
        IAgentDirectives directives,
        ILogger logger)
    {
        _group = group;
        _sessions = sessions;
        _updates = updates;
        _directives = directives;
        _logger = logger;
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        AgentHandle handle,
        string workId,
        ChatMessage? message,
        AgentPass pass,
        [EnumeratorCancellation] CancellationToken token,
        ChatMessage? spoken = null)
    {
        HashSet<string> resolving = Resolving(message);
        HashSet<string> rejected = Rejected(message);

        UsageTally tally = pass.Tally;
        ThoughtMeter meter = pass.Meter;
        string lastId = string.Empty;
        int spin = 0;
        bool productive = false;
        bool exhausted = false;
        bool cancelled = false;
        bool effective = false;
        GenerationDiagnostic? diagnostic = null;
        AgentSalvage salvage = new();

        IAsyncEnumerable<AgentResponseUpdate> stream = message is null
            ? handle.Agent.RunStreamingAsync(handle.Session, null, token)
            : handle.Agent.RunStreamingAsync(message, handle.Session, null, token);

        await using AgentRetention retention = new(
            () => Kept(handle, spoken)
                | Stopped(handle, spoken, salvage, cancelled, token)
                | Interrupted(handle, message, salvage, cancelled, token)
                | Remembered(handle, diagnostic),
            () => _group.SaveAsync(handle, CancellationToken.None),
            _logger);

        await using IAsyncEnumerator<AgentResponseUpdate> updates = stream.GetAsyncEnumerator(token);
        await using AgentBeats beats = new(handle.Sink);

        AgentWaiting waiting = new();

        waiting.Expect(resolving.Where(callId => !rejected.Contains(callId)));

        ModelIdlePolicy policy = _group.Idle;
        int limit = ModelIdlePolicy.Seconds(policy.Limit);

        await using AgentIdle idle = new(policy, _group.Clock, quiet =>
        {
            if (!waiting.Calling)
            {
                handle.Sink.Beat(new DomainBeat(string.Empty, string.Empty, string.Empty) { Waited = quiet });
            }
        });

        while (true)
        {
            AgentArrival arrival;

            try
            {
                arrival = await beats.NextAsync(updates, token);
            }
            catch (Exception failure)
            {
                retention.Failed(failure);
                diagnostic = token.IsCancellationRequested
                    ? new(GenerationCause.Cancelled)
                    : GenerationDiagnostics.FromException(failure);
                throw;
            }

            if (arrival.Cancelled)
            {
                cancelled = true;
                diagnostic = new(GenerationCause.Cancelled);

                break;
            }

            if (arrival.Beat is { } beat)
            {
                if (beat.Waited > TimeSpan.Zero)
                {
                    waiting.Shown = true;

                    yield return new GenerationUpdate.Waiting(ModelIdlePolicy.Seconds(beat.Waited), limit);

                    continue;
                }

                idle.Touch();

                foreach (GenerationUpdate echoed in AgentUpdates.Beat(beat))
                {
                    effective |= echoed is GenerationUpdate.Domain;
                    yield return echoed;
                }

                foreach (GenerationUpdate drained in AgentUpdates.Drained(handle.Sink))
                {
                    effective |= drained is GenerationUpdate.Domain or GenerationUpdate.Issue;
                    yield return drained;
                }

                continue;
            }

            if (arrival.Current is not { } current)
            {
                salvage.Finish();

                break;
            }

            idle.Touch();

            if (waiting.Shown)
            {
                waiting.Shown = false;

                yield return new GenerationUpdate.Waiting(0, limit);
            }

            waiting.Track(current);

            if (!string.IsNullOrEmpty(current.MessageId) && current.MessageId != lastId)
            {
                if (lastId.Length > 0)
                {
                    spin = productive ? 0 : spin + 1;

                    if (spin >= MaxSpinRounds)
                    {
                        _logger.LogWarning("模型连着 {Rounds} 轮没有产出，判定空转，收尾这一轮", spin);

                        exhausted = true;
                        diagnostic = new GenerationDiagnostic(GenerationCause.NoProgress)
                        {
                            Count = spin,
                            Limit = MaxSpinRounds
                        };

                        break;
                    }
                }

                lastId = current.MessageId;
                productive = false;
            }

            if (AgentUpdates.Acted(current) || AgentUpdates.Settled(current))
            {
                productive = true;
            }

            if (handle.Sink.Budget.Stopped is { } blocked
                && current.Contents.Any(content => content switch
                {
                    FunctionCallContent call => !handle.Sink.Budget.Handled(call.CallId),
                    ToolApprovalRequestContent asked => !handle.Sink.Budget.Handled(asked.ToolCall.CallId),
                    _ => false
                }))
            {
                diagnostic = blocked;
                exhausted = true;
                break;
            }

            salvage.Absorb(current);

            if (meter.Observe(
                    lastId,
                    AgentUpdates.Reasoned(current),
                    AgentUpdates.Acted(current),
                    AgentUpdates.Settled(current)) is int thought)
            {
                yield return new GenerationUpdate.Thought(thought);
            }

            foreach (GenerationUpdate mapped in _updates.Map(handle, workId, current, tally))
            {
                if (mapped is GenerationUpdate.Tool echoed
                    && echoed.CallId is { Length: > 0 } rejectedId
                    && rejected.Contains(rejectedId))
                {
                    continue;
                }

                effective |= mapped is GenerationUpdate.Text { Delta.Length: > 0 }
                    or GenerationUpdate.Domain or GenerationUpdate.Approval or GenerationUpdate.Plan;
                yield return mapped;
            }

            foreach (GenerationUpdate drained in AgentUpdates.Drained(handle.Sink))
            {
                effective |= drained is GenerationUpdate.Domain or GenerationUpdate.Issue;
                yield return drained;
            }
        }

        foreach (DomainBeat trailing in beats.Close())
        {
            foreach (GenerationUpdate echoed in AgentUpdates.Beat(trailing))
            {
                yield return echoed;
            }
        }

        if (meter.Finish() is int finalThought)
        {
            yield return new GenerationUpdate.Thought(finalThought);
        }

        AgentSessions.Remember(handle.Session, meter.Seconds);

        diagnostic ??= handle.Sink.Budget.Stopped ?? GenerationDiagnostics.Finished(tally.Reason);

        if (diagnostic is null && !effective && handle.Dispatch?.Scheduled != true)
        {
            diagnostic = new(tally.Reason == "tool_calls" ? GenerationCause.ToolRoundLimit : GenerationCause.NoReply);
        }

        exhausted |= handle.Sink.Budget.Stopped is not null;

        if (handle.Sink.Budget.Stopped is { } limited)
        {
            _logger.LogWarning("工具调用达到保护阈值，原因 {Cause}，工具 {Tool}，次数 {Count}，阈值 {Limit}",
                limited.Cause, limited.Tool, limited.Count, limited.Limit);
        }

        Kept(handle, spoken);
        Stopped(handle, spoken, salvage, cancelled, token);
        Interrupted(handle, message, salvage, cancelled, token);

        if (exhausted)
        {
            Sealed(handle);
        }

        Remembered(handle, diagnostic);
        retention.Settle();

        await _group.SaveAsync(handle, CancellationToken.None);

        foreach (GenerationUpdate drained in AgentUpdates.Drained(handle.Sink))
        {
            yield return drained;
        }

        pass.Cancelled |= cancelled;
        pass.Exhausted |= exhausted;
        pass.Diagnostic = diagnostic ?? pass.Diagnostic;
    }

    private bool Remembered(AgentHandle handle, GenerationDiagnostic? diagnostic)
    {
        bool changed = false;

        foreach (GenerationDiagnostic notice in handle.Sink.Notices)
        {
            changed |= AgentFeedback.Remember(handle, notice, _directives);
        }

        if (diagnostic is not null)
        {
            changed |= AgentFeedback.Remember(handle, diagnostic, _directives);
        }

        return changed;
    }

    private bool Kept(AgentHandle handle, ChatMessage? spoken)
    {
        return spoken is not null && _sessions.Retain(handle.Session, spoken, handle.SessionKey);
    }

    private bool Stopped(
        AgentHandle handle,
        ChatMessage? spoken,
        AgentSalvage salvage,
        bool cancelled,
        CancellationToken token)
    {
        if (spoken is null
            || salvage.Taken(AgentGroup.MainName) is not { Count: > 0 } said)
        {
            return false;
        }

        List<ChatMessage> history =
            handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? standing) && standing is not null
                ? standing
                : [];

        int added = AgentSalvage.Into(history, said);

        if (added == 0)
        {
            return false;
        }

        handle.Session.SetInMemoryChatHistory(history);

        _logger.LogWarning(
            "这一轮被叫停，模型已经说出口的 {Count} 条没记在会话里，已按原样补进历史再存盘：{SessionKey}",
            added,
            handle.SessionKey);

        return true;
    }

    private bool Interrupted(
        AgentHandle handle,
        ChatMessage? message,
        AgentSalvage salvage,
        bool cancelled,
        CancellationToken token)
    {
        if (message is null
            || (!cancelled && !token.IsCancellationRequested)
            || !handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history)
            || history is null)
        {
            return false;
        }

        int settled = AgentRepair.Interrupt(history, message, salvage.Result, _directives.Interrupted);

        if (settled == 0)
        {
            return false;
        }

        handle.Session.SetInMemoryChatHistory(history);

        _logger.LogWarning(
            "作者在批准过的调用执行到一半时叫停，{Count} 个调用按叫停记进历史，下一轮模型不会当它没发生：{SessionKey}",
            settled,
            handle.SessionKey);

        return true;
    }

    private void Sealed(AgentHandle handle)
    {
        if (!handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history) || history is null)
        {
            return;
        }

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Seal);

        if (!report.Mended)
        {
            return;
        }

        handle.Session.SetInMemoryChatHistory(history);
        handle.Pending.Clear();

        _logger.LogWarning(
            "这一轮空转收尾，清掉没执行完的调用（孤立结果 {Orphaned} 个，缺结果 {Dangling} 个，没答复的申请 {Closed} 个）：{SessionKey}",
            report.Orphaned,
            report.Dangling,
            report.Closed,
            handle.SessionKey);
    }

    private static HashSet<string> Resolving(ChatMessage? message)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);

        if (message is null)
        {
            return ids;
        }

        foreach (AIContent content in message.Contents)
        {
            if (content is ToolApprovalResponseContent response
                && response.ToolCall.CallId is { Length: > 0 } callId)
            {
                ids.Add(callId);
            }
        }

        return ids;
    }

    private static HashSet<string> Rejected(ChatMessage? message)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);

        if (message is null)
        {
            return ids;
        }

        foreach (AIContent content in message.Contents)
        {
            if (content is ToolApprovalResponseContent { Approved: false } response
                && response.ToolCall.CallId is { Length: > 0 } callId)
            {
                ids.Add(callId);
            }
        }

        return ids;
    }

    private sealed class AgentRetention : IAsyncDisposable
    {
        private readonly Func<bool> _keep;

        private readonly Func<ValueTask> _save;

        private readonly AgentCleanup _cleanup;

        private bool _settled;

        public AgentRetention(Func<bool> keep, Func<ValueTask> save, ILogger logger)
        {
            _keep = keep;
            _save = save;
            _cleanup = new(logger);
        }

        public void Failed(Exception failure)
        {
            _cleanup.Failed(failure);
        }

        public void Settle()
        {
            _settled = true;
        }

        public async ValueTask DisposeAsync()
        {
            if (_settled)
            {
                return;
            }

            _settled = true;

            await _cleanup.AttemptAsync(async () =>
            {
                if (_keep())
                {
                    await _save();
                }
            });
            _cleanup.Finish();
        }
    }
}
