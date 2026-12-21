using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed record ChapterCursor(int Index, int Total);

public sealed class ChapterProgressEvent : WorkflowEvent
{
    public ChapterProgressEvent(ChapterCursor cursor, string title)
        : base(cursor)
    {
        Cursor = cursor;
        Title = title;
    }

    public ChapterCursor Cursor { get; }

    public string Title { get; }
}

public sealed class ChapterEntriesEvent : WorkflowEvent
{
    public ChapterEntriesEvent(string domainKey, IReadOnlyList<AgentEntryRef> entries, long tokens)
        : base(entries)
    {
        DomainKey = domainKey;
        Entries = entries;
        Tokens = tokens;
    }

    public string DomainKey { get; }

    public IReadOnlyList<AgentEntryRef> Entries { get; }

    public long Tokens { get; }
}

public sealed class ChapterNoticeEvent : WorkflowEvent
{
    public ChapterNoticeEvent(string body)
        : base(body)
    {
        Body = body;
    }

    public string Body { get; }

    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed class ChapterIssueEvent : WorkflowEvent
{
    public ChapterIssueEvent(string domainKey, AgentIssue detail)
        : base(detail)
    {
        DomainKey = domainKey;
        Detail = detail;
    }

    public string DomainKey { get; }

    public AgentIssue Detail { get; }
}

public sealed class ChapterUsageEvent : WorkflowEvent
{
    public ChapterUsageEvent(long input, long output, int budget)
        : base(input)
    {
        Input = input;
        Output = output;
        Budget = budget;
    }

    public long Input { get; }

    public long Output { get; }

    public int Budget { get; }
}

public sealed class ChapterThoughtEvent : WorkflowEvent
{
    public ChapterThoughtEvent(string domainKey, string delta)
        : base(delta)
    {
        DomainKey = domainKey;
        Delta = delta;
    }

    public string DomainKey { get; }

    public string Delta { get; }
}

public sealed class ChapterSettledEvent : WorkflowEvent
{
    public ChapterSettledEvent(AgentPlanLineState state, string body)
        : base(state)
    {
        State = state;
        Body = body;
    }

    public AgentPlanLineState State { get; }

    public string Body { get; }

    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed class ChapterIterator : Executor<ChapterCursor, ChapterCursor>
{
    public const string ExecutorId = "Chapters";

    private readonly Func<ChapterCursor, IWorkflowContext, CancellationToken, ValueTask<ChapterCursor>> _step;

    public ChapterIterator(Func<ChapterCursor, IWorkflowContext, CancellationToken, ValueTask<ChapterCursor>> step)
        : base(ExecutorId)
    {
        _step = step;
    }

    public override ValueTask<ChapterCursor> HandleAsync(
        ChapterCursor message,
        IWorkflowContext context,
        CancellationToken cancellationToken)
    {
        return _step(message, context, cancellationToken);
    }
}

internal sealed class ChapterPlan
{
    private readonly string _domainKey;

    private readonly IReadOnlyList<AgentEntryRef> _entries;

    private readonly AgentPlanLineState[] _states;

    private int _from;

    private int _standing = -1;

    public ChapterPlan(string domainKey, IReadOnlyList<AgentEntryRef> entries, bool resumed)
    {
        _domainKey = domainKey;
        _entries = entries;
        _states = new AgentPlanLineState[entries.Count];
        _from = resumed ? -1 : 0;
    }

    public bool Opened => _from >= 0;

    public GenerationUpdate.Plan Reached(int index)
    {
        if (!Opened)
        {
            _from = Math.Clamp(index, 0, _entries.Count);
        }

        Close(AgentPlanLineState.Done);

        if (index >= _from && index < _states.Length)
        {
            _standing = index;
            _states[index] = AgentPlanLineState.Running;
        }

        return Snapshot();
    }

    public GenerationUpdate.Plan Passed()
    {
        return Closed(AgentPlanLineState.Skipped);
    }

    public GenerationUpdate.Plan Closed(AgentPlanLineState state)
    {
        Close(state);

        return Snapshot();
    }

    public GenerationUpdate.Plan Settled()
    {
        Close(AgentPlanLineState.Done);

        return Snapshot();
    }

    public GenerationUpdate.Plan Snapshot()
    {
        int from = Opened ? _from : _entries.Count;
        List<AgentPlanLine> lines = new(_entries.Count - from);

        for (int index = from; index < _entries.Count; index++)
        {
            lines.Add(new AgentPlanLine(_domainKey, _entries[index].Title, _states[index]));
        }

        return new GenerationUpdate.Plan(lines);
    }

