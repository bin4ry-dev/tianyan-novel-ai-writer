using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentChaptersTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task AChapterThatFailsReviewIsMarkedShortAndTheNextChapterStillRuns()
    {
        SampleDomain domain = new();

        domain.Verdicts.Enqueue(new AgentReview(false, [new AgentIssue("ProseRefused", AgentIssueSeverity.Error)]));
        domain.Verdicts.Enqueue(AgentReview.Clean);

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}");

        List<GenerationUpdate> updates = await Collect(fixture, Direct(domain, "Sample-0001", "Sample-0002"));

        Assert.Single(domain.Writes);

        Assert.Equal(
            [AgentPlanLineState.Partial, AgentPlanLineState.Done],
            updates.OfType<GenerationUpdate.Plan>().Last().Lines.Select(line => line.State));

        Assert.Single(updates.OfType<GenerationUpdate.Domain>());
        Assert.False(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task AChapterThatThrowsStopsTheRunAndSaysWhyInsteadOfVanishing()
    {
        SampleDomain domain = new()
        {
            Fault = call => call.ScopeId == "Sample-0001"
                ? new InvalidOperationException("连接被对端提前断开")
                : null
        };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        List<GenerationUpdate> updates = await Collect(fixture, Direct(domain, "Sample-0001", "Sample-0002"));

        Assert.Empty(domain.Writes);
        Assert.Equal(["Sample-0001"], domain.Prepared.Select(call => call.ScopeId));

        IReadOnlyList<AgentPlanLine> lines = updates.OfType<GenerationUpdate.Plan>().Last().Lines;

        Assert.Equal(AgentPlanLineState.Stopped, lines[0].State);
        Assert.NotEqual(AgentPlanLineState.Done, lines[1].State);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Text>(),
            text => text.Delta == RecordingDirectives.FaultedPrefix + domain.Key + "|"
                + fixture.Directives.Feedback(new(GenerationCause.Unknown)));
        Assert.Equal(GenerationCause.Unknown, Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>()).Detail.Cause);
        Assert.Equal(GenerationCause.Unknown, Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Stop?.Cause);

        Assert.False(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task AChapterWhoseWriteLandedNothingShowsTheReasonAndIsMarkedShort()
    {
        SampleDomain domain = new()
        {
            Unwritten = [new AgentIssue("PolishWriteFailed", AgentIssueSeverity.Error)]
        };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        List<GenerationUpdate> updates = await Collect(fixture, Direct(domain, "Sample-0001"));

        Assert.Equal(
            AgentPlanLineState.Partial,
            Assert.Single(updates.OfType<GenerationUpdate.Plan>().Last().Lines).State);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Issue>(),
            issue => issue.Detail.RuleKey == "PolishWriteFailed");
    }

    [Fact]
    public async Task AStalledChapterIsStoppedWithTheStallAsItsReason()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Clients.Idle = new ModelIdlePolicy(
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(600),
            TimeSpan.FromSeconds(10));

        fixture.Scripted.HoldCall = 1;

        fixture.Scripted
            .Thinks("想到一半")
            .Says("{\"generated\":\"甲\"}");

        List<GenerationUpdate> updates = await Collect(fixture, Direct(domain, "Sample-0001"));

        Assert.Empty(domain.Writes);

        Assert.Equal(
            AgentPlanLineState.Stopped,
            Assert.Single(updates.OfType<GenerationUpdate.Plan>().Last().Lines).State);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Text>(),
            text => text.Delta == RecordingDirectives.FaultedPrefix + domain.Key + "|"
                + fixture.Directives.Feedback(new(GenerationCause.ModelIdleTimeout) { Limit = 1 }));
        GenerationDiagnostic diagnostic = Assert.Single(updates.OfType<GenerationUpdate.Diagnostic>()).Detail;
        Assert.Equal(GenerationCause.ModelIdleTimeout, diagnostic.Cause);
        Assert.Equal(1, diagnostic.Limit);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Working>(),
            beat => beat.Delta.Contains(RecordingDirectives.StalledPrefix, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACompletedCheckpointResumesWithoutWaitingForInputOrCallingTheModel()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        deadline.CancelAfter(TimeSpan.FromSeconds(5));

        using (FileSystemJsonCheckpointStore store = new(new DirectoryInfo(fixture.Checkpoints.Directory(WorkId))))
        {
            CheckpointManager manager = CheckpointManager.CreateJson(store);
            ChapterIterator iterator = new((cursor, _, _) => ValueTask.FromResult(cursor with { Index = cursor.Index + 1 }));
            WorkflowBuilder builder = new(iterator);

            builder.AddEdge<ChapterCursor>(iterator, iterator, cursor => cursor is not null && cursor.Index < cursor.Total);
            builder.WithOutputFrom(iterator);

            await using StreamingRun finished = await InProcessExecution.RunStreamingAsync(
                builder.Build(),
                new ChapterCursor(0, domain.Entries.Count),
                manager,
                string.Concat(WorkId, "-", SessionKey),
                deadline.Token);

            List<WorkflowEvent> events = [];

            await foreach (WorkflowEvent raised in finished.WatchStreamAsync(deadline.Token))
            {
                events.Add(raised);
            }

            Assert.NotEmpty(events);
            Assert.NotNull(finished.LastCheckpoint);
        }

        List<GenerationUpdate> updates = [];
        GenerationRequest resume = Direct(domain, "Sample-0001", "Sample-0002") with { Turn = new GenerationTurn.Resume() };

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(resume, deadline.Token))
        {
            updates.Add(update);
        }

        Assert.False(deadline.IsCancellationRequested, "已完成的检查点恢复后仍在等待输入");
        Assert.False(Assert.Single(updates.OfType<GenerationUpdate.Completion>()).Cancelled);
        Assert.Empty(updates.OfType<GenerationUpdate.Progress>());
        Assert.All(updates.OfType<GenerationUpdate.Plan>(), plan => Assert.Empty(plan.Lines));
        Assert.Empty(domain.Prepared);
        Assert.Empty(domain.Writes);
        Assert.Equal(0, fixture.Scripted.Calls);
        Assert.Contains(WorkId, fixture.Checkpoints.Cleared);
    }

    private static GenerationRequest Direct(SampleDomain domain, params string[] entryIds)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = entryIds
        };
    }

    private static async Task<List<GenerationUpdate>> Collect(AgentsFixture fixture, GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner
            .RunAsync(request, TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }
}
