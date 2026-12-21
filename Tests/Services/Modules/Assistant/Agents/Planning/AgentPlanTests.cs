using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentPlanTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Session-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryStepRunsInCreationOrderAndTheAuthorHearsOneReportAtTheEnd()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Downstream", "下游"), ("Upstream", "上游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("两步都做完了");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("先铺上游再铺下游"));

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);
        Assert.Equal(
            [upstream.Key, downstream.Key],
            updates.OfType<GenerationUpdate.Domain>().Select(card => card.DomainKey));

        GenerationUpdate.Progress[] progress = [.. updates.OfType<GenerationUpdate.Progress>()];

        Assert.All(progress, step => Assert.Equal(GenerationProgressUnit.Step, step.Unit));
        Assert.All(progress, step => Assert.Equal(2, step.Total));
        Assert.Equal([1, 1, 2, 2], progress.Select(step => step.Completed));
        Assert.Equal(
            ["Upstream 0/1", "Upstream 1/1", "Downstream 0/1", "Downstream 1/1"],
            progress.Select(step => step.Label));

        Assert.Equal(4, fixture.Scripted.Calls);
        Assert.Equal("两步都做完了", Spoken(updates));
        Assert.Contains(RecordingDirectives.RecapNudge, fixture.Scripted.Tails[^1], StringComparison.Ordinal);
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:1/1；Downstream:Done:1/1",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);

        GenerationUpdate.Completion done = Assert.IsType<GenerationUpdate.Completion>(updates[^1]);

        Assert.False(done.Cancelled);

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.DoesNotContain(history.Messages, message => message.Body.Contains(RecordingDirectives.RecapNudge, StringComparison.Ordinal));
        Assert.StartsWith(RecordingDirectives.OutcomePrefix, Assert.Single(Composed(history)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSnapshotNamesEveryStepUpFrontAndTicksEachOneOffAsItLands()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("两步都做完了");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("先铺上游再铺下游"));

        GenerationUpdate.Plan[] snapshots = [.. updates.OfType<GenerationUpdate.Plan>()];

        Assert.NotEmpty(snapshots);
        Assert.All(snapshots, snapshot => Assert.Equal(2, snapshot.Lines.Count));

        GenerationUpdate.Plan first = snapshots[0];

        Assert.Equal(
            [AgentPlanLineState.Running, AgentPlanLineState.Pending],
            first.Lines.Select(line => line.State));
        Assert.Equal(["Upstream", "Downstream"], first.Lines.Select(line => line.DomainKey));

        GenerationUpdate.Plan last = snapshots[^1];

        Assert.All(last.Lines, line => Assert.Equal(AgentPlanLineState.Done, line.State));
        Assert.Equal(["Upstream 1/1", "Downstream 1/1"], last.Lines.Select(line => line.Label));
    }

    [Fact]
    public async Task ACountTheDomainTrimsToItsConfirmedScaleIsWhatThePlanCardAndTheRunUse()
    {
        SampleDomain upstream = new()
        {
            Key = "Upstream",
            Fitter = step => new AgentPlanStep(step.DomainKey, Json("{\"query\":\"上游\",\"count\":2}")),
            Planner = (step, tally) =>
            {
                int asked = step.Arguments.GetProperty("count").GetInt32();

                return tally.Done < asked ? new AgentPlanUnit(step.Arguments) { Asked = asked } : null;
            }
        };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        using JsonDocument steps = JsonDocument.Parse(
            "[{\"domain\":\"Upstream\",\"arguments\":{\"query\":\"上游\",\"count\":999}}]");

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, new Dictionary<string, object?>
            {
                ["steps"] = steps.RootElement.Clone()
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("做完了");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("铺上游"));

        GenerationUpdate.Plan last = updates.OfType<GenerationUpdate.Plan>().Last();

        Assert.Equal("Upstream 2/2", Assert.Single(last.Lines).Label);
        Assert.Equal(2, upstream.Writes.Count);
        Assert.DoesNotContain(
            updates.OfType<GenerationUpdate.Progress>(),
            progress => progress.Label.Contains("999", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ABlockedStepCarriesItsReasonAndTheRestReadAsUnrun()
    {
        SampleDomain upstream = new() { Key = "Upstream", Notice = "上游还缺前置" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("上游缺前置，先补上");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("先铺上游再铺下游"));

        GenerationUpdate.Plan last = updates.OfType<GenerationUpdate.Plan>().Last();

        Assert.Equal(
            [AgentPlanLineState.Stopped, AgentPlanLineState.Skipped],
            last.Lines.Select(line => line.State));
        Assert.Equal(["Upstream 0/1", "Downstream"], last.Lines.Select(line => line.Label));
    }

    [Fact]
    public async Task APlanStopsAtTheFirstBlockedStepAndLeavesTheRestUnrun()
    {
        SampleDomain upstream = new() { Key = "Upstream", Notice = "上游还缺前置" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("上游缺前置，先补上");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("先铺上游再铺下游"));

        Assert.Single(upstream.Prepared);
        Assert.Empty(upstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Equal(2, fixture.Scripted.Calls);
        Assert.Equal("上游缺前置，先补上", Spoken(updates));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Stopped:0/1:上游还缺前置；Downstream:Skipped:0/0",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StoppingMidPlanKeepsWhatFinishedAndSkipsTheReport()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("不该走到这里");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            updates.Add(update);

            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Equal(2, fixture.Scripted.Calls);
        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
        Assert.DoesNotContain("不该走到这里", Spoken(updates), StringComparison.Ordinal);

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.Equal(
            RecordingDirectives.OutcomePrefix
                + "Upstream:Done:1/1；Downstream:Skipped:0/0；"
                + RecordingDirectives.CancelledMark,
            Assert.Single(Composed(history)));
    }

    [Fact]
    public async Task ThePlanWaitsForTheAuthorsConfirmationBeforeAnyStepRuns()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(upstream);

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("上游做完了");

        List<GenerationUpdate> first = await Collect(fixture, Planned("铺一个上游"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        Assert.Equal(ComposeFunction.ToolName, waiting.Name);
        Assert.Equal(RecordingDirectives.PlannedPrefix + upstream.Key, waiting.Arguments);
        Assert.Empty(upstream.Prepared);
        Assert.Equal(1, fixture.Scripted.Calls);

        List<GenerationUpdate> second = await Collect(fixture, new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty)) { OperationId = GenerationOperation.Create() });

        Assert.Single(upstream.Writes);
        Assert.Equal(3, fixture.Scripted.Calls);
        Assert.Equal("上游做完了", Spoken(second));
    }

    [Fact]
    public async Task ApprovingForThisConversationStillAsksBeforeTheNextPlanBecauseAPlanHandsWorkToSubAgents()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(upstream);

        fixture.Scripted
            .Calling("call-plan-1", ComposeFunction.ToolName, Steps(("Upstream", "第一份")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一份做完了")
            .Turn()
            .Calling("call-plan-2", ComposeFunction.ToolName, Steps(("Upstream", "第二份")))
            .Turn();

        List<GenerationUpdate> first = await Collect(fixture, Planned("铺第一份"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        await Collect(fixture, new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Current)) { OperationId = GenerationOperation.Create() });

        List<GenerationUpdate> second = await Collect(fixture, Planned("再铺第二份"));

        GenerationUpdate.Approval again = Assert.Single(second.OfType<GenerationUpdate.Approval>());

        Assert.Equal("call-plan-2", again.CallId);
        Assert.Single(upstream.Writes);
    }

    [Fact]
    public async Task AStepThatNeedsSeveralBatchesKeepsGoingUntilItsCountIsMet()
    {
        SampleDomain upstream = new()
        {
            Key = "Upstream",
            Planner = (step, tally) => tally.Done < 3 ? new AgentPlanUnit(step.Arguments) { Asked = 3 } : null
        };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "三个上游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("{\"generated\":\"丙\"}")
            .Turn()
            .Says("三个都做完了");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("铺三个上游"));

        Assert.Equal(3, upstream.Writes.Count);
        Assert.Equal(5, fixture.Scripted.Calls);
        Assert.Equal(
            ["Upstream 0/3", "Upstream 1/3", "Upstream 2/3", "Upstream 3/3"],
            updates.OfType<GenerationUpdate.Progress>().Select(step => step.Label));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:3/3",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStrayPlanTheModelSchedulesWhileReportingIsWrittenOffInsteadOfRun()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Calling("call-again", ComposeFunction.ToolName, Steps(("Upstream", "再来一份")))
            .Turn()
            .Says("不该走到这里");

        await Collect(fixture, Planned("铺一个上游"));

        Assert.Single(upstream.Writes);
        Assert.Equal(3, fixture.Scripted.Calls);

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);
        IReadOnlyList<string> composed = Composed(history);

        Assert.Equal(2, composed.Count);
        Assert.StartsWith(RecordingDirectives.OutcomePrefix + "Upstream:Done:1/1", composed[0], StringComparison.Ordinal);
        Assert.Equal(RecordingDirectives.RepeatedPrefix + ComposeFunction.ToolName, composed[1]);
    }

    [Fact]
    public async Task APlanWithAStepMissingItsRequiredFieldsIsTurnedBackBeforeAnythingRuns()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        using JsonDocument steps = JsonDocument.Parse("[{\"domain\":\"Upstream\",\"arguments\":{}}]");

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, new Dictionary<string, object?>
            {
                ["steps"] = steps.RootElement.Clone()
            })
            .Turn()
            .Says("先问作者要什么");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("铺一个上游"));

        Assert.Empty(upstream.Prepared);
        Assert.Empty(updates.OfType<GenerationUpdate.Progress>());
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-plan" && tool.Summary.StartsWith(RecordingDirectives.MissingPrefix, StringComparison.Ordinal));
    }

    private static Dictionary<string, object?> Steps(params (string Domain, string Query)[] steps)
    {
        string rows = string.Join(
            ",",
            steps.Select(step => "{\"domain\":" + JsonSerializer.Serialize(step.Domain)
                + ",\"arguments\":{\"query\":" + JsonSerializer.Serialize(step.Query) + "}}"));

        using JsonDocument document = JsonDocument.Parse("[" + rows + "]");

        return new Dictionary<string, object?> { ["steps"] = document.RootElement.Clone() };
    }

    private static JsonElement Json(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    private static GenerationRequest Planned(string body)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan
        };
    }

    private static string Spoken(IEnumerable<GenerationUpdate> updates)
    {
        return string.Concat(updates.OfType<GenerationUpdate.Text>().Select(text => text.Delta));
    }

    private static IReadOnlyList<string> Composed(GenerationHistory history)
    {
        return
        [
            .. history.Messages
                .SelectMany(message => message.Steps)
                .Where(step => step.Name == ComposeFunction.ToolName)
                .Select(step => step.Body)
        ];
    }

    private static async Task<List<GenerationUpdate>> Collect(AgentsFixture fixture, GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        return updates;
    }
}
