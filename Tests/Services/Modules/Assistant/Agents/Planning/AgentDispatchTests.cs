using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentDispatchTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Session-0001";

    [Fact]
    public async Task AttachmentsOnTheUserTurnReachTheCalledDomain()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();
        fixture.Scripted
            .Calling("call-write", domain.Key, Query("读取附件并拆书"))
            .Turn()
            .Says("{\"generated\":\"拆解完成\"}")
            .Turn()
            .Says("附件内容已分析");

        GenerationAttachment attachment = new("原文.txt", "主角在雨夜发现门后有另一座城。");
        await Collect(fixture, Ask("请拆解附件", [attachment]));

        Assert.Equal(attachment, Assert.Single(domain.Prepared).Attachments.Single());
    }

    [Fact]
    public async Task OneReplyThatCallsTwoDomainsOnlyRunsTheEarliestAndNamesTheOrder()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-up", upstream.Key, Query("先铺上游"))
            .Calling("call-down", downstream.Key, Query("再铺下游"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("上游铺好了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("两个一起铺"));

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-down" && tool.Summary == Serial(downstream.Key, upstream.Key, downstream.Key));
    }

    [Fact]
    public async Task AttachmentsReachDomainsRunThroughScheduledPlans()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();
        using JsonDocument plan = JsonDocument.Parse(
            "[{\"domain\":\"Sample\",\"arguments\":{\"query\":\"拆解附件\"}}]");
        fixture.Scripted
            .Calling("call-compose", ComposeFunction.ToolName, new Dictionary<string, object?>
            {
                ["steps"] = plan.RootElement.Clone()
            })
            .Turn()
            .Says("{\"generated\":\"拆解完成\"}")
            .Turn()
            .Says("附件内容已分析");

        GenerationAttachment attachment = new("原文.txt", "村庄的钟每天都会少敲一次。");
        GenerationRequest request = Ask("按计划拆解附件", [attachment]) with
        {
            ModeKey = GenerationModes.Plan
        };

        await Collect(fixture, request);

        Assert.Equal(attachment, Assert.Single(domain.Prepared).Attachments.Single());
    }

    [Fact]
    public async Task AReplyThatListsTheLaterDomainFirstStillRunsTheEarlierOne()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-down", downstream.Key, Query("先铺下游"))
            .Calling("call-up", upstream.Key, Query("再铺上游"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("上游铺好了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("下游和上游各一个"));

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-down" && tool.Summary == Serial(downstream.Key, upstream.Key, downstream.Key));
    }

    [Fact]
    public async Task OnceOneDomainRunsTheTurnRefusesTheNextDomainAndNamesTheOrder()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        AgentDomains domains = new([upstream, downstream], NullLogger<AgentDomains>.Instance);
        AgentDispatch dispatch = new(domains);

        await Function(upstream, domains, dispatch).InvokeAsync(
            Arguments("生成一个"),
            TestContext.Current.CancellationToken);

        object? refused = await Function(downstream, domains, dispatch).InvokeAsync(
            Arguments("再生成一个"),
            TestContext.Current.CancellationToken);

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Equal(Serial(downstream.Key, upstream.Key, downstream.Key), refused);
    }

    [Fact]
    public async Task ALaterReplyThatGoesBackToAnEarlierDomainIsRefusedWithinTheSameTurn()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        AgentDomains domains = new([upstream, downstream], NullLogger<AgentDomains>.Instance);
        AgentDispatch dispatch = new(domains);

        await Function(downstream, domains, dispatch).InvokeAsync(
            Arguments("先铺下游"),
            TestContext.Current.CancellationToken);

        object? refused = await Function(upstream, domains, dispatch).InvokeAsync(
            Arguments("回头铺上游"),
            TestContext.Current.CancellationToken);

        Assert.Single(downstream.Writes);
        Assert.Empty(upstream.Prepared);
        Assert.Equal(Serial(upstream.Key, upstream.Key, downstream.Key), refused);
    }

    [Fact]
    public async Task TheDomainThatOwnsTheTurnCanBeCalledAgainForTheNextBatch()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        AgentDomains domains = new([upstream], NullLogger<AgentDomains>.Instance);
        AgentDispatch dispatch = new(domains);

        await Function(upstream, domains, dispatch).InvokeAsync(
            Arguments("第一批"),
            TestContext.Current.CancellationToken);

        object? second = await Function(upstream, domains, dispatch).InvokeAsync(
            Arguments("第二批"),
            TestContext.Current.CancellationToken);

        Assert.Equal(2, upstream.Writes.Count);
        Assert.IsType<AgentDomainOutcome>(second);
    }

    [Fact]
    public async Task OneReplyThatCallsTheSameDomainTwiceOnlyRunsOneOfThem()
    {
        SampleDomain upstream = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(upstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-a", upstream.Key, Query("写第一章"))
            .Calling("call-b", upstream.Key, Query("写第二章"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一章写好了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写两章"));

        Assert.Single(upstream.Writes);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-b" && tool.Summary == RecordingDirectives.RepeatedPrefix + upstream.Key);
    }

    private static DomainFunction Function(SampleDomain domain, AgentDomains domains, AgentDispatch dispatch)
    {
        return new DomainFunction(
            domain,
            WorkId,
            new RecordingDomainHost(Generated),
            new DomainSink(),
            domains,
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance,
            dispatch);
    }

    private static AIFunctionArguments Arguments(string body)
    {
        return new AIFunctionArguments { [SampleDomain.QueryField] = body };
    }

    private static ValueTask<AgentDomainRun?> Generated(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token)
    {
        using JsonDocument document = JsonDocument.Parse("{\"generated\":\"x\"}");

        return ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(document.RootElement.Clone(), 120, 30, 128_000));
    }

    [Fact]
    public async Task TheNextMessageStartsAFreshTurnSoAnEarlierDomainCanRunAgain()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-down", downstream.Key, Query("铺下游"))
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("下游好了")
            .Turn()
            .Calling("call-up", upstream.Key, Query("改上游"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("上游改好了");

        await Collect(fixture, Ask("铺下游"));
        await Collect(fixture, Ask("回头改上游"));

        Assert.Single(downstream.Writes);
        Assert.Single(upstream.Writes);
    }

    [Fact]
    public async Task AComposePlanRunsOnlyItsEarliestDomainThisTurnEvenWhenListedBackwards()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        using JsonDocument plan = JsonDocument.Parse(
            "[{\"domain\":\"Downstream\",\"arguments\":{\"query\":\"下游\"}},"
            + "{\"domain\":\"Upstream\",\"arguments\":{\"query\":\"上游\"}}]");

        fixture.Scripted
            .Calling("call-compose", ComposeFunction.ToolName, new Dictionary<string, object?>
            {
                ["steps"] = plan.RootElement.Clone()
            })
            .Turn()
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("停在上游");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("倒着连建"));

        Assert.Single(upstream.Writes);
        Assert.Empty(downstream.Writes);
        Assert.Empty(downstream.Prepared);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-compose" && tool.Summary == Serial(downstream.Key, upstream.Key, downstream.Key));
    }

    [Fact]
    public void TheDomainThatOwnsTheTurnKeepsItButNoOtherDomainCanJoin()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        AgentDispatch dispatch = new(new AgentDomains([upstream, downstream], NullLogger<AgentDomains>.Instance));

        Assert.True(dispatch.TryAdmit(downstream.Key, out _));
        Assert.True(dispatch.TryAdmit(downstream.Key, out _));

        Assert.False(dispatch.TryAdmit(upstream.Key, out string other));
        Assert.Equal(downstream.Key, other);
        Assert.Equal([upstream.Key, downstream.Key], dispatch.Ordered(other, upstream.Key));

        dispatch.Begin();

        Assert.True(dispatch.TryAdmit(upstream.Key, out _));
        Assert.False(dispatch.TryAdmit(downstream.Key, out _));
    }

    [Fact]
    public void TheDomainsAreRegisteredInTheCreationOrderTheDispatchRanksBy()
    {
        Assert.Equal(
            [
                WorkDomains.AnalysisKey,
                WorkDomains.MaterialKey,
                WorkDomains.WorldKey,
                WorkDomains.CharacterKey,
                WorkDomains.FactionKey,
                WorkDomains.PlaceKey,
                WorkDomains.PlotKey,
                WorkDomains.OutlineKey,
                WorkDomains.VolumeKey,
                WorkDomains.ChapterKey,
                WorkDomains.BlueprintKey,
                WorkDomains.ManuscriptKey,
                WorkDomains.PolishKey
            ],
            WorkAgentDomains.Keys);
    }

    [Fact]
    public async Task 子域未知异常只反馈可确认的失败事实而不转发原始异常()
    {
        SampleDomain domain = new()
        {
            Fault = _ => new InvalidOperationException("这一档只配了首选，补一个备选")
        };

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-write", domain.Key, Query("写一个反派法师"))
            .Turn()
            .Says("没做完，先补一个备选模型");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写一个反派法师"));

        string reason = RecordingDirectives.FaultedPrefix + domain.Key + "|"
            + fixture.Directives.Feedback(new(GenerationCause.Unknown));

        Assert.Empty(domain.Writes);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-write" && tool.Summary == reason);

        IReadOnlyList<string> sent = fixture.Scripted.Sent[^1];

        Assert.Contains(sent, line => line.Contains(reason, StringComparison.Ordinal));
        Assert.DoesNotContain(sent, line => line.Contains("Function failed", StringComparison.Ordinal));
        Assert.DoesNotContain(sent, line => line.Contains("这一档只配了首选", StringComparison.Ordinal));
        Assert.Contains(updates.OfType<GenerationUpdate.Diagnostic>(), update => update.Detail.Cause == GenerationCause.Unknown);
    }

    [Fact]
    public async Task AWriteThatLandsNothingHandsItsReasonBackWithTheUnfinishedResult()
    {
        SampleDomain domain = new()
        {
            Unwritten = [new AgentIssue("PolishWriteFailed", AgentIssueSeverity.Error)]
        };

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-write", domain.Key, Query("写一个反派法师"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("没写进去");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写一个反派法师"));

        Assert.Single(domain.Writes);
        Assert.Empty(updates.OfType<GenerationUpdate.Domain>());
        Assert.Contains(
            updates.OfType<GenerationUpdate.Issue>(),
            issue => issue.Detail.RuleKey == "PolishWriteFailed");
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-write" && tool.Summary == RecordingDirectives.UnfinishedPrefix + domain.Key);
    }

    [Fact]
    public async Task TheAuthorsOwnStopStillCancelsTheStepInsteadOfBeingReportedAsAFault()
    {
        SampleDomain domain = new();

        using CancellationTokenSource stop = new();

        DomainFunction function = new(
            domain,
            WorkId,
            new RecordingDomainHost(async (_, _, _, token) =>
            {
                await stop.CancelAsync();

                token.ThrowIfCancellationRequested();

                return null;
            }),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一个反派法师" },
            stop.Token));

        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task APlanStepThatHitsAPassingFaultIsRerunOnceByItselfInsteadOfStoppingThePlan()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) => ++calls == 1
                ? throw Transient()
                : Produced());

        Assert.Equal(2, calls);
        Assert.Single(domain.Writes);
        Assert.Null(result.Blocked);
        Assert.Equal(1, result.Outcome?.Produced);
    }

    [Fact]
    public async Task APlanStepThatKeepsFailingStopsAfterTheSecondTryAndHandsBackItsReason()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) =>
            {
                calls++;

                throw Transient();
            });

        Assert.Equal(DomainStep.PlanAttempts, calls);
        Assert.Empty(domain.Writes);
        Assert.Equal(
            RecordingDirectives.RefaultedPrefix + domain.Key + "|"
                + new RecordingDirectives().Feedback(new(GenerationCause.ProviderFailure) { Count = 503 }),
            result.Blocked);
    }

    [Fact]
    public async Task AStepThatFailedOnlyOnceStillSaysPlainlyThatItFailedWithoutClaimingARerun()
    {
        SampleDomain domain = new();

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) => throw new ModelCallException("首选和备选都失败了", Refused()) { Spent = true });

        Assert.StartsWith(RecordingDirectives.FaultedPrefix, result.Blocked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStepInsideAContinuousBuildIsRerunJustLikeAPlanStep()
    {
        SampleDomain domain = new();
        int calls = 0;

        object? reply = await DomainStep.RunAsync(
            domain,
            WorkId,
            AgentTools.Pack(Arguments("写一个反派法师")),
            null,
            new RecordingDomainHost((_, _, _, _) => ++calls == 1
                ? throw Transient()
                : Produced()),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(2, calls);
        Assert.Equal(1, Assert.IsType<AgentDomainOutcome>(reply).Produced);
    }

    [Fact]
    public async Task AStallIsAVerdictAndNotAPassingFaultSoTheStepIsNotRerunIntoAnotherLongWait()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) =>
            {
                calls++;

                throw ModelFaults.Localized(
                    new ModelStallException(ModelsText.StatusStalledMessage(300), 300, true, null));
            });

        Assert.Equal(1, calls);
        Assert.StartsWith(RecordingDirectives.FaultedPrefix, result.Blocked, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFaultInOurOwnCodeIsNeverRerunBecauseARerunWouldBreakTheSameWay()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) =>
            {
                calls++;

                throw new ArgumentException("同一个键加了两次");
            });

        Assert.Equal(1, calls);
        Assert.NotNull(result.Blocked);
    }

    [Fact]
    public async Task AToolsOwnFailureIsNeverRerunEitherBecauseItIsNotTheEndpointsFault()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) =>
            {
                calls++;

                Exception failure = new ModelCallException(ModelsText.StatusFaultTool, Transient());

                failure.Data["TY.ToolFault"] = "FetchSource";

                throw failure;
            });

        Assert.Equal(1, calls);
        Assert.NotNull(result.Blocked);
    }

    [Fact]
    public async Task AFailureThatAlreadySpentItsModelAttemptsIsNotRerunOnTopOfThem()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) =>
            {
                calls++;

                throw new ModelCallException("首选和备选都失败了", Transient()) { Spent = true };
            });

        Assert.Equal(1, calls);
        Assert.NotNull(result.Blocked);
    }

    [Fact]
    public async Task AStepThatAlreadyWroteSomethingIsNotRerunSoNothingIsProducedTwice()
    {
        SampleDomain domain = new() { Batch = 2, Paced = 1 };
        int calls = 0;

        AgentStepResult result = await Planned(
            domain,
            new DomainSink(),
            (_, _, _, _) => ++calls == 1
                ? Produced()
                : throw Transient());

        Assert.Equal(2, calls);
        Assert.Single(domain.Writes);
        Assert.NotNull(result.Blocked);
    }

    [Fact]
    public async Task ADomainCalledStraightFromTheConversationIsNotRerunBehindTheModelsBack()
    {
        SampleDomain domain = new();
        int calls = 0;

        AgentStepResult result = await DomainStep.TryRunAsync(
            domain,
            WorkId,
            AgentTools.Pack(Arguments("写一个反派法师")),
            null,
            new RecordingDomainHost((_, _, _, _) =>
            {
                calls++;

                throw Transient();
            }),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance,
            null,
            planned: false,
            reruns: false,
            TestContext.Current.CancellationToken);

        Assert.Equal(1, calls);
        Assert.NotNull(result.Blocked);
    }

    [Fact]
    public void ARerunIsWorthItOnlyForFaultsThatCouldPassOnASecondTry()
    {
        Assert.True(ModelFaults.Worth(Refused()));
        Assert.True(ModelFaults.Worth(Transient()));
        Assert.False(ModelFaults.Worth(new ModelCallException("都失败了", Refused()) { Spent = true }));
        Assert.False(ModelFaults.Worth(new ArgumentException("同一个键加了两次")));
        Assert.False(ModelFaults.Worth(
            new ModelCallException("密钥被拒", new HttpRequestException("密钥被拒", null, HttpStatusCode.Unauthorized))));
        Assert.False(ModelFaults.Worth(ModelFaults.Localized(
            new ModelStallException(ModelsText.StatusStalledMessage(300), 300, true, null))));
    }

    [Fact]
    public void 失败原因跳过取消且只由安全分类生成不截取异常原文()
    {
        RecordingDirectives directives = new();
        Exception layered = new OperationCanceledException(
            string.Empty,
            new InvalidOperationException("没有可用token\r\napi_key=secret-value"));

        Assert.Equal(string.Empty, DomainStep.Reason(layered, directives));
        string spoken = DomainStep.Reason(new InvalidOperationException(new string('长', DomainStep.MaxReasonLength + 50)), directives);
        Assert.Equal(directives.Feedback(new(GenerationCause.Unknown)), spoken);
        Assert.DoesNotContain("secret-value", spoken, StringComparison.Ordinal);
        Assert.Equal(string.Empty, DomainStep.Reason(new OperationCanceledException("只是取消"), directives));
    }

    private static ValueTask<AgentStepResult> Planned(
        SampleDomain domain,
        DomainSink sink,
        DomainRunner runner)
    {
        return DomainStep.TryRunAsync(
            domain,
            WorkId,
            AgentTools.Pack(Arguments("写一个反派法师")),
            null,
            new RecordingDomainHost(runner),
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance,
            null,
            planned: true,
            reruns: true,
            TestContext.Current.CancellationToken);
    }

    private static Exception Transient()
    {
        return ModelFaults.Localized(Refused());
    }

    private static Exception Refused()
    {
        return new HttpRequestException("端点暂时不可用", null, HttpStatusCode.ServiceUnavailable);
    }

    private static ValueTask<AgentDomainRun?> Produced()
    {
        using JsonDocument document = JsonDocument.Parse("{\"generated\":\"甲\"}");

        return ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(document.RootElement.Clone(), 0, 0, 0));
    }

    private static string Serial(string refused, params string[] order)
    {
        return RecordingDirectives.SerialPrefix + refused + "|" + string.Join("-", order);
    }

    private static Dictionary<string, object?> Query(string body)
    {
        return new Dictionary<string, object?> { [SampleDomain.QueryField] = body };
    }

    private static GenerationRequest Ask(
        string body,
        IReadOnlyList<GenerationAttachment>? attachments = null)
    {
        return new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Message(body) { Attachments = attachments ?? [] })
        {
            OperationId = GenerationOperation.Create()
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