    private void Close(AgentPlanLineState state)
    {
        if (_standing >= 0 && _states[_standing] == AgentPlanLineState.Running)
        {
            _states[_standing] = state;
        }

        _standing = -1;
    }
}

internal sealed class AgentChapterRunner
{
    private readonly AgentGroup _group;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentCheckpointStore _checkpoints;

    private readonly IAgentDirectives _directives;

    private readonly IGenerationScope _scope;

    private readonly ILogger _logger;

    public AgentChapterRunner(
        AgentGroup group,
        IAgentDomainSource domains,
        IAgentCheckpointStore checkpoints,
        IAgentDirectives directives,
        IGenerationScope scope,
        ILogger logger)
    {
        _group = group;
        _domains = domains;
        _checkpoints = checkpoints;
        _directives = directives;
        _scope = scope;
        _logger = logger;
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [EnumeratorCancellation] CancellationToken token)
    {
        using IDisposable lease = _group.Hold(request.WorkId);
        IAgentDomain? target = _domains.Find(request.TargetKey);
        bool cancelled = false;
        GenerationDiagnostic? diagnostic = null;

        if (target is null)
        {
            _logger.LogWarning("计划模式要一个已注册的目标域：{TargetKey}", request.TargetKey);

            yield return new GenerationUpdate.Completion(false, string.Empty)
            {
                Stop = new(GenerationCause.InvalidArguments) { Tool = request.TargetKey }
            };

            yield break;
        }

        if (!target.Callable)
        {
            _logger.LogWarning("域 {TargetKey} 只能由上游域内部转交，计划模式投不进去", request.TargetKey);

            yield return new GenerationUpdate.Completion(false, string.Empty)
            {
                Stop = new(GenerationCause.InvalidArguments) { Tool = request.TargetKey }
            };

            yield break;
        }

        if (request.EntryIds.Count == 0)
        {
            try
            {
                await _group.RememberAsync(request, token);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
        }

        IReadOnlyList<AgentEntryRef>? entries = null;

        try
        {
            entries = await target.ListAsync(request.WorkId, request.ScopeId, token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        if (entries is not null && request.EntryIds.Count > 0)
        {
            entries = Picked(entries, request.EntryIds);

            if (entries.Count == 0)
            {
                _logger.LogWarning(
                    "域 {TargetKey} 下一条都没有对上要直投的 {Asked} 条，直投跑不起来",
                    request.TargetKey,
                    request.EntryIds.Count);
            }
        }

        if (entries is null || entries.Count == 0)
        {
            yield return new GenerationUpdate.Completion(cancelled, string.Empty)
            {
                Stop = new(cancelled ? GenerationCause.Cancelled : GenerationCause.NoResult) { Tool = target.Key }
            };

            yield break;
        }

        using AgentResources resources = new(_logger);
        FileSystemJsonCheckpointStore store = resources.Own(new FileSystemJsonCheckpointStore(
            new DirectoryInfo(_checkpoints.Directory(request.WorkId))));
        CheckpointManager manager = CheckpointManager.CreateJson(store);

        Channel<WorkflowEvent> outbox = Channel.CreateUnbounded<WorkflowEvent>(
            new UnboundedChannelOptions { SingleReader = true });

        Workflow workflow = Loop(request, target, entries, new UsageTally(), outbox.Writer, token);
        string runId = string.Concat(request.WorkId, "-", request.SessionKey);

        StreamingRun? run;

        try
        {
            run = await StartAsync(request, workflow, manager, runId, entries.Count, token);
        }
        catch (OperationCanceledException)
        {
            run = null;
            cancelled = true;
        }

        if (run is null)
        {
            yield return new GenerationUpdate.Completion(cancelled, string.Empty)
            {
                Stop = new(cancelled ? GenerationCause.Cancelled : GenerationCause.Unknown) { Tool = target.Key }
            };

            yield break;
        }

        ChapterPlan? plan = request.EntryIds.Count > 0
            ? new ChapterPlan(target.Key, entries, request.Turn is GenerationTurn.Resume)
            : null;

        using CancellationTokenSource watch = CancellationTokenSource.CreateLinkedTokenSource(token);

        Task watching = WatchAsync(run, outbox.Writer, watch.Token);
        AgentCleanup cleanup = new(_logger);

        try
        {
            if (plan is { Opened: true })
            {
                yield return plan.Snapshot();
            }

            while (true)
            {
                try
                {
                    if (!await outbox.Reader.WaitToReadAsync(token))
                    {
                        break;
                    }
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;

                    break;
                }
                catch (Exception failure)
                {
                    cleanup.Failed(failure);
                    throw;
                }

                if (!outbox.Reader.TryRead(out WorkflowEvent? current))
                {
                    continue;
                }

                switch (current)
                {
                    case ChapterThoughtEvent thought:
                        yield return new GenerationUpdate.Working(thought.DomainKey, string.Empty, thought.Delta);

                        break;

                    case ChapterProgressEvent progress:
                        yield return new GenerationUpdate.Progress(
                            progress.Cursor.Index + 1,
                            progress.Cursor.Total,
                            progress.Title);

                        if (plan is not null)
                        {
                            yield return plan.Reached(progress.Cursor.Index);
                        }

                        break;

                    case ChapterEntriesEvent written:
                        yield return new GenerationUpdate.Domain(written.DomainKey, written.Entries)
                        {
                            Tokens = written.Tokens
                        };

                        break;

                    case ChapterIssueEvent reported:
                        yield return new GenerationUpdate.Issue(reported.DomainKey, reported.Detail);

                        break;

                    case ChapterNoticeEvent stopped:
                        if (stopped.Diagnostic is { } notice)
                        {
                            yield return new GenerationUpdate.Diagnostic(notice);
                        }

                        yield return new GenerationUpdate.Text(stopped.Body);

                        if (plan is not null)
                        {
                            yield return plan.Passed();
                        }

                        break;

                    case ChapterSettledEvent settled:
                        if (settled.Diagnostic is { } cause)
                        {
                            diagnostic = cause;
                            yield return new GenerationUpdate.Diagnostic(cause);
                        }

                        if (settled.Body.Length > 0)
                        {
                            yield return new GenerationUpdate.Text(settled.Body);
                        }

                        if (plan is not null)
                        {
                            yield return plan.Closed(settled.State);
                        }

                        break;

                    case ChapterUsageEvent spent:
                        yield return new GenerationUpdate.Usage(spent.Input, spent.Output, spent.Budget);

                        break;

                    case AgentResponseUpdateEvent forwarded:
                        yield return new GenerationUpdate.Text(forwarded.Update.Text);

                        break;

                    case ExecutorFailedEvent or WorkflowErrorEvent:
                        Exception? broken = Broken(current);

                        diagnostic = broken is null
                            ? new(GenerationCause.Unknown) { Tool = target.Key }
                            : GenerationDiagnostics.FromException(broken) with { Tool = target.Key };
                        _logger.LogWarning("直投工作流出错，这一轮停在当前这一章，类型 {Type}：{TargetKey}",
                            broken?.GetType().Name ?? string.Empty, target.Key);
                        yield return new GenerationUpdate.Diagnostic(diagnostic);
                        yield return new GenerationUpdate.Text(_directives.Feedback(diagnostic));

                        if (plan is not null)
                        {
                            yield return plan.Closed(AgentPlanLineState.Stopped);
                        }

                        break;
                }
            }
        }
        finally
        {
            await cleanup.AttemptAsync(() => new ValueTask(watch.CancelAsync()));
            await cleanup.AttemptAsync(() => run.DisposeAsync());
            await cleanup.WaitAsync(watching, watch.Token);
            resources.Dispose();
            cleanup.Finish();
        }

        bool halted = cancelled || token.IsCancellationRequested;

        if (!halted)
        {
            _checkpoints.Clear(request.WorkId);
        }

        if (plan is not null && !halted)
        {
            yield return plan.Settled();
        }

        yield return new GenerationUpdate.Completion(halted, string.Empty)
        {
            Stop = halted ? new(GenerationCause.Cancelled) : diagnostic
        };
    }

    private static async Task WatchAsync(StreamingRun run, ChannelWriter<WorkflowEvent> outbox, CancellationToken token)
    {
        try
        {
            await foreach (WorkflowEvent raised in run.WatchStreamAsync(token).WithCancellation(token))
            {
                if (raised is AgentResponseUpdateEvent or ExecutorFailedEvent or WorkflowErrorEvent)
                {
                    outbox.TryWrite(raised);
                }
            }
        }
        finally
        {
            outbox.TryComplete();
        }
    }

    private static Exception? Broken(WorkflowEvent raised)
    {
        return raised switch
        {
            WorkflowErrorEvent failed => failed.Exception,
            _ => raised.Data as Exception
        };
    }

    private static IReadOnlyList<AgentEntryRef> Picked(
        IReadOnlyList<AgentEntryRef> entries,
        IReadOnlyList<string> asked)
    {
        Dictionary<string, AgentEntryRef> byId = new(StringComparer.Ordinal);

        foreach (AgentEntryRef entry in entries)
        {
            byId[entry.EntryId] = entry;
        }

        List<AgentEntryRef> picked = [];

        foreach (string entryId in asked)
        {
            if (byId.TryGetValue(entryId, out AgentEntryRef? found))
            {
                picked.Add(found);
            }
        }

        return picked;
    }

    private async ValueTask<StreamingRun> StartAsync(
        GenerationRequest request,
        Workflow workflow,
        CheckpointManager manager,
        string runId,
        int total,
        CancellationToken token)
    {
        if (request.Turn is GenerationTurn.Resume)
        {
            CheckpointInfo? point = await manager.GetLatestCheckpointAsync(runId, token);

            if (point is not null)
            {
                StreamingRun resumed = await InProcessExecution.OpenStreamingAsync(workflow, manager, runId, token);

                try
                {
                    await resumed.RestoreCheckpointAsync(point, token);

                    return resumed;
                }
                catch
                {
                    await resumed.DisposeAsync();

                    throw;
                }
            }

            _logger.LogWarning("没有可以续跑的检查点，改从头跑：{RunId}", runId);
        }

        return await InProcessExecution.RunStreamingAsync(
            workflow,
            new ChapterCursor(0, total),
            manager,
            runId,
            token);
    }

    private Workflow Loop(
        GenerationRequest request,
        IAgentDomain target,
        IReadOnlyList<AgentEntryRef> entries,
        UsageTally tally,
        ChannelWriter<WorkflowEvent> outbox,
        CancellationToken stop)
    {
        ChapterIterator iterator = new((cursor, _, token) => StepChapterAsync(
            request,
            target,
            entries,
            tally,
            outbox,
            cursor,
            stop,
            token));

        WorkflowBuilder builder = new(iterator);

        builder.AddEdge<ChapterCursor>(
            iterator,
            iterator,
            cursor => cursor is not null && cursor.Index < cursor.Total);
        builder.WithOutputFrom(iterator);

        return builder.Build();
    }

    private async ValueTask<ChapterCursor> StepChapterAsync(
        GenerationRequest request,
        IAgentDomain target,
        IReadOnlyList<AgentEntryRef> entries,
        UsageTally tally,
        ChannelWriter<WorkflowEvent> outbox,
        ChapterCursor cursor,
        CancellationToken stop,
        CancellationToken step)
    {
        if (cursor.Index >= entries.Count)
        {
            return cursor;
        }

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(stop, step);

        CancellationToken token = linked.Token;
        AgentEntryRef entry = entries[cursor.Index];

        outbox.TryWrite(new ChapterProgressEvent(cursor, entry.Title));

        string operationId = GenerationOperation.Derive(request.OperationId, entry.EntryId);
        AgentStepTally writes = new();

        try
        {
            using IDisposable operation = _scope.Begin(operationId);

            await ChapterAsync(request, target, entry, tally, writes, outbox, cursor, token);
        }
        catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
        {
            _logger.LogWarning(
                "域 {DomainKey} 的第 {Ordinal} 章调用出错，这一轮停在这一章：{EntryId}，类型 {Type}",
                target.Key,
                cursor.Index + 1,
                entry.EntryId,
                error.GetType().Name);

            outbox.TryWrite(new ChapterSettledEvent(
                AgentPlanLineState.Stopped,
                _directives.Faulted(target.Key, DomainStep.Reason(error, _directives)))
            {
                Diagnostic = GenerationDiagnostics.FromException(error) with { Tool = target.Key }
            });

            return cursor with { Index = cursor.Total };
        }
        finally
        {
            foreach (IAgentDomain domain in _domains.All)
            {
                domain.Complete(request.WorkId, operationId);
            }
        }

        return cursor with { Index = cursor.Index + 1 };
    }

    private async ValueTask ChapterAsync(
        GenerationRequest request,
        IAgentDomain target,
        AgentEntryRef entry,
        UsageTally tally,
        AgentStepTally writes,
        ChannelWriter<WorkflowEvent> outbox,
        ChapterCursor cursor,
        CancellationToken token)
    {
        AIFunctionArguments seed = new()
        {
            [AgentTools.EntryArgument] = entry.EntryId,
            [AgentOrchestrator.TitleArgument] = entry.Title
        };

        AgentDomainCall call = new(request.WorkId, target.Key)
        {
            ScopeId = request.EntryIds.Count > 0 ? entry.EntryId : request.ScopeId,
            Arguments = AgentTools.Pack(seed),
            Batch = 1
        };

        AgentPreparation prepared = await target.PrepareAsync(call, token);

        call = prepared.Call;

        if (AgentNotices.Read(call.Arguments) is { Length: > 0 } notice)
        {
            _logger.LogWarning(
                "第 {Ordinal} 章的前置检查没过，这一章跳过：{EntryId}",
                cursor.Index + 1,
                entry.EntryId);

            outbox.TryWrite(new ChapterNoticeEvent(notice)
            {
                Diagnostic = new(GenerationCause.Prerequisite) { Tool = target.Key, Detail = notice }
            });

            return;
        }

        GenerationDiagnostic? reportedFailure = null;
        AgentAttempt? attempt = await AgentRewrites.RunAsync(
            target,
            prepared,
            _group,
            run =>
            {
                tally.Add(run.InputTokens, run.OutputTokens);

                outbox.TryWrite(new ChapterUsageEvent(tally.Input, tally.Output, run.Budget));

                return ValueTask.CompletedTask;
            },
            owed =>
            {
                outbox.TryWrite(new ChapterEntriesEvent(
                    owed.Call.DomainKey,
                    owed.Call.Entries,
                    owed.Call.Tokens));

                foreach (AgentIssue issue in owed.Review.Issues)
                {
                    outbox.TryWrite(new ChapterIssueEvent(owed.Call.DomainKey, issue));
                }

                return ValueTask.CompletedTask;
            },
            token,
            beat =>
            {
                reportedFailure = beat.Diagnostic ?? reportedFailure;

                if (request.EntryIds.Count > 0 && beat.Delta.Length > 0)
                {
                    outbox.TryWrite(new ChapterThoughtEvent(target.Key, beat.Delta));
                }
            },
            writes.Mark,
            _domains,
            _logger);

        bool landed = false;

        if (attempt is null)
        {
            _logger.LogWarning(
                "域 {DomainKey} 的第 {Ordinal} 章子 agent 没有交出结果：{EntryId}",
                target.Key,
                cursor.Index + 1,
                entry.EntryId);
        }
        else
        {
            bool refused = !attempt.Review.Passed && target.DiscardsOnFailedReview;

            foreach (AgentIssue issue in attempt.Review.Issues)
            {
                if (refused && issue.Severity != AgentIssueSeverity.Error)
                {
                    continue;
                }

                outbox.TryWrite(new ChapterIssueEvent(target.Key, issue));
            }

            if (!attempt.Review.Passed)
            {
                _logger.LogWarning(
                    "域 {DomainKey} 的第 {Ordinal} 章重写 {Rounds} 轮之后仍然没过校验：{Rules}",
                    target.Key,
                    cursor.Index + 1,
                    attempt.Rounds,
                    string.Join("，", attempt.Review.Issues.Select(issue => issue.RuleKey)));
            }

            if (attempt.Review.Passed || !target.DiscardsOnFailedReview)
            {
                AgentDomainCall written = attempt.Settled
                    ? attempt.Call
                    : await target.WriteAsync(attempt.Call, token);

                writes.Mark();

                foreach (AgentIssue issue in written.Issues)
                {
                    outbox.TryWrite(new ChapterIssueEvent(target.Key, issue));
                }

                if (written.Entries.Count > 0)
                {
                    landed = true;

                    outbox.TryWrite(new ChapterEntriesEvent(target.Key, written.Entries, written.Tokens));
                }
            }
        }

        outbox.TryWrite(new ChapterSettledEvent(
            landed ? AgentPlanLineState.Done : AgentPlanLineState.Partial,
            string.Empty)
        {
            Diagnostic = reportedFailure ?? (landed
                ? null
                : new(attempt is { Review.Passed: false } ? GenerationCause.ValidationFailed : GenerationCause.NoResult)
                {
                    Tool = target.Key
                })
        });
    }
}
