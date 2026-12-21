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

public class AgentPlanResumeTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Session-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyTargetsAreRefittedForBothResumeEntrances(bool button)
    {
        using JsonDocument fitted = JsonDocument.Parse("{\"query\":\"上游\",\"count\":2}");
        SampleDomain domain = new()
        {
            Key = "Upstream",
            Batch = 8,
            Fitter = step => step with { Arguments = fitted.RootElement.Clone() },
            Planner = (step, tally) => tally.Done < 2 ? new AgentPlanUnit(step.Arguments) { Asked = 2 } : null
        };
        using AgentsFixture fixture = new(domain);
        fixture.Approvals.Remember();
        fixture.Scripted.Calling("plan", ComposeFunction.ToolName, Steps(("Upstream", "上游")))
            .Turn().Says("{\"generated\":\"甲\"}").Turn();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("两条"), stop.Token))
        {
            if (update is GenerationUpdate.Domain)
            {
                stop.Cancel();
            }
        }

        AgentHandle handle = (await fixture.Group.MainAsync(Planned("继续"), Token))!;
        AgentPlanPending pending = handle.Dispatch!.Pending!;
        Assert.Single(domain.Writes);
        Assert.Equal(1, pending.Cursor!.Done);
        using JsonDocument legacy = JsonDocument.Parse("{\"query\":\"上游\",\"count\":999}");
        pending.Steps[0].Arguments = legacy.RootElement.Clone();
        pending.Cursor!.Asked = 999;
        handle.Dispatch.Pending = pending;

        if (!button)
        {
            fixture.Scripted.Calling("resume", ComposeFunction.ToolName, Resume()).Turn();
        }

        fixture.Scripted.Says("{\"generated\":\"乙\"}").Turn().Says("完成");
        GenerationRequest request = button
            ? Planned("继续") with { Turn = new GenerationTurn.Resume { Plan = true } }
            : Planned("继续");
        List<GenerationUpdate> updates = await Collect(fixture, request);
        Assert.Equal(2, domain.Writes.Count);
        Assert.Equal("Upstream 2/2", Assert.Single(updates.OfType<GenerationUpdate.Plan>().Last().Lines).Label);
        Assert.Null(handle.Dispatch.Pending);
    }

    [Fact]
    public async Task StoppingMidPlanRecordsTheStopAndResumeCarriesOnWithoutRedoingAnything()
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
            .Calling("call-resume", ComposeFunction.ToolName, Resume())
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("剩下的也做完了");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);

        GenerationHistory stopped = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.Contains(
            "Upstream:Done:1/1；Downstream:Skipped:0/0；" + RecordingDirectives.CancelledMark,
            Assert.Single(Composed(stopped)),
            StringComparison.Ordinal);

        List<GenerationUpdate> resumed = await Collect(fixture, Planned("继续"));

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);
        Assert.Equal("剩下的也做完了", Spoken(resumed));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:1/1；Downstream:Done:1/1",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);

        GenerationUpdate.Plan last = resumed.OfType<GenerationUpdate.Plan>().Last();

        Assert.All(last.Lines, line => Assert.Equal(AgentPlanLineState.Done, line.State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheResumeButtonPicksUpTheStoppedPlanWithoutAskingTheModel(bool releaseWork)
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
            .Says("剩下的做完了");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        int before = fixture.Scripted.Calls;

        if (releaseWork)
        {
            fixture.Runner.Release(WorkId);
            Assert.True(fixture.Group.CachedHandles > 0, "待续跑计划的句柄被淘汰了");
        }

        List<GenerationUpdate> resumed = await Collect(fixture, new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Resume { Plan = true })
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan
        });

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);
        Assert.Equal(before + 2, fixture.Scripted.Calls);
        Assert.Equal("剩下的做完了", Spoken(resumed));

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.StartsWith(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:1/1；Downstream:Done:1/1",
            Assert.Single(Composed(history)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStepThatFailsHalfwayCountsWhatLandedAndResumeAsksOnlyForTheRest()
    {
        int writes = 0;

        SampleDomain upstream = new()
        {
            Key = "Upstream",
            Asked = 4,
            Paced = 2,
            WritesBatch = true,
            WriteFault = written => ++writes == 2 && written == 2
                ? new System.Net.Http.HttpRequestException("中转断开了")
                : null,
            Planner = (step, tally) => tally.Done < 4
                ? new AgentPlanUnit(Counted(step.Arguments, 4 - tally.Done)) { Asked = 4 }
                : null
        };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "四条上游")))
            .Turn()
            .Says("{\"generated\":\"甲乙\"}")
            .Turn()
            .Says("{\"generated\":\"丙丁\"}")
            .Turn()
            .Says("第二批断了，已经做好两条")
            .Turn()
            .Calling("call-resume", ComposeFunction.ToolName, Resume())
            .Turn()
            .Says("{\"generated\":\"丙丁\"}")
            .Turn()
            .Says("补齐了");

        List<GenerationUpdate> first = await Collect(fixture, Planned("铺四条上游"));

        Assert.Equal(2, upstream.Writes.Count);
        Assert.Equal(
            2,
            first.OfType<GenerationUpdate.Domain>().Sum(card => card.Entries.Count));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Stopped:2/4",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);

        GenerationUpdate.Plan halted = first.OfType<GenerationUpdate.Plan>().Last();

        Assert.Equal(AgentPlanLineState.Stopped, Assert.Single(halted.Lines).State);
        Assert.Equal("Upstream 2/4", halted.Lines[0].Label);
        Assert.Equal(GenerationCause.NetworkFailure, GenerationDiagnostics.Unpack(halted.Lines[0].Detail).Cause);
        Assert.DoesNotContain("中转断开了", halted.Lines[0].Detail, StringComparison.Ordinal);
        Assert.Contains(first.OfType<GenerationUpdate.Diagnostic>(), update => update.Detail.Cause == GenerationCause.NetworkFailure);

        List<GenerationUpdate> resumed = await Collect(fixture, Planned("继续"));

        Assert.Equal(3, upstream.Writes.Count);
        Assert.Equal(2, upstream.Writes[^1].Batch);
        Assert.Equal(
            2,
            resumed.OfType<GenerationUpdate.Domain>().Sum(card => card.Entries.Count));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:4/4",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANewPlanWhileOneIsStoppedIsHandedBackInsteadOfStartingOver()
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
            .Calling("call-again", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("要接着做还是换一份？");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        List<GenerationUpdate> asked = await Collect(fixture, Planned("再铺一遍"));

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);
        Assert.Equal("要接着做还是换一份？", Spoken(asked));

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.Equal(RecordingDirectives.PendingPrefix + "1", Composed(history)[^1]);
    }

    [Fact]
    public async Task ReplacingTheStoppedPlanDropsItSoAResumeFindsNothingLater()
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
            .Calling("call-new", ComposeFunction.ToolName, Replace(("Downstream", "换成只铺下游")))
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("新计划做完了")
            .Turn()
            .Calling("call-resume", ComposeFunction.ToolName, Resume())
            .Turn()
            .Says("没有停着的计划了");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        await Collect(fixture, Planned("换成只铺下游"));

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);

        await Collect(fixture, Planned("继续"));

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);

        GenerationHistory history = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.Equal(RecordingDirectives.NothingMark, Composed(history)[^1]);
    }

    [Fact]
    public async Task TheStoppedPlanSurvivesTheSessionBeingReadBackFromDisk()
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
            .Says("接着做完了");

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), stop.Token))
        {
            if (update is GenerationUpdate.Domain { DomainKey: "Upstream" })
            {
                await stop.CancelAsync();
            }
        }

        fixture.Group.Forget();

        await Collect(fixture, new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Resume { Plan = true })
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan
        });

        Assert.Single(upstream.Writes);
        Assert.Single(downstream.Writes);
    }

    [Fact]
    public async Task StoppingWhileABatchIsBeingWrittenCountsThatBatchAndResumeAsksOnlyForTheRest()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        SampleDomain upstream = new()
        {
            Key = "Upstream",
            Asked = 4,
            Paced = 2,
            WritesBatch = true,
            Landed = () =>
            {
                if (!stop.IsCancellationRequested)
                {
                    stop.Cancel();
                }
            },
            Planner = (step, tally) => tally.Done < 4
                ? new AgentPlanUnit(Counted(step.Arguments, 4 - tally.Done)) { Asked = 4 }
                : null
        };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "四条上游")))
            .Turn()
            .Says("{\"generated\":\"甲乙\"}")
            .Turn()
            .Calling("call-resume", ComposeFunction.ToolName, Resume())
            .Turn()
            .Says("{\"generated\":\"丙丁\"}")
            .Turn()
            .Says("补齐了");

        List<GenerationUpdate> first = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("铺四条上游"), stop.Token))
        {
            first.Add(update);
        }

        Assert.Single(upstream.Writes);
        Assert.Equal(2, first.OfType<GenerationUpdate.Domain>().Sum(card => card.Entries.Count));

        GenerationHistory stopped = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        Assert.StartsWith(
            RecordingDirectives.OutcomePrefix + "Upstream:Stopped:2/4",
            Assert.Single(Composed(stopped)),
            StringComparison.Ordinal);

        List<GenerationUpdate> resumed = await Collect(fixture, Planned("继续"));

        Assert.Equal(2, upstream.Writes.Count);
        Assert.Equal(2, upstream.Writes[^1].Batch);
        Assert.Equal(2, resumed.OfType<GenerationUpdate.Domain>().Sum(card => card.Entries.Count));
        Assert.Equal("补齐了", Spoken(resumed));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:4/4",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStepHeldBackByAPreconditionSaysSoOnThePlanCardWithoutCallingTheModel(bool planned)
    {
        SampleDomain upstream = planned
            ? new SampleDomain
            {
                Key = "Upstream",
                Planner = (step, tally) => AgentPlanUnit.Halted("还缺上游")
            }
            : new SampleDomain { Key = "Upstream", Notice = "还缺上游" };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游")))
            .Turn()
            .Says("前面还缺上游");

        List<GenerationUpdate> updates = await Collect(fixture, Planned("铺上游"));

        AgentPlanLine halted = Assert.Single(updates.OfType<GenerationUpdate.Plan>().Last().Lines);

        Assert.Equal(AgentPlanLineState.Stopped, halted.State);
        Assert.Equal(RecordingDirectives.HeldMark, halted.Detail);
        Assert.Empty(upstream.Writes);
        Assert.Equal(2, fixture.Scripted.Calls);
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Stopped:0/" + (planned ? "0" : "1") + ":还缺上游",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStepStoppedForAMissingCountCarriesOnWithTheCountTheAuthorGaveWithoutRedoingEarlierSteps()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new()
        {
            Key = "Downstream",
            Paced = 2,
            WritesBatch = true,
            Planner = (step, tally) => Whole(step.Arguments, "count") is { } wanted
                ? tally.Done < wanted
                    ? new AgentPlanUnit(step.Arguments) { Asked = wanted }
                    : null
                : tally.Rounds == 0 ? AgentPlanUnit.Halted("缺数量") : null
        };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("下游要几条？")
            .Turn()
            .Calling("call-resume", ComposeFunction.ToolName, ResumeWith("Downstream", "{\"count\":2}"))
            .Turn()
            .Says("{\"generated\":\"乙丙\"}")
            .Turn()
            .Says("补齐了");

        await Collect(fixture, Planned("先铺上游再铺下游"));

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);

        List<GenerationUpdate> resumed = await Collect(fixture, Planned("下游要两条"));

        Assert.Single(upstream.Writes);
        Assert.Equal(2, Assert.Single(downstream.Writes).Batch);
        Assert.Equal("补齐了", Spoken(resumed));
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Done:1/1；Downstream:Done:2/2",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task APlannedStepWhoseScopeIsAlreadyFullMovesOnInsteadOfHaltingThePlan()
    {
        SampleDomain upstream = new() { Key = "Upstream", Batch = 0, Notice = "排满了" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("上游已经排满，下游做完了");

        await Collect(fixture, Planned("先铺上游再铺下游"));

        Assert.Empty(upstream.Writes);
        Assert.Single(downstream.Writes);
        Assert.Contains(
            RecordingDirectives.OutcomePrefix + "Upstream:Partial:0/1；Downstream:Done:1/1",
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);
    }

    private static int? Whole(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : null;
    }

    private static Dictionary<string, object?> ResumeWith(string domain, string arguments)
    {
        using JsonDocument document = JsonDocument.Parse(
            "[{\"domain\":" + JsonSerializer.Serialize(domain) + ",\"arguments\":" + arguments + "}]");

        return new Dictionary<string, object?>
        {
            [ComposeFunction.ResumeArgument] = true,
            ["steps"] = document.RootElement.Clone()
        };
    }

    private static Dictionary<string, object?> Steps(params (string Domain, string Query)[] steps)
    {
        using JsonDocument document = JsonDocument.Parse(Rows(steps));

        return new Dictionary<string, object?> { ["steps"] = document.RootElement.Clone() };
    }

    private static Dictionary<string, object?> Replace(params (string Domain, string Query)[] steps)
    {
        Dictionary<string, object?> arguments = Steps(steps);

        arguments[ComposeFunction.ReplaceArgument] = true;

        return arguments;
    }

    private static Dictionary<string, object?> Resume()
    {
        return new Dictionary<string, object?> { [ComposeFunction.ResumeArgument] = true };
    }

    private static JsonElement Counted(JsonElement arguments, int count)
    {
        Dictionary<string, JsonElement> merged = new(StringComparer.Ordinal);

        foreach (JsonProperty property in arguments.EnumerateObject())
        {
            merged[property.Name] = property.Value.Clone();
        }

        using JsonDocument number = JsonDocument.Parse(count.ToString(System.Globalization.CultureInfo.InvariantCulture));

        merged["count"] = number.RootElement.Clone();

        return JsonSerializer.SerializeToElement(merged);
    }

    private static string Rows((string Domain, string Query)[] steps)
    {
        return "["
            + string.Join(
                ",",
                steps.Select(step => "{\"domain\":" + JsonSerializer.Serialize(step.Domain)
                    + ",\"arguments\":{\"query\":" + JsonSerializer.Serialize(step.Query) + "}}"))
            + "]";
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
