using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed record AgentPlanOrder(string CallId, IReadOnlyList<AgentPlanStep> Steps)
{
    public AgentPlanPending? Resumed { get; init; }

    public string Lead => Resumed is { } resumed && resumed.From < Steps.Count
        ? Steps[resumed.From].DomainKey
        : Steps.Count > 0 ? Steps[0].DomainKey : string.Empty;

    public static AgentPlanOrder Resuming(string callId, AgentPlanPending pending)
    {
        return new AgentPlanOrder(callId, pending.Order) { Resumed = pending };
    }
}

internal sealed class AgentPlanRun
{
    private readonly AgentPlanCursor? _restored;

    private AgentPlanCursor? _halted;

    public AgentPlanRun(AgentPlanOrder order)
    {
        Order = order;

        if (order.Resumed is not { } resumed)
        {
            return;
        }

        int from = Math.Clamp(resumed.From, 0, order.Steps.Count);

        for (int index = 0; index < from && index < resumed.Rows.Count; index++)
        {
            Rows.Add(resumed.Rows[index].Row(order.Steps[index]));
        }

        From = Rows.Count;
        _restored = From == from && from < order.Steps.Count ? resumed.Cursor?.Copy() : null;
    }

    public AgentPlanOrder Order { get; }

    public List<AgentPlanRow> Rows { get; } = [];

    public int From { get; }

    public bool Cancelled { get; set; }

    public int Active { get; set; } = -1;

    public AgentPlanCursor Cursor { get; set; } = new();

    public Task<AgentStepResult?>? Running { get; set; }

    public AgentStepTally? Tally { get; set; }

    public bool Stopped => Rows.Count > 0 && Rows[^1].State == AgentPlanState.Stopped;

    public AgentPlanCursor Take(int index)
    {
        if (index != From || _restored is not { } restored)
        {
            return new AgentPlanCursor();
        }

        AgentPlanCursor resumed = restored.Copy();

        resumed.Carried = resumed.Done;

        return resumed;
    }

    public void Halt(AgentPlanCursor cursor)
    {
        _halted = cursor.Copy();
    }

    public AgentPlanReport Report()
    {
        List<AgentPlanRow> rows = [.. Rows];

        for (int index = rows.Count; index < Order.Steps.Count; index++)
        {
            rows.Add(new AgentPlanRow(Order.Steps[index], AgentPlanState.Skipped));
        }

        return new AgentPlanReport(rows, Cancelled) { Resumable = Pending() is not null };
    }

    public AgentPlanPending? Pending()
    {
        int from;
        AgentPlanCursor? cursor = null;

        if (Stopped)
        {
            from = Rows.Count - 1;
            cursor = _halted?.Copy();
        }
        else if (Cancelled && Rows.Count < Order.Steps.Count)
        {
            from = Rows.Count;
        }
        else
        {
            return null;
        }

        if (cursor is not null)
        {
            cursor.Carried = 0;
        }

        return new AgentPlanPending
        {
            CallId = Order.CallId,
            Steps = [.. Order.Steps.Select(AgentPlanPendingStep.From)],
            Rows = [.. Rows.Take(from).Select(AgentPlanPendingRow.From)],
            From = from,
            Cursor = cursor
        };
    }
}

internal sealed class AgentPlanRunner
{
    private const int RoundCeiling = 1_000;

