using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentOrchestratorTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task ASingleStepTurnStreamsTextThenUsageThenTheClosing()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Thinks("先想一下").Says("好的").Reports(120, 30);

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写一个反派法师"));

        Assert.Contains(updates.OfType<GenerationUpdate.Reasoning>(), update => update.Delta == "先想一下");
        Assert.Contains(updates.OfType<GenerationUpdate.Text>(), update => update.Delta == "好的");

        GenerationUpdate.Usage usage = updates.OfType<GenerationUpdate.Usage>().Last();

        Assert.True(usage.InputBudget > 0);

        GenerationUpdate.Completion closing = Assert.IsType<GenerationUpdate.Completion>(updates[^1]);

        Assert.False(closing.Cancelled);
    }

    [Fact]
    public async Task TheConversationSessionLandsOnDiskAfterEveryTurn()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(fixture, Ask("第一问"));
        await Collect(fixture, Ask("第二问"));

        Assert.Equal(2, fixture.Sessions.Writes.Count);
        Assert.Equal([1, 3], fixture.Scripted.Sizes);
        Assert.All(
            fixture.Sessions.Writes,
            key => Assert.Equal(RecordingSessionStore.Key(WorkId, SessionKey, null), key));
    }

    [Fact]
    public async Task ADomainAgentKeepsItsOwnSessionAcrossTwoCalls()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"第一章\"}")
            .Turn()
            .Says("{\"generated\":\"第二章\"}");

        AgentDomainCall first = new(WorkId, domain.Key) { Arguments = Query("第一章") };
        AgentDomainCall second = new(WorkId, domain.Key) { Arguments = Query("第二章") };

        await fixture.Group.RunDomainAsync(domain, first, AgentInjection.None, TestContext.Current.CancellationToken);
        await fixture.Group.RunDomainAsync(domain, second, AgentInjection.None, TestContext.Current.CancellationToken);

        Assert.Equal([1, 3], fixture.Scripted.Sizes);

        Assert.Equal(2, fixture.Sessions.Writes.Count);
        Assert.All(
            fixture.Sessions.Writes,
            key => Assert.Equal(RecordingSessionStore.Key(WorkId, domain.Key, null), key));
    }

    [Fact]
    public async Task TheInjectionReachesTheModelOnceAndNeverLandsInTheHistory()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"第一章\"}")
            .Turn()
            .Says("{\"generated\":\"第二章\"}");

        AgentInjection injection = new("底座这一段", "前情这一段", "设定这一段", "任务这一段");

        AgentDomainCall first = new(WorkId, domain.Key) { Arguments = Query("第一章") };
        AgentDomainCall second = new(WorkId, domain.Key) { Arguments = Query("第二章") };

        await fixture.Group.RunDomainAsync(
            domain,
            first,
            injection,
            TestContext.Current.CancellationToken);

        await fixture.Group.RunDomainAsync(
            domain,
            second,
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.Contains("底座这一段", fixture.Scripted.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("前情这一段", fixture.Scripted.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("设定这一段", fixture.Scripted.Prompts[0], StringComparison.Ordinal);
        Assert.Contains("任务这一段", fixture.Scripted.Prompts[0], StringComparison.Ordinal);

        Assert.DoesNotContain("底座这一段", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("前情这一段", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("设定这一段", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
        Assert.DoesNotContain("任务这一段", fixture.Scripted.Prompts[1], StringComparison.Ordinal);

        Assert.Contains("第一章", fixture.Scripted.Prompts[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ATruncatedBatchStillHandsBackTheEntriesThatMadeIt()
    {
        SampleDomain domain = new() { Batch = 3 };

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says(
            "{\"entries\":[{\"generated\":\"第一条\"},{\"generated\":\"第二条\"},{\"generated\":\"第三");

        AgentDomainRun? run = await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("铺一批"), Batch = 3 },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.NotNull(run);

        JsonElement entries = run.Generated.GetProperty("entries");

        Assert.Equal(JsonValueKind.Array, entries.ValueKind);
        Assert.Equal(2, entries.GetArrayLength());
        Assert.Equal("第一条", entries[0].GetProperty("generated").GetString());
        Assert.Equal("第二条", entries[1].GetProperty("generated").GetString());
    }

    [Fact]
    public async Task AReplyThatIsNotJsonAtAllStillComesBackAsPlainText()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("这一章就写到这里");

        AgentDomainRun? run = await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("写正文") },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.NotNull(run);
        Assert.Equal(JsonValueKind.String, run.Generated.ValueKind);
        Assert.Equal("这一章就写到这里", run.Generated.GetString());
    }

    [Fact]
    public async Task ADomainAgentIsToldToAnswerInTheOutputSchema()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"第一章\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key),
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.Contains(
            fixture.Scripted.Options,
            options => options?.ResponseFormat is not null);
    }

    [Fact]
    public async Task AVolumeScopedDomainSplitsItsSessionByVolume()
    {
        SampleDomain domain = new() { Key = "Chapter", Scope = AgentScope.Volume };

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}").Turn().Says("{\"generated\":\"乙\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { ScopeId = "Volume-0001" },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { ScopeId = "Volume-0002" },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                RecordingSessionStore.Key(WorkId, "Chapter", "Volume-0001"),
                RecordingSessionStore.Key(WorkId, "Chapter", "Volume-0002")
            ],
            fixture.Sessions.Writes);
    }

    [Fact]
    public async Task ThePlanModeWalksEveryEntryAndClearsTheCheckpointsWhenItFinishes()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}").Turn().Says("{\"generated\":\"乙\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        int[] steps = [.. updates.OfType<GenerationUpdate.Progress>().Select(update => update.Completed)];

        Assert.Equal([1, 2], steps);
        Assert.Equal(2, updates.OfType<GenerationUpdate.Domain>().Count());
        Assert.Contains(WorkId, fixture.Checkpoints.Cleared);
        Assert.False(fixture.Checkpoints.Exists(WorkId));
    }

    [Fact]
    public async Task APreCheckThatStopsAChapterSkipsItInsteadOfRunningItWithoutAnInjection()
    {
        SampleDomain domain = new() { Notice = "这一章之前还有章没有入账" };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        Assert.Equal([1, 2], updates.OfType<GenerationUpdate.Progress>().Select(update => update.Completed));
        Assert.Equal(2, updates.OfType<GenerationUpdate.Text>().Count(update => update.Delta == domain.Notice));

        Assert.Empty(domain.Writes);
        Assert.Empty(domain.Reviewed);
        Assert.Empty(updates.OfType<GenerationUpdate.Domain>());
    }

    [Fact]
    public async Task ThePlanModeRunsOnlyTheAskedEntryWhenTheRequestNamesOne()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"乙\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0002"]
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        Assert.Equal([1], updates.OfType<GenerationUpdate.Progress>().Select(update => update.Completed));
        Assert.Single(updates.OfType<GenerationUpdate.Domain>());
        Assert.Equal("Sample-0002", Assert.Single(domain.Prepared).ScopeId);
    }

    [Fact]
    public async Task ABatchOfEntriesWalksThemInTheAskedOrderAndTicksOffOneChecklistRowEach()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0003", "第三章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"丙\"}")
            .Turn()
            .Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0003", "Sample-0001"]
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        Assert.Equal(
            ["Sample-0003", "Sample-0001"],
            domain.Prepared.Select(call => call.ScopeId));

        List<GenerationUpdate.Plan> plans = [.. updates.OfType<GenerationUpdate.Plan>()];

        Assert.Equal(["第三章", "第一章"], plans[0].Lines.Select(line => line.Label));
        Assert.All(plans, plan => Assert.Equal(2, plan.Lines.Count));
        Assert.All(plans, plan => Assert.All(plan.Lines, line => Assert.Equal(domain.Key, line.DomainKey)));

        Assert.Equal(
            [AgentPlanLineState.Pending, AgentPlanLineState.Pending],
            plans[0].Lines.Select(line => line.State));

        Assert.Equal(
            [AgentPlanLineState.Done, AgentPlanLineState.Done],
            plans[^1].Lines.Select(line => line.State));

        Assert.Contains(
            plans,
            plan => plan.Lines[0].State == AgentPlanLineState.Running
                && plan.Lines[1].State == AgentPlanLineState.Pending);

        Assert.Contains(
            plans,
            plan => plan.Lines[0].State == AgentPlanLineState.Done
                && plan.Lines[1].State == AgentPlanLineState.Running);
    }

    [Fact]
    public async Task ABatchLeavesOutTheEntriesThatAreNoLongerThereAndRunsTheRest()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0404", "Sample-0001"]
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        Assert.Equal("Sample-0001", Assert.Single(domain.Prepared).ScopeId);
        Assert.Equal("第一章", Assert.Single(updates.OfType<GenerationUpdate.Plan>().First().Lines).Label);
    }

    [Fact]
    public async Task ABatchRunDoesNotWriteTheEmptyNudgeIntoTheMainConversation()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001"]
        };

        await Collect(fixture, request);

        Assert.DoesNotContain(RecordingSessionStore.Key(WorkId, SessionKey, null), fixture.Sessions.Writes);
    }

    [Fact]
    public async Task AChapterStoppedByItsPreCheckIsStruckOffTheChecklistInsteadOfTicked()
    {
        SampleDomain domain = new() { Notice = "这一章之前还有章没有入账" };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        GenerationUpdate.Plan last = updates.OfType<GenerationUpdate.Plan>().Last();

        Assert.Equal(
            [AgentPlanLineState.Skipped, AgentPlanLineState.Skipped],
            last.Lines.Select(line => line.State));
    }

    [Fact]
    public async Task AStoppedBatchKeepsItsCheckpointSoCarryingOnPicksUpWhereItLeftOff()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        };

        using CancellationTokenSource source = new();

        await using IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(request, source.Token)
            .GetAsyncEnumerator(source.Token);

        await source.CancelAsync();

        while (await stream.MoveNextAsync())
        {
        }

        Assert.DoesNotContain(WorkId, fixture.Checkpoints.Cleared);
    }

    [Fact]
    public async Task CarryingOnABatchSendsOnlyTheRowsFromWhereItStopped()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0003", "第三章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("{\"generated\":\"丙\"}")
            .Turn()
            .Says("{\"generated\":\"丁\"}")
            .Turn()
            .Says("{\"generated\":\"戊\"}")
            .Turn()
            .Says("{\"generated\":\"己\"}");

        GenerationRequest batch = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002", "Sample-0003"]
        };

        fixture.Scripted.HoldCall = 2;
        fixture.Scripted.HoldBeforeOutput = true;

        using CancellationTokenSource source = new();

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(batch, source.Token))
        {
            if (update is GenerationUpdate.Progress { Completed: >= 2 })
            {
                await source.CancelAsync();
            }
        }

        fixture.Scripted.HoldCall = 0;

        List<GenerationUpdate> resumed = await Collect(
            fixture,
            batch with { Turn = new GenerationTurn.Resume() });

        GenerationUpdate.Progress first = resumed.OfType<GenerationUpdate.Progress>().First();
        int from = first.Completed - 1;

        Assert.True(from > 0, "续跑又从第一章开始了，检查点没接上");
        Assert.IsType<GenerationUpdate.Progress>(resumed.First(update => update is GenerationUpdate.Progress or GenerationUpdate.Plan));

        List<GenerationUpdate.Plan> plans = [.. resumed.OfType<GenerationUpdate.Plan>()];

        Assert.All(plans, plan => Assert.Equal(3 - from, plan.Lines.Count));
        Assert.Equal(domain.Entries[from].Title, plans[0].Lines[0].Label);
        Assert.Equal(AgentPlanLineState.Running, plans[0].Lines[0].State);
        Assert.All(plans[^1].Lines, line => Assert.Equal(AgentPlanLineState.Done, line.State));
        Assert.Equal(batch.EntryIds, domain.Writes.Select(call => call.ScopeId));
    }

    [Fact]
    public async Task ThePlanModeStopsShortWhenTheAskedEntryIsNotThere()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0404"]
        };

        GenerationUpdate single = Assert.Single(await Collect(fixture, request));

        Assert.IsType<GenerationUpdate.Completion>(single);
        Assert.Empty(domain.Prepared);
    }

    [Fact]
    public async Task ThePlanModeStopsShortWhenTheTargetDomainIsNotRegistered()
    {
        using AgentsFixture fixture = new();

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = "缺席的域"
        };

        GenerationUpdate single = Assert.Single(await Collect(fixture, request));

        Assert.IsType<GenerationUpdate.Completion>(single);
    }

    [Fact]
    public async Task AnInternalOnlyDomainCannotBeTargetedByThePlanModeEither()
    {
        SampleDomain domain = new() { Callable = false };

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        GenerationUpdate single = Assert.Single(await Collect(fixture, request));

        Assert.IsType<GenerationUpdate.Completion>(single);
        Assert.Empty(domain.Prepared);
    }

    [Fact]
    public async Task AMissingChatModelEndsTheTurnInsteadOfThrowing()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Clients.Available = false;

        GenerationUpdate single = Assert.Single(await Collect(fixture, Ask("写一个反派法师")));

        Assert.IsType<GenerationUpdate.Completion>(single);
    }

    [Fact]
    public async Task StoppingTheTurnReportsItAsCancelledInsteadOfThrowing()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        using CancellationTokenSource source = new();

        List<GenerationUpdate> updates = [];

        await using IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("写一个反派法师"), source.Token)
            .GetAsyncEnumerator(source.Token);

        await source.CancelAsync();

        while (await stream.MoveNextAsync())
        {
            updates.Add(stream.Current);
        }

        GenerationUpdate.Completion closing = Assert.IsType<GenerationUpdate.Completion>(updates[^1]);

        Assert.True(closing.Cancelled);
    }

    [Fact]
    public async Task AnEmptyHistoryComesBackEmptyRatherThanNull()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(history.Ready);
        Assert.Empty(history.Messages);
    }

    [Fact]
    public async Task TheHistoryComesBackAsNeutralMessagesAfterATurn()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("写一个反派法师"));

        IReadOnlyList<GenerationMessage> history = (await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken)).Messages;

        Assert.Contains(history, message => message.Role == GenerationRoles.User);
        Assert.Contains(history, message => message.Role == GenerationRoles.Assistant);
    }

    [Fact]
    public async Task AMessageKeepsTheSameIdentityAfterTheConversationIsReopened()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("写一个反派法师"));

        GenerationMessage assistant = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, TestContext.Current.CancellationToken))
                .Messages,
            message => message.Role == GenerationRoles.Assistant);

        Assert.NotEmpty(assistant.Id);

        fixture.Group.Forget();

        GenerationMessage reopened = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, TestContext.Current.CancellationToken))
                .Messages,
            message => message.Role == GenerationRoles.Assistant);

        Assert.Equal(assistant.Id, reopened.Id);
    }

    [Fact]
    public async Task OneSerializationCarriesTheModeAndTheCompactionProgress()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        GenerationRequest request = Ask("写一个反派法师") with { ModeKey = GenerationModes.Plan };

        await Collect(fixture, request with { ModeKey = GenerationModes.Step });

        string? stored = fixture.Sessions.Raw(WorkId, SessionKey, null);

        Assert.NotNull(stored);
        Assert.Contains(AgentContext.CompactionStateKey, stored, StringComparison.Ordinal);
        Assert.Contains(GenerationModes.Step, stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AWebSearchComesOutWithItsKeywordsAndThenItsResults()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Searching("call-search", "宋代官制")
            .Found("call-search", "三省六部", "https://example.com/song")
            .Says("宋代设三省六部");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("查一下宋代官制"));

        GenerationUpdate.Search[] searches = [.. updates.OfType<GenerationUpdate.Search>()];

        Assert.Equal(2, searches.Length);
        Assert.Equal(["宋代官制"], searches[0].Keywords);
        Assert.Empty(searches[0].Results);
        Assert.Equal(["宋代官制"], searches[1].Keywords);

        string found = Assert.Single(searches[1].Results);

        Assert.Contains("三省六部", found, StringComparison.Ordinal);
        Assert.Contains("https://example.com/song", found, StringComparison.Ordinal);
        Assert.DoesNotContain(updates, update => update is GenerationUpdate.Tool);
    }

    [Fact]
    public async Task AClientSideWebSearchFoldsIntoTheSearchBubbleNotAToolBubble()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-web", WebTools.Search, new Dictionary<string, object?> { [WebTools.Query] = "唐代兵制" })
            .Returned("call-web", "府兵制  https://example.com/tang")
            .Says("唐初行府兵制");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("查一下唐代兵制"));

        GenerationUpdate.Search[] searches = [.. updates.OfType<GenerationUpdate.Search>()];

        Assert.Equal(2, searches.Length);
        Assert.Equal(["唐代兵制"], searches[0].Keywords);
        Assert.Empty(searches[0].Results);
        Assert.Equal(["唐代兵制"], searches[1].Keywords);
        Assert.Contains("府兵制", Assert.Single(searches[1].Results), StringComparison.Ordinal);
        Assert.DoesNotContain(updates, update => update is GenerationUpdate.Tool);
    }

    [Fact]
    public async Task AToolCallAndItsResultCarryTheSameCallIdSoTheyCanBeFoldedTogether()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "已有条目"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-read", GenerationTools.List, new Dictionary<string, object?>
            {
                [AgentTools.DomainArgument] = domain.Key
            })
            .Turn()
            .Says("这个域下已经有一条");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("列一下这个域"));

        GenerationUpdate.Tool[] tools = [.. updates.OfType<GenerationUpdate.Tool>()];

        Assert.Equal(2, tools.Length);
        Assert.All(tools, tool => Assert.Equal("call-read", tool.CallId));

        Assert.Equal(GenerationTools.List, tools[0].Name);
        Assert.Equal(string.Empty, tools[1].Name);
        Assert.NotEmpty(tools[1].Summary);
        Assert.Contains("Sample-0001", tools[1].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RepeatingTheSameToolCallTripsTheLoopBreakerInsteadOfRunningForever()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "已有条目"));

        using AgentsFixture fixture = new(domain);

        Dictionary<string, object?> args = new() { [AgentTools.DomainArgument] = domain.Key };

        fixture.Scripted
            .Calling("call-1", GenerationTools.List, args)
            .Turn()
            .Calling("call-2", GenerationTools.List, args)
            .Turn()
            .Calling("call-3", GenerationTools.List, args)
            .Turn()
            .Calling("call-4", GenerationTools.List, args)
            .Turn()
            .Says("本不该跑到这一步");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("反复列这个域"));

        Assert.DoesNotContain(
            updates,
            update => update is GenerationUpdate.Text text
                && text.Delta.Contains("本不该跑到这一步", StringComparison.Ordinal));

        GenerationUpdate.Completion closing =
            Assert.IsType<GenerationUpdate.Completion>(updates[^1]);

        Assert.True(closing.Exhausted);
    }

    [Fact]
    public async Task ANormalTurnClosesWithoutTheExhaustedMark()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("答完了").Reports(100, 20);

        List<GenerationUpdate> updates = await Collect(fixture, Ask("随便问一句"));

        GenerationUpdate.Completion closing =
            Assert.IsType<GenerationUpdate.Completion>(updates[^1]);

        Assert.False(closing.Exhausted);
    }

    [Fact]
    public void ReadingTheSessionFileHappensBeforeTheLockSoTwoConversationsOpenAtOnce()
    {
        using ManualResetEventSlim entered = new(false);
        using ManualResetEventSlim release = new(false);

        SampleDomain first = new() { Key = "Alpha" };
        SampleDomain second = new() { Key = "Beta" };

        using AgentsFixture fixture = new(entered, release, first, second);

        Task<AgentHandle?> alpha = fixture.Group
            .DomainAsync(first, WorkId, null, TestContext.Current.CancellationToken)
            .AsTask();

        Assert.True(
            entered.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken),
            "第一次读盘没有开始");

        Task<AgentHandle?> beta = fixture.Group
            .DomainAsync(second, WorkId, null, TestContext.Current.CancellationToken)
            .AsTask();

        Assert.True(
            SpinWait.SpinUntil(() => fixture.Sessions.ReadThreads.Count >= 2, TimeSpan.FromSeconds(5)),
            "第二次读盘被第一次的锁挡住了");

        release.Set();

        Blocking.Wait(Task.WhenAll(alpha, beta));

        Assert.NotNull(Blocking.Result(alpha));
        Assert.NotNull(Blocking.Result(beta));
    }

    [Fact]
    public void BuildingTheAgentAndSavingItsSessionStayOffTheCallingThread()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        int caller = Environment.CurrentManagedThreadId;

        AgentHandle handle = Blocking.Result(
            fixture.Group.MainAsync(Ask("第一问"), TestContext.Current.CancellationToken).AsTask())!;

        Blocking.Wait(fixture.Group.SaveAsync(handle, TestContext.Current.CancellationToken).AsTask());

        Assert.NotEmpty(fixture.Sessions.ReadThreads);
        Assert.All(fixture.Sessions.ReadThreads, thread => Assert.NotEqual(caller, thread));
        Assert.NotEmpty(fixture.Sessions.WriteThreads);
        Assert.All(fixture.Sessions.WriteThreads, thread => Assert.NotEqual(caller, thread));
    }

    [Fact]
    public void OpeningADomainConversationBuildsItsSchemaOffTheCallingThread()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        int caller = Environment.CurrentManagedThreadId;

        AgentHandle handle = Blocking.Result(fixture.Group.DomainAsync(
            domain,
            WorkId,
            null,
            TestContext.Current.CancellationToken).AsTask())!;

        Assert.Equal(domain.Key, handle.SessionKey);
        Assert.NotEmpty(fixture.Sessions.ReadThreads);
        Assert.All(fixture.Sessions.ReadThreads, thread => Assert.NotEqual(caller, thread));
    }

    [Fact]
    public async Task ReopeningAConversationReportsTheModeItWasLeftIn()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"甲\"}");

        await Collect(fixture, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        });

        fixture.Group.Forget();

        GenerationHistory reopened = await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(GenerationModes.Plan, reopened.ModeKey);

        fixture.Group.Forget();

        GenerationHistory again = await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(GenerationModes.Plan, again.ModeKey);
    }

    [Fact]
    public async Task ASavedSessionIsRestoredInsteadOfStartingOver()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(fixture, Ask("第一问"));

        fixture.Group.Forget();

        await Collect(fixture, Ask("第二问"));

        Assert.Equal([1, 3], fixture.Scripted.Sizes);
    }

    [Fact]
    public async Task OneTurnWithBothKindsOfToolRaisesExactlyOneConfirmation()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "已有条目"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Calling("call-read", GenerationTools.List, new Dictionary<string, object?>
            {
                [AgentTools.DomainArgument] = domain.Key
            })
            .Turn()
            .Says("已经交给角色域了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(updates.OfType<GenerationUpdate.Approval>());

        Assert.Equal("call-write", waiting.CallId);
        Assert.Equal(domain.Key, waiting.Name);
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task TheConfirmationCarriesThePreviewTheDomainBuiltFromTheFlattenedArguments()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("已经交给角色域了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(updates.OfType<GenerationUpdate.Approval>());

        Assert.Equal("预览:写一个反派法师", waiting.Arguments);
    }

    [Fact]
    public async Task AnsweringTheConfirmationLetsTheDomainToolRun()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"一个反派法师\"}")
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        GenerationRequest answer = new(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty)) { OperationId = GenerationOperation.Create() };

        List<GenerationUpdate> second = await Collect(fixture, answer);

        Assert.Single(domain.Writes);
        Assert.NotEmpty(second.OfType<GenerationUpdate.Domain>());
    }

    [Fact]
    public async Task DeletingTheUserMessageTakesTheWholeApprovedTurnWithItLeavingNoResidue()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"一个反派法师\"}")
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        await Collect(fixture, new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty)) { OperationId = GenerationOperation.Create() });

        GenerationHistory before = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, token);

        GenerationMessage spoken = Assert.Single(
            before.Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("生成一个反派法师", spoken.Body);
        Assert.Contains(before.Messages, message => message.Body == "写好了");

        Assert.True(await fixture.Runner.RemoveAsync(WorkId, SessionKey, null, spoken.Id, true, token));

        GenerationHistory after = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, token);

        Assert.Empty(after.Messages);
    }

    [Fact]
    public async Task TheResumeNudgeNeverSurfacesInHistoryAndDeletingTheMessageSweepsItsRun()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("先抓到了原文").Turn().Says("接着拆完了");

        await Collect(fixture, Ask("拆这本书"));

        await Collect(fixture, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Resume()) { OperationId = GenerationOperation.Create() });

        GenerationHistory before = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, token);

        Assert.DoesNotContain(
            before.Messages,
            message => message.Body.Contains(RecordingDirectives.ResumeNudge, StringComparison.Ordinal));

        GenerationMessage spoken = Assert.Single(
            before.Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("拆这本书", spoken.Body);

        Assert.True(await fixture.Runner.RemoveAsync(WorkId, SessionKey, null, spoken.Id, true, token));

        GenerationHistory after = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, token);

        Assert.Empty(after.Messages);
    }

    [Fact]
    public async Task RefusingTheConfirmationWritesNothingAndTheTurnStillCloses()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("那就先不写");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        GenerationRequest answer = new(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, false, "先不写")) { OperationId = GenerationOperation.Create() };

        List<GenerationUpdate> second = await Collect(fixture, answer);

        Assert.Empty(domain.Writes);
        Assert.IsType<GenerationUpdate.Completion>(second[^1]);
    }

    [Fact]
    public async Task SendingANewMessageWhileAConfirmationIsPendingDoesNotPoisonTheSession()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("好，那聊点别的");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(fixture, Ask("先不弄了，换个话题"));

        GenerationUpdate.Completion closing = Assert.IsType<GenerationUpdate.Completion>(second[^1]);

        Assert.False(closing.Cancelled);
        Assert.Empty(domain.Writes);
        Assert.Contains(second.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("聊点别的"));
    }

    [Fact]
    public async Task ExpiringStalePendingCallsOnTheNextTurnIsNotMistakenForALoop()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("开场").Turn().Says("好，那先不抓了");

        await Collect(fixture, Ask("开场"));

        AgentHandle handle = (await fixture.Group.MainAsync(Ask("开场"), token))!;

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        Dictionary<string, object?> args = new() { [SampleDomain.QueryField] = "抓取同一个链接" };

        foreach (string id in new[] { "call-1", "call-2", "call-3" })
        {
            FunctionCallContent call = new(id, domain.Key, args);

            history!.Add(new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_" + id, call)]));
        }

        handle.Session.SetInMemoryChatHistory(history);

        await fixture.Group.SaveAsync(handle, token);

        List<GenerationUpdate> second = await Collect(fixture, Ask("算了，换个话题"));

        GenerationUpdate.Completion closing = Assert.IsType<GenerationUpdate.Completion>(second[^1]);

        Assert.False(closing.Exhausted);
        Assert.Contains(second.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("先不抓了"));
    }

    [Fact]
    public async Task AMessageSentWhileAConfirmationExpiresKeepsItsIdSoItStaysDeletable()
    {
        CancellationToken token = TestContext.Current.CancellationToken;

        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("开场");

        await Collect(fixture, Ask("开场"));

        AgentHandle handle = (await fixture.Group.MainAsync(Ask("开场"), token))!;

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        FunctionCallContent call = new("call-x", SampleDomain.DomainKey, new Dictionary<string, object?>
        {
            [SampleDomain.QueryField] = "抓取链接"
        });

        history!.Add(new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_call-x", call)]));
        history.Add(new ChatMessage(
            ChatRole.User,
            [new ToolApprovalResponseContent("ficc_call-x", false, call), new TextContent("重新抓取")])
        {
            MessageId = "umsg-redo"
        });

        handle.Session.SetInMemoryChatHistory(history);

        GenerationHistory result = await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, token);

        Assert.Contains(
            result.Messages,
            message => message.Role == GenerationRoles.User
                && message.Body == "重新抓取"
                && message.Id == "umsg-redo");
    }

    [Fact]
    public async Task ExpiredDomainCallsDoNotShowAsToolStepsOnTheNextTurn()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("好，那聊点别的");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(fixture, Ask("先不弄了，换个话题"));

        Assert.DoesNotContain(second.OfType<GenerationUpdate.Tool>(), tool => tool.CallId == "call-write");
        Assert.Contains(second.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("聊点别的"));
    }

    [Fact]
    public async Task GlobalApprovalRunsTheNextToolInTheSamePassAsTheApprovalClick()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "抓原文"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "拆书"
            })
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("都做完了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("拆这本书"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Global)) { OperationId = GenerationOperation.Create() });

        Assert.Equal(2, domain.Writes.Count);
        Assert.Contains(second.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("都做完了"));
    }

    [Fact]
    public async Task GlobalApprovalLetsEveryLaterToolRunWithoutAskingAgain()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一个写好了")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            })
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("第二个写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        GenerationRequest answer = new(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Global)) { OperationId = GenerationOperation.Create() };

        List<GenerationUpdate> second = await Collect(fixture, answer);

        Assert.NotEmpty(second.OfType<GenerationUpdate.Domain>());

        List<GenerationUpdate> third = await Collect(fixture, Ask("再生成一个反派"));

        Assert.Empty(third.OfType<GenerationUpdate.Approval>());
        Assert.Equal(2, domain.Writes.Count);
        Assert.Contains(third.OfType<GenerationUpdate.Domain>(), card => card.DomainKey == domain.Key);
    }

    [Fact]
    public async Task GlobalApprovalSurvivesSwitchingTheModelBecauseItBelongsToTheConversation()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一个写好了")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            })
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("第二个写好了");

        List<GenerationUpdate> first = await Collect(fixture, Asked("生成一个反派", "alpha"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Global))
            {
                OperationId = GenerationOperation.Create(),
                ProviderKey = "alpha",
                ModelId = "sample-model"
            });

        List<GenerationUpdate> switched = await Collect(fixture, Asked("再生成一个反派", "beta"));

        Assert.Empty(switched.OfType<GenerationUpdate.Approval>());
        Assert.Equal(2, domain.Writes.Count);
    }

    [Fact]
    public async Task GlobalApprovalIsGoneAfterTheConversationIsReopened()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一个写好了")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            })
            .Turn()
            .Says("等你答复");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Global)) { OperationId = GenerationOperation.Create() });

        fixture.Group.Forget();

        List<GenerationUpdate> reopened = await Collect(fixture, Ask("再生成一个反派"));

        Assert.NotEmpty(reopened.OfType<GenerationUpdate.Approval>());
    }

    private static GenerationRequest Asked(string body, string providerKey)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body))
        {
            OperationId = GenerationOperation.Create(),
            ProviderKey = providerKey,
            ModelId = "sample-model"
        };
    }

    [Fact]
    public async Task CurrentApprovalStillAsksBeforeADomainCallBecauseItDoesNotCoverDomains()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            })
            .Turn();

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        GenerationRequest answer = new(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Current)) { OperationId = GenerationOperation.Create() };

        List<GenerationUpdate> second = await Collect(fixture, answer);

        Assert.NotEmpty(second.OfType<GenerationUpdate.Approval>());
        Assert.Single(domain.Writes);
    }

    [Fact]
    public async Task PermanentApprovalIsRememberedSoLaterToolsRunWithoutAskingAcrossTheApp()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一个写好了")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            })
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("第二个写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        GenerationRequest answer = new(
            WorkId,
            SessionKey,
            new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Permanent)) { OperationId = GenerationOperation.Create() };

        List<GenerationUpdate> second = await Collect(fixture, answer);

        Assert.NotEmpty(second.OfType<GenerationUpdate.Domain>());
        Assert.True(fixture.Approvals.Permanent);
        Assert.Equal(1, fixture.Approvals.Remembered);

        List<GenerationUpdate> third = await Collect(fixture, Ask("再生成一个反派"));

        Assert.Empty(third.OfType<GenerationUpdate.Approval>());
        Assert.Equal(2, domain.Writes.Count);
    }

    [Fact]
    public async Task ClearingThePermanentApprovalMakesTheSameConversationAskAgain()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第一个反派"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一个写好了")
            .Turn()
            .Calling("call-2", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写第二个反派"
            });

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Permanent)) { OperationId = GenerationOperation.Create() });

        Assert.True(fixture.Approvals.Permanent);
        Assert.Single(domain.Writes);

        fixture.Approvals.Forget();

        List<GenerationUpdate> third = await Collect(fixture, Ask("再生成一个反派"));

        Assert.Single(third.OfType<GenerationUpdate.Approval>());
        Assert.Single(domain.Writes);
    }

    [Fact]
    public async Task ThePlanModeResumesFromTheCheckpointInsteadOfStartingOver()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0003", "第三章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("{\"generated\":\"丙\"}")
            .Turn()
            .Says("{\"generated\":\"丁\"}");

        GenerationRequest plan = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        fixture.Scripted.HoldCall = 2;
        fixture.Scripted.HoldBeforeOutput = true;

        using CancellationTokenSource source = new();

        List<int> stopped = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(plan, source.Token))
        {
            if (update is GenerationUpdate.Progress progress)
            {
                stopped.Add(progress.Completed);

                if (progress.Completed >= 2)
                {
                    await source.CancelAsync();
                }
            }
        }

        Assert.Equal([1, 2], stopped);
        Assert.DoesNotContain(WorkId, fixture.Checkpoints.Cleared);

        fixture.Scripted.HoldCall = 0;

        List<GenerationUpdate> resumed = await Collect(fixture, plan);

        int[] steps = [.. resumed.OfType<GenerationUpdate.Progress>().Select(update => update.Completed)];

        Assert.NotEmpty(steps);
        Assert.DoesNotContain(1, steps);
        Assert.Equal([2, 3], steps);
        Assert.Equal(3, domain.Writes.Count);
        Assert.Contains(WorkId, fixture.Checkpoints.Cleared);
    }

    [Fact]
    public async Task AResumeTurnCarriesTheResumeDirectiveSoTheModelHasSomethingToAnswer()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("先抓到了原文").Turn().Says("拆完了");

        await Collect(fixture, Ask("拆这本书"));

        int before = fixture.Scripted.Prompts.Count;

        List<GenerationUpdate> resumed = await Collect(
            fixture,
            new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Resume()) { OperationId = GenerationOperation.Create() });

        Assert.True(fixture.Scripted.Prompts.Count > before, "续跑那一轮根本没有发给模型");

        Assert.Contains(
            RecordingDirectives.ResumeNudge,
            fixture.Scripted.Prompts[^1],
            StringComparison.Ordinal);

        Assert.Contains(resumed.OfType<GenerationUpdate.Text>(), text => text.Delta == "拆完了");
    }

    [Fact]
    public async Task ADomainConversationsHistoryComesOutOfThatDomainsOwnAgent()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"第一章\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("第一章") },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            domain.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(history.Ready);
        Assert.Contains(history.Messages, message => message.Role == GenerationRoles.User);
        Assert.Contains(history.Messages, message => message.Role == GenerationRoles.Assistant);
    }

    [Fact]
    public async Task WithoutAStructuredModelTheDomainHistoryComesBackUnavailableNotThrowing()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Clients.Structured = false;

        GenerationHistory domainHistory = await fixture.Runner.HistoryAsync(
            WorkId,
            domain.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(domainHistory.Ready);
        Assert.Empty(domainHistory.Messages);

        GenerationHistory mainHistory = await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(mainHistory.Ready);
    }

    [Fact]
    public async Task ThePolishLaneRunsOnItsOwnAssignmentAndLeavesTheOtherDomainsAlone()
    {
        SampleDomain polishing = new() { Key = "Polishing", Lane = AgentLane.Polish };
        SampleDomain other = new();

        using AgentsFixture fixture = new(polishing, other);

        fixture.Clients.Structured = false;
        fixture.Clients.Polish = true;

        GenerationHistory polished = await fixture.Runner.HistoryAsync(
            WorkId,
            polishing.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(polished.Ready);

        GenerationHistory structured = await fixture.Runner.HistoryAsync(
            WorkId,
            other.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(structured.Ready);
    }

    [Fact]
    public async Task ThePolishLaneDoesNotUseStructuredWhenItsOwnAssignmentIsMissing()
    {
        SampleDomain polishing = new() { Key = "Polishing", Lane = AgentLane.Polish };

        using AgentsFixture fixture = new(polishing);

        fixture.Clients.Polish = false;
        fixture.Clients.Structured = true;

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            polishing.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(history.Ready);
        Assert.DoesNotContain(ModelPurpose.Structured, fixture.Clients.Profiled);
        Assert.Contains(ModelPurpose.Polish, fixture.Clients.Profiled);
        Assert.Equal(0, fixture.Clients.Handouts);
    }

    [Fact]
    public async Task TheOtherDomainsUseStructuredEvenWhenThePolishAssignmentIsMissing()
    {
        SampleDomain other = new();

        using AgentsFixture fixture = new(other);

        fixture.Clients.Polish = false;
        fixture.Clients.Structured = true;

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            other.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.True(history.Ready);
        Assert.DoesNotContain(ModelPurpose.Polish, fixture.Clients.Profiled);
        Assert.Contains(ModelPurpose.Structured, fixture.Clients.Profiled);
        Assert.Equal(0, fixture.Clients.Handouts);
    }

    [Fact]
    public async Task WithNeitherThePolishNorTheStructuredAssignmentThePolishDomainStaysUnavailable()
    {
        SampleDomain polishing = new() { Key = "Polishing", Lane = AgentLane.Polish };

        using AgentsFixture fixture = new(polishing);

        fixture.Clients.Polish = false;
        fixture.Clients.Structured = false;

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            polishing.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(history.Ready);
        Assert.Empty(history.Messages);
    }

    [Fact]
    public async Task WithNoModelAtAllEvenTheMainHistoryJustComesBackUnavailable()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Clients.Available = false;

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);

        Assert.False(history.Ready);
        Assert.Empty(history.Messages);
    }

    [Fact]
    public async Task ADomainResultCarriesWhatThatSubAgentSpentOnTheCall()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"一个反派法师\"}")
            .Reports(900, 300)
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty)) { OperationId = GenerationOperation.Create() });

        GenerationUpdate.Domain written = Assert.Single(second.OfType<GenerationUpdate.Domain>());

        Assert.Equal(1_200, written.Tokens);
    }

    [Fact]
    public async Task ADomainToolResultReadsAsItsEntriesInsteadOfADumpedDotNetObject()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"一个反派法师\"}")
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("生成一个反派法师"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty)) { OperationId = GenerationOperation.Create() });

        string summary = Assert.Single(
            second.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-write" && tool.Name.Length == 0).Summary;

        Assert.Contains("样例条目", summary, StringComparison.Ordinal);
        Assert.Contains("Sample-0001", summary, StringComparison.Ordinal);

        Assert.DoesNotContain(nameof(AgentDomainOutcome), summary, StringComparison.Ordinal);
        Assert.DoesNotContain("System.Collections", summary, StringComparison.Ordinal);
        Assert.DoesNotContain(nameof(AgentEntryRef), summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThePlanModeReportsWhatItHasSpentAsEachChapterLands()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"甲\"}")
            .Reports(900, 300)
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Reports(1_000, 200);

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        List<GenerationUpdate> updates = await Collect(fixture, request);

        GenerationUpdate.Usage[] spent = [.. updates.OfType<GenerationUpdate.Usage>()];

        Assert.Equal(2, spent.Length);
        Assert.True(spent[0].InputBudget > 0);
        Assert.Equal(1_000, spent[^1].InputTokens);
        Assert.Equal(500, spent[^1].OutputTokens);
    }

    [Fact]
    public async Task AModelConfigurationChangeRebuildsTheClientOnTheNextTurnAndKeepsTheHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(fixture, Ask("第一问"));

        int handouts = fixture.Clients.Handouts;

        fixture.Clients.Revision++;

        await Collect(fixture, Ask("第二问"));

        Assert.True(fixture.Clients.Handouts > handouts, "改过配置之后没有重新建客户端");
        Assert.Equal([1, 3], fixture.Scripted.Sizes);
    }

    [Fact]
    public async Task AnUntouchedConfigurationKeepsTheSameClientAcrossTurns()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(fixture, Ask("第一问"));

        int handouts = fixture.Clients.Handouts;

        await Collect(fixture, Ask("第二问"));

        Assert.Equal(handouts, fixture.Clients.Handouts);
    }

    [Fact]
    public async Task TwoEndpointsThatServeTheSameModelIdDoNotShareOneClient()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(
            fixture,
            Ask("第一问") with { ProviderKey = "alpha", ModelId = "sample-model" });

        int handouts = fixture.Clients.Handouts;

        await Collect(
            fixture,
            Ask("第二问") with { ProviderKey = "beta", ModelId = "sample-model" });

        Assert.True(fixture.Clients.Handouts > handouts, "换了端点之后还在用上一个端点的客户端");
    }

    [Fact]
    public async Task AModelConfigurationChangeAlsoRebuildsTheDomainAgent()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Says("{\"generated\":\"第一章\"}")
            .Turn()
            .Says("{\"generated\":\"第二章\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("第一章") },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        int handouts = fixture.Clients.Handouts;

        fixture.Clients.Revision++;

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("第二章") },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        Assert.True(fixture.Clients.Handouts > handouts, "改过模型配置之后子 agent 还在用旧客户端");
        Assert.Equal([1, 3], fixture.Scripted.Sizes);
    }

    [Fact]
    public async Task AskingTwiceInARowKeepsTheSameClientAndTheHistoryWithIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        GenerationRequest asked = Ask("第一问");

        await Collect(fixture, asked);

        int handouts = fixture.Clients.Handouts;

        await Collect(fixture, asked with { Turn = new GenerationTurn.Message("第二问") });

        Assert.Equal(handouts, fixture.Clients.Handouts);
        Assert.Equal([1, 3], fixture.Scripted.Sizes);
    }

    [Fact]
    public async Task ClearingDropsTheCachedSessionSoTheNextTurnStartsOver()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一句").Turn().Says("第二句");

        await Collect(fixture, Ask("第一问"));

        await fixture.Runner.ClearAsync(WorkId, TestContext.Current.CancellationToken);

        await Collect(fixture, Ask("第二问"));

        Assert.Equal([1, 1], fixture.Scripted.Sizes);
    }

    [Fact]
    public async Task ClearingPurgesEverySessionOfThatWorkAndTheCheckpoints()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Says("{\"generated\":\"第一章\"}");

        await fixture.Group.RunDomainAsync(
            domain,
            new AgentDomainCall(WorkId, domain.Key) { Arguments = Query("第一章") },
            AgentInjection.None,
            TestContext.Current.CancellationToken);

        await Collect(fixture, Ask("第一问"));

        await fixture.Runner.ClearAsync(WorkId, TestContext.Current.CancellationToken);

        Assert.Contains(WorkId, fixture.Sessions.Purged);
        Assert.Contains(WorkId, fixture.Checkpoints.Cleared);
        Assert.Equal(0, fixture.Sessions.Count);
    }

    [Fact]
    public async Task AThoughtWithNoWordsInItNeverReachesTheStoredHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Thinks(string.Empty).Says("好的");

        await Collect(fixture, Ask("写一个反派法师"));

        string? stored = fixture.Sessions.Raw(WorkId, SessionKey, null);

        Assert.NotNull(stored);
        Assert.DoesNotContain("\"reasoning\"", stored, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyThoughtAlreadyOnDiskIsSweptOnTheWayBackIn()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("第一问"));

        AgentHandle handle = (await fixture.Group.MainAsync(
            Ask("第一问"),
            TestContext.Current.CancellationToken))!;

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        history!.Add(new ChatMessage(
            ChatRole.Assistant,
            [
                new TextReasoningContent(string.Empty),
                new FunctionCallContent("c1", "LocateBook", new Dictionary<string, object?>())
            ]));

        handle.Session.SetInMemoryChatHistory(history);

        await fixture.Group.SaveAsync(handle, TestContext.Current.CancellationToken);

        fixture.Group.Forget();

        AgentHandle reopened = (await fixture.Group.MainAsync(
            Ask("第二问"),
            TestContext.Current.CancellationToken))!;

        Assert.True(reopened.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? restored));

        Assert.DoesNotContain(
            restored!.SelectMany(message => message.Contents),
            ReasoningContents.Hollow);

        Assert.Contains(
            restored!.SelectMany(message => message.Contents),
            content => content is FunctionCallContent);
    }

    [Fact]
    public async Task ASessionPickedModelStillGetsTheChatTiersFallbackBehindIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(
            fixture,
            Ask("写一段") with { ProviderKey = "alpha", ModelId = "sample-model" });

        Assert.Equal([ModelPurpose.Chat], fixture.Clients.Picked);
    }

    private static GenerationRequest Ask(string body)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body)) { OperationId = GenerationOperation.Create() };
    }

    private static JsonElement Query(string body)
    {
        using JsonDocument document = JsonDocument.Parse($"{{\"query\":\"{body}\"}}");

        return document.RootElement.Clone();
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