    private readonly IDomainHost _host;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    public AgentPlanRunner(
        IDomainHost host,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger)
    {
        _host = host;
        _domains = domains;
        _directives = directives;
        _logger = logger;
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        string workId,
        AgentPlanRun run,
        AgentDispatch? dispatch,
        [EnumeratorCancellation] CancellationToken token)
    {
        using CancellationTokenSource halt = CancellationTokenSource.CreateLinkedTokenSource(token);

        try
        {
            if (run.From > 0)
            {
                _logger.LogInformation(
                    "接着上一次停下的计划往下做：从第 {Ordinal} 步开始，这一步原本已产出 {Done} 条",
                    run.From + 1,
                    run.Take(run.From).Done);
            }

            yield return Snapshot(run, run.From, string.Empty);

            for (int index = run.From; index < run.Order.Steps.Count; index++)
            {
                if (run.Cancelled || run.Stopped)
                {
                    break;
                }

                AgentPlanStep step = run.Order.Steps[index];

                if (_domains.Find(step.DomainKey) is not { Callable: true } domain)
                {
                    _logger.LogWarning("计划第 {Ordinal} 步的域 {DomainKey} 不可调用，跳过", index + 1, step.DomainKey);

                    run.Rows.Add(new AgentPlanRow(step, AgentPlanState.Skipped));

                    yield return Snapshot(run, index + 1, string.Empty);

                    continue;
                }

                await foreach (GenerationUpdate update in StepAsync(workId, run, index, domain, dispatch, halt.Token))
                {
                    yield return update;
                }

                yield return Snapshot(run, index + 1, string.Empty);
            }

            yield return Snapshot(run, run.Order.Steps.Count, string.Empty);

            _logger.LogInformation(
                "计划执行收尾：共 {Total} 步，走完 {Rows} 步，{State}",
                run.Order.Steps.Count,
                run.Rows.Count,
                run.Cancelled ? "作者停下" : run.Stopped ? "中途停下" : "全部走完");
        }
        finally
        {
            await CloseAsync(run, halt);
        }
    }

    private async Task CloseAsync(AgentPlanRun run, CancellationTokenSource halt)
    {
        if (run.Active < 0 || run.Rows.Count > run.Active)
        {
            return;
        }

        await halt.CancelAsync();

        if (run.Running is { } running)
        {
            await running;
        }

        if (run.Tally is { } tally)
        {
            run.Cursor.Done += tally.Count;
        }

        run.Running = null;
        run.Tally = null;

        _logger.LogInformation(
            "计划在第 {Ordinal} 步中途被叫停，这一步已经落盘 {Done} 条，记下停点等作者接着做",
            run.Active + 1,
            run.Cursor.Done);

        Cancel(run);
    }

    private async IAsyncEnumerable<GenerationUpdate> StepAsync(
        string workId,
        AgentPlanRun run,
        int index,
        IAgentDomain domain,
        AgentDispatch? dispatch,
        [EnumeratorCancellation] CancellationToken token)
    {
        AgentPlanStep step = run.Order.Steps[index];
        int total = run.Order.Steps.Count;
        AgentPlanCursor cursor = run.Take(index);
        DomainSink sink = new();

        run.Active = index;
        run.Cursor = cursor;

        await using AgentBeats beats = new(sink);

        while (cursor.Rounds < RoundCeiling)
        {
            if (token.IsCancellationRequested)
            {
                Cancel(run);

                yield break;
            }

            AgentPlanUnit? unit = null;
            GenerationDiagnostic? failure = null;

            try
            {
                unit = await domain.NextAsync(workId, step, Tallied(cursor), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                run.Cancelled = true;
            }
            catch (Exception error)
            {
                failure = GenerationDiagnostics.FromException(error) with { Tool = domain.Key };
                _logger.LogWarning("计划第 {Ordinal} 步 {DomainKey} 排下一批时出错，计划停在这一步，类型 {Type}",
                    index + 1, domain.Key, error.GetType().Name);
            }

            if (run.Cancelled)
            {
                Cancel(run);

                yield break;
            }

            if (failure is not null)
            {
                string stopped = _directives.Feedback(failure);
                Close(run, AgentPlanState.Stopped, stopped, stopped);
                yield return new GenerationUpdate.Diagnostic(failure);
                yield break;
            }

            if (unit is null)
            {
                break;
            }

            if (unit.Remark.Length > 0)
            {
                cursor.Remark = unit.Remark;
            }

            if (unit.Notice.Length > 0)
            {
                _logger.LogInformation("计划第 {Ordinal} 步 {DomainKey} 被前置条件拦下", index + 1, domain.Key);

                Close(run, AgentPlanState.Stopped, unit.Notice, _directives.Held);
                yield return new GenerationUpdate.Diagnostic(new(GenerationCause.Prerequisite)
                {
                    Tool = domain.Key,
                    Detail = unit.Notice
                });
                yield break;
            }

            if (!cursor.Started)
            {
                cursor.Started = true;
                cursor.Asked = unit.Asked;
                cursor.Passed = Math.Max(cursor.Passed, unit.Passed);
            }

            if (!unit.Runs)
            {
                break;
            }

            yield return Progress(index, total, domain.Key, cursor.Done + cursor.Passed, cursor.Asked);
            yield return Snapshot(run, index, _directives.Progressed(domain.Key, cursor.Done + cursor.Passed, cursor.Asked));

            string? scope = unit.ScopeId ?? Scope(unit.Arguments);
            AgentStepTally tally = new();
            int counted = 0;

            run.Tally = tally;
            run.Running = Running(
                domain,
                workId,
                unit.Arguments,
                scope,
                sink,
                run.Order.CallId,
                index,
                tally,
                dispatch,
                token);

            await foreach (DomainBeat beat in beats.AlongsideAsync(run.Running, token))
            {
                foreach (GenerationUpdate echoed in AgentUpdates.Beat(beat))
                {
                    yield return echoed;
                }

                if (tally.Count != counted && tally.Count < tally.Asked)
                {
                    counted = tally.Count;

                    int reached = cursor.Done + counted + cursor.Passed;

                    yield return Progress(index, total, domain.Key, reached, cursor.Asked);
                    yield return Snapshot(run, index, _directives.Progressed(domain.Key, reached, cursor.Asked));
                }
            }

            AgentStepResult? result = await run.Running;

            cursor.Done += tally.Count;
            run.Running = null;
            run.Tally = null;

            foreach (GenerationUpdate update in AgentUpdates.Drained(sink))
            {
                yield return update;
            }

            if (result is null)
            {
                Cancel(run);

                yield break;
            }

            if (result.Blocked is { } reason)
            {
                Close(run, AgentPlanState.Stopped, reason, result.Cause);

                yield break;
            }

            cursor.Rounds++;

            if (result.Outcome is not null || tally.Count > 0)
            {
                continue;
            }

            if (scope is not { Length: > 0 } || cursor.Spent.Contains(scope))
            {
                break;
            }

            cursor.Spent.Add(scope);
        }

        if (cursor.Rounds >= RoundCeiling)
        {
            _logger.LogWarning("计划第 {Ordinal} 步 {DomainKey} 跑满了轮数上限，强制收尾", index + 1, domain.Key);
        }

        yield return Progress(index, total, domain.Key, cursor.Done + cursor.Passed, cursor.Asked);

        AgentPlanState state = cursor.Asked <= 0 || cursor.Done + cursor.Passed >= cursor.Asked
            ? AgentPlanState.Done
            : AgentPlanState.Partial;

        Close(run, state, cursor.Remark, string.Empty);

        _logger.LogInformation(
            "计划第 {Ordinal} 步 {DomainKey} 要 {Asked} 条，新产出 {Done} 条，原本已有 {Passed} 条",
            index + 1,
            domain.Key,
            cursor.Asked,
            cursor.Done,
            cursor.Passed);
    }

    private static void Cancel(AgentPlanRun run)
    {
        AgentPlanCursor cursor = run.Cursor;

        AgentPlanState reached = cursor.Started && cursor.Asked > 0 && cursor.Done + cursor.Passed >= cursor.Asked
            ? AgentPlanState.Done
            : AgentPlanState.Stopped;

        run.Cancelled = true;

        Close(run, reached, string.Empty, string.Empty);
    }

    private static void Close(AgentPlanRun run, AgentPlanState state, string reason, string cause)
    {
        if (run.Active < 0 || run.Rows.Count > run.Active)
        {
            return;
        }

        AgentPlanCursor cursor = run.Cursor;

        run.Rows.Add(new AgentPlanRow(run.Order.Steps[run.Active], state)
        {
            Asked = cursor.Asked,
            Produced = cursor.Done,
            Passed = cursor.Passed,
            Carried = cursor.Carried,
            Reason = reason,
            Cause = cause
        });

        if (state == AgentPlanState.Stopped)
        {
            run.Halt(cursor);
        }

        run.Active = -1;
    }

    private static AgentPlanTally Tallied(AgentPlanCursor cursor)
    {
        return new AgentPlanTally(cursor.Done, cursor.Rounds, cursor.Spent)
        {
            Asked = cursor.Started ? cursor.Asked : 0
        };
    }

    private async Task<AgentStepResult?> Running(
        IAgentDomain domain,
        string workId,
        JsonElement arguments,
        string? scope,
        DomainSink sink,
        string callId,
        int index,
        AgentStepTally tally,
        AgentDispatch? dispatch,
        CancellationToken token)
    {
        try
        {
            return await DomainStep.TryRunAsync(
                domain,
                workId,
                arguments,
                scope,
                _host,
                sink,
                _domains,
                _directives,
                _logger,
                dispatch,
                planned: true,
                reruns: true,
                token,
                callId,
                tally);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error)
        {
            _logger.LogWarning("计划第 {Ordinal} 步 {DomainKey} 执行出错，计划停在这一步，类型 {Type}",
                index + 1, domain.Key, error.GetType().Name);
            GenerationDiagnostic diagnostic = GenerationDiagnostics.FromException(error) with { Tool = domain.Key };
            sink.Diagnose(diagnostic);

            return new AgentStepResult(null, _directives.Feedback(diagnostic))
            {
                Cause = DomainStep.Reason(error, _directives),
                Diagnostic = diagnostic
            };
        }
    }

    private GenerationUpdate.Progress Progress(int index, int total, string domainKey, int done, int asked)
    {
        return new GenerationUpdate.Progress(index + 1, total, _directives.Progressed(domainKey, done, asked))
        {
            Unit = GenerationProgressUnit.Step
        };
    }

    private GenerationUpdate.Plan Snapshot(AgentPlanRun run, int active, string label)
    {
        IReadOnlyList<AgentPlanStep> steps = run.Order.Steps;
        List<AgentPlanLine> lines = new(steps.Count);

        for (int index = 0; index < steps.Count; index++)
        {
            AgentPlanStep step = steps[index];

            if (index < run.Rows.Count)
            {
                AgentPlanRow row = run.Rows[index];

                lines.Add(new AgentPlanLine(step.DomainKey, Settled(row), Landed(row.State))
                {
                    Detail = row.State == AgentPlanState.Stopped ? row.Cause : string.Empty
                });

                continue;
            }

            if (index == active && !run.Cancelled && !run.Stopped)
            {
                lines.Add(new AgentPlanLine(
                    step.DomainKey,
                    label.Length > 0 ? label : _directives.Step(step),
                    AgentPlanLineState.Running));

                continue;
            }

            lines.Add(new AgentPlanLine(
                step.DomainKey,
                _directives.Step(step),
                run.Cancelled || run.Stopped ? AgentPlanLineState.Skipped : AgentPlanLineState.Pending));
        }

        return new GenerationUpdate.Plan(lines);
    }

    private string Settled(AgentPlanRow row)
    {
        return row.Asked > 0
            ? _directives.Progressed(row.Step.DomainKey, row.Produced + row.Passed, row.Asked)
            : _directives.Step(row.Step);
    }

    private static AgentPlanLineState Landed(AgentPlanState state)
    {
        return state switch
        {
            AgentPlanState.Done => AgentPlanLineState.Done,
            AgentPlanState.Partial => AgentPlanLineState.Partial,
            AgentPlanState.Stopped => AgentPlanLineState.Stopped,
            _ => AgentPlanLineState.Skipped
        };
    }

    private static string? Scope(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(AgentTools.ScopeArgument, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is { Length: > 0 } scope
                ? scope
                : null;
    }
}
