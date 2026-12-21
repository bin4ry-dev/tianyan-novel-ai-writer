using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentRepairTests
{
    [Fact]
    public void AToolResultWithNoCallBehindItIsStrippedBeforeTheHistoryGoesOut()
    {
        List<ChatMessage> history =
        [
            Said("第一问"),
            Answered("第一答"),
            Tooled(new FunctionResultContent("call_43880", "拆书结果"))
        ];

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(1, report.Orphaned);
        Assert.Equal(2, history.Count);
        Assert.DoesNotContain(Contents(history), content => content is FunctionResultContent);
    }

    [Fact]
    public void AnApprovalAnswerWhoseRequestWasAlreadyGoneIsStrippedWithItsResult()
    {
        FunctionCallContent call = Calling("call_43885", "Volume");

        List<ChatMessage> history =
        [
            Said("第一问"),
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call_43885", true, call)]),
            Tooled(new FunctionResultContent("call_43885", "分卷结果"))
        ];

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(2, report.Orphaned);
        Assert.Single(history);
        Assert.DoesNotContain(Contents(history), content => content is ToolApprovalResponseContent);
        Assert.DoesNotContain(Contents(history), content => content is FunctionResultContent);
    }

    [Fact]
    public void AToolCallWithNoResultGetsOneSoTheCallAndTheResultStayPaired()
    {
        List<ChatMessage> history =
        [
            Said("列一下角色"),
            new ChatMessage(ChatRole.Assistant, [Calling("call-1", "ListEntries")])
        ];

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(1, report.Dangling);

        FunctionResultContent filled = Assert.Single(Contents(history).OfType<FunctionResultContent>());

        Assert.Equal("call-1", filled.CallId);
        Assert.Equal(ChatRole.Tool, history[^1].Role);
    }

    [Fact]
    public void TheFilledResultLandsRightAfterTheCallAndNotAtTheEndOfTheHistory()
    {
        List<ChatMessage> history =
        [
            Said("列一下角色"),
            new ChatMessage(ChatRole.Assistant, [Calling("call-1", "ListEntries")]),
            Said("算了，聊点别的"),
            Answered("好")
        ];

        AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(ChatRole.Tool, history[2].Role);
        Assert.Equal("call-1", Assert.Single(Contents([history[2]]).OfType<FunctionResultContent>()).CallId);
    }

    [Fact]
    public void APendingConfirmationSurvivesAPlainReloadSoTheUserCanStillAnswerIt()
    {
        List<ChatMessage> history = Waiting();

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(AgentRepairReport.None, report);
        Assert.Contains(Contents(history), content => content is ToolApprovalRequestContent);
    }

    [Fact]
    public void APendingConfirmationIsClosedOutWhenTheModelChanges()
    {
        List<ChatMessage> history = Waiting();

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Seal);

        Assert.Equal(1, report.Closed);
        Assert.DoesNotContain(Contents(history), content => content is ToolApprovalRequestContent);
    }

    [Fact]
    public void SealingClearsEveryStalePendingConfirmationButKeepsTheCallThatAlreadyRan()
    {
        FunctionCallContent ran = Calling("call-done", "FetchSource");

        List<ChatMessage> history =
        [
            Said("拆这本书"),
            new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_call-done", ran)]),
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call-done", true, ran)]),
            Tooled(new FunctionResultContent("call-done", "已抓取 12 章")),
            new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_a", Calling("call-a", "Analysis"))]),
            new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_f1", Calling("call-f1", "FetchSource"))]),
            new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_f2", Calling("call-f2", "FetchSource"))])
        ];

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Seal);

        Assert.Equal(3, report.Closed);
        Assert.DoesNotContain(
            Contents(history),
            content => content is ToolApprovalRequestContent request && request.ToolCall.CallId != "call-done");
        Assert.Contains(
            Contents(history),
            content => content is ToolApprovalRequestContent request && request.ToolCall.CallId == "call-done");
        Assert.Contains(
            Contents(history),
            content => content is FunctionResultContent result && result.CallId == "call-done");
    }

    [Fact]
    public void TheHistoryNeverEndsOnAFunctionCallTurnAfterItIsMended()
    {
        foreach (AgentRepairMode mode in new[] { AgentRepairMode.Keep, AgentRepairMode.Seal })
        {
            List<ChatMessage> history =
            [
                Said("写一个反派法师"),
                new ChatMessage(ChatRole.Assistant, [Calling("call-1", "Volume")])
            ];

            AgentRepair.Mend(history, mode);

            Assert.DoesNotContain(
                history[^1].Contents,
                content => content is FunctionCallContent or ToolApprovalRequestContent);
        }
    }

    [Fact]
    public void AnApprovedCallThatNeverReturnedIsFilledEvenThoughItWentThroughAConfirmation()
    {
        FunctionCallContent call = Calling("call-1", "Volume");

        List<ChatMessage> history =
        [
            Said("分个卷"),
            new ChatMessage(ChatRole.Assistant, [new ToolApprovalRequestContent("ficc_call-1", call)]),
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call-1", true, call)])
        ];

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        Assert.Equal(1, report.Dangling);
        Assert.Equal(0, report.Orphaned);
        Assert.Equal("call-1", Assert.Single(Contents(history).OfType<FunctionResultContent>()).CallId);
    }

    [Fact]
    public void AHistoryThatIsAlreadyLegalIsLeftExactlyAsItWas()
    {
        List<ChatMessage> history =
        [
            Said("列一下角色"),
            new ChatMessage(ChatRole.Assistant, [Calling("call-1", "ListEntries")]),
            Tooled(new FunctionResultContent("call-1", "Character-0001 沈砚")),
            Answered("列好了")
        ];

        Assert.Equal(AgentRepairReport.None, AgentRepair.Mend(history, AgentRepairMode.Keep));
        Assert.Equal(4, history.Count);
    }

    [Fact]
    public void ANativeSearchResultIsNotMistakenForAnOrphan()
    {
        List<ChatMessage> history =
        [
            Said("查一下"),
            new ChatMessage(ChatRole.Assistant, [new WebSearchToolCallContent("ws-1")]),
            Tooled(new WebSearchToolResultContent("ws-1"))
        ];

        Assert.Equal(AgentRepairReport.None, AgentRepair.Mend(history, AgentRepairMode.Keep));
        Assert.Equal(3, history.Count);
    }

    [Fact]
    public void AnEmptyHistoryIsNotTouchedAndReportsNothing()
    {
        List<ChatMessage> history = [];

        Assert.Equal(AgentRepairReport.None, AgentRepair.Mend(history, AgentRepairMode.Seal));
        Assert.Empty(history);
    }

    [Fact]
    public async Task SwitchingModelsWhileAConfirmationIsPendingDoesNotHandTheCallOverUnclosed()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await AskedForApprovalAsync(fixture, "alpha");

        IReadOnlyList<ChatMessage> history = Stored(await HandleAsync(fixture, "beta"));

        Assert.DoesNotContain(Contents(history), content => content is ToolApprovalRequestContent);

        Assert.Equal(
            [.. Contents(history).OfType<FunctionCallContent>().Select(call => call.CallId)],
            [.. Contents(history).OfType<FunctionResultContent>().Select(result => result.CallId)]);
    }

    [Fact]
    public async Task ReopeningOnTheSameModelLeavesThePendingConfirmationAnswerable()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await AskedForApprovalAsync(fixture, "alpha");

        fixture.Group.Forget();

        Assert.Contains(
            Contents(Stored(await HandleAsync(fixture, "alpha"))),
            content => content is ToolApprovalRequestContent);
    }

    [Fact]
    public async Task AnInterruptedToolCallIsPairedUpBeforeTheNextModelSeesIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("第一问", "alpha"));

        await PoisonAsync(
            fixture,
            "alpha",
            new ChatMessage(ChatRole.Assistant, [Calling("call-cut", "ListEntries")]));

        IReadOnlyList<ChatMessage> history = Stored(await HandleAsync(fixture, "beta"));

        FunctionResultContent filled = Assert.Single(Contents(history).OfType<FunctionResultContent>());

        Assert.Equal("call-cut", filled.CallId);

        Assert.DoesNotContain(
            history[^1].Contents,
            content => content is FunctionCallContent or ToolApprovalRequestContent);
    }

    [Fact]
    public async Task AToolResultLeftBehindWithoutItsCallIsGoneBeforeTheNextModelSeesIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("第一问", "alpha"));

        await PoisonAsync(
            fixture,
            "alpha",
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent(
                "ficc_call_43880",
                true,
                Calling("call_43880", "Volume"))]),
            Tooled(new FunctionResultContent("call_43880", "拆书结果")));

        IReadOnlyList<ChatMessage> history = Stored(await HandleAsync(fixture, "beta"));

        Assert.Empty(Contents(history).OfType<FunctionResultContent>());
        Assert.Empty(Contents(history).OfType<ToolApprovalResponseContent>());
    }

    [Fact]
    public async Task AHistoryBrokenMidConversationIsMendedBeforeTheNextTurnGoesOut()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的").Turn().Says("接着好");

        await Collect(fixture, Ask("第一问", "alpha"));

        AgentHandle standing = await HandleAsync(fixture, "alpha");

        Assert.True(standing.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? live));

        live!.Add(Tooled(new FunctionResultContent("call_43888", "没有调用的结果")));

        standing.Session.SetInMemoryChatHistory(live);

        await Collect(fixture, Ask("第二问", "alpha"));

        Assert.Empty(Contents(Stored(standing)).OfType<FunctionResultContent>());

        Assert.DoesNotContain(
            "没有调用的结果",
            string.Join("\n", fixture.Scripted.Prompts),
            System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task ThreeEndpointSwitchesInARowEachHandOverALegalHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("第一问", "openai"));

        string standing = "openai";

        foreach (string next in new[] { "gemini", "anthropic", "openai" })
        {
            await PoisonAsync(
                fixture,
                standing,
                new ChatMessage(ChatRole.Assistant, [Calling("call-" + next, "ListEntries")]),
                Tooled(new FunctionResultContent("call-orphan-" + next, "没有调用的结果")));

            IReadOnlyList<ChatMessage> history = Stored(await HandleAsync(fixture, next));

            Assert.Equal(
                [.. Contents(history).OfType<FunctionCallContent>().Select(call => call.CallId)],
                [.. Contents(history).OfType<FunctionResultContent>().Select(result => result.CallId)]);

            Assert.DoesNotContain(
                history[^1].Contents,
                content => content is FunctionCallContent or ToolApprovalRequestContent);

            standing = next;
        }
    }

    [Fact]
    public async Task AConfirmationNobodyAnsweredIsHandedBackInsteadOfBeingRejectedForTheUser()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-write", SampleDomain.DomainKey, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("等你答复")
            .Turn()
            .Says("这一句本不该被叫出来");

        await Collect(fixture, Ask("生成一个反派法师", "alpha"));

        List<GenerationUpdate> resumed = await Collect(fixture, Resumed("alpha"));

        GenerationUpdate.Approval handed = Assert.Single(resumed.OfType<GenerationUpdate.Approval>());

        Assert.Equal("call-write", handed.CallId);

        Assert.DoesNotContain(
            resumed.OfType<GenerationUpdate.Text>(),
            update => update.Delta.Contains("本不该被叫出来", System.StringComparison.Ordinal));

        AgentHandle handle = await HandleAsync(fixture, "alpha");

        Assert.Empty(Contents(Stored(handle)).OfType<ToolApprovalResponseContent>());
        Assert.Single(Standing(handle));
    }

    [Fact]
    public async Task TwoResumesInARowKeepHandingTheSameConfirmationBackInsteadOfBurningIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-write", SampleDomain.DomainKey, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("等你答复");

        await Collect(fixture, Ask("生成一个反派法师", "alpha"));

        int callsBefore = fixture.Scripted.Calls;

        List<GenerationUpdate> once = await Collect(fixture, Resumed("alpha"));
        List<GenerationUpdate> twice = await Collect(fixture, Resumed("alpha"));

        Assert.Equal("call-write", Assert.Single(once.OfType<GenerationUpdate.Approval>()).CallId);
        Assert.Equal("call-write", Assert.Single(twice.OfType<GenerationUpdate.Approval>()).CallId);

        Assert.Equal(callsBefore, fixture.Scripted.Calls);

        AgentHandle handle = await HandleAsync(fixture, "alpha");

        Assert.Equal("call-write", Assert.Single(Standing(handle)));
    }

    [Fact]
    public async Task AnsweringTheConfirmationClearsItAndLetsTheToolRun()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> asked = await Collect(fixture, Ask("生成一个反派法师", "alpha"));

        GenerationUpdate.Approval waiting = Assert.Single(asked.OfType<GenerationUpdate.Approval>());

        await Collect(fixture, Answered(waiting.CallId, true, "alpha"));

        AgentHandle handle = await HandleAsync(fixture, "alpha");

        Assert.Empty(Standing(handle));
        Assert.NotEmpty(domain.Writes);
    }

    [Fact]
    public async Task AConfirmationLeftBehindWhenTheUserChangesTopicIsExpiredWithAReason()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-write", SampleDomain.DomainKey, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("等你答复")
            .Turn()
            .Says("换个话题也行");

        await Collect(fixture, Ask("生成一个反派法师", "alpha"));

        await Collect(fixture, Ask("算了，聊点别的", "alpha"));

        AgentHandle handle = await HandleAsync(fixture, "alpha");

        ToolApprovalResponseContent settled = Assert.Single(
            Contents(Stored(handle)).OfType<ToolApprovalResponseContent>());

        Assert.False(settled.Approved);
        Assert.Equal(RecordingDirectives.ExpiredReason, settled.Reason);
        Assert.Empty(Standing(handle));
    }

    [Fact]
    public void AnApprovedCallStoppedMidRunBecomesAPlainCallWithAStoppedResultRightAfterIt()
    {
        List<ChatMessage> history = Waiting();
        FunctionCallContent call = Calling("call_793244", "Volume");

        int settled = AgentRepair.Interrupt(
            history,
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call_793244", true, call)]),
            _ => null,
            name => RecordingDirectives.InterruptedPrefix + name);

        Assert.Equal(1, settled);
        Assert.Equal(3, history.Count);
        Assert.DoesNotContain(Contents(history), content => content is ToolApprovalRequestContent);
        Assert.DoesNotContain(Contents(history), content => content is ToolApprovalResponseContent);

        Assert.Equal(
            "call_793244",
            Assert.Single(history[1].Contents.OfType<FunctionCallContent>()).CallId);

        FunctionResultContent stopped = Assert.Single(history[2].Contents.OfType<FunctionResultContent>());

        Assert.Equal(ChatRole.Tool, history[2].Role);
        Assert.Equal("call_793244", stopped.CallId);
        Assert.Equal(RecordingDirectives.InterruptedPrefix + "Volume", stopped.Result);

        Assert.Equal(0, AgentRepair.Mend(history, AgentRepairMode.Keep).Orphaned);
    }

    [Fact]
    public void ACallThatFinishedBeforeTheStopKeepsItsRealResultInsteadOfAStoppedOne()
    {
        List<ChatMessage> history = Waiting();
        FunctionCallContent call = Calling("call_793244", "Volume");
        FunctionResultContent real = new("call_793244", "分卷已写入");

        AgentRepair.Interrupt(
            history,
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call_793244", true, call)]),
            callId => callId == "call_793244" ? real : null,
            name => RecordingDirectives.InterruptedPrefix + name);

        Assert.Same(real, Assert.Single(Contents(history).OfType<FunctionResultContent>()));
    }

    [Fact]
    public void ARejectedOrAlreadyAnsweredCallIsLeftExactlyAsItWas()
    {
        FunctionCallContent call = Calling("call_793244", "Volume");

        List<ChatMessage> rejected = Waiting();

        Assert.Equal(0, AgentRepair.Interrupt(
            rejected,
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call_793244", false, call)]),
            _ => null,
            name => name));
        Assert.Single(Contents(rejected).OfType<ToolApprovalRequestContent>());

        List<ChatMessage> answered = Waiting();

        answered.Add(Tooled(new FunctionResultContent("call_793244", "分卷已写入")));

        Assert.Equal(0, AgentRepair.Interrupt(
            answered,
            new ChatMessage(ChatRole.User, [new ToolApprovalResponseContent("ficc_call_793244", true, call)]),
            _ => null,
            name => name));
        Assert.Equal(3, answered.Count);
    }

    private static IReadOnlyList<string> Standing(AgentHandle handle)
    {
        IReadOnlyList<ChatMessage> history = Stored(handle);

        HashSet<string> answered = new(
            Contents(history)
                .OfType<ToolApprovalResponseContent>()
                .Select(response => response.ToolCall.CallId),
            System.StringComparer.Ordinal);

        return
        [
            .. Contents(history)
                .OfType<ToolApprovalRequestContent>()
                .Select(request => request.ToolCall.CallId)
                .Where(callId => !answered.Contains(callId))
                .Distinct(System.StringComparer.Ordinal)
        ];
    }

    private static GenerationRequest Resumed(string providerKey)
    {
        return new GenerationRequest("Work-0001", "Conversation-0001", new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ProviderKey = providerKey,
            ModelId = "sample-model"
        };
    }

    private static GenerationRequest Answered(string callId, bool approved, string providerKey)
    {
        return new GenerationRequest(
            "Work-0001",
            "Conversation-0001",
            new GenerationTurn.Approval(callId, approved, string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ProviderKey = providerKey,
            ModelId = "sample-model"
        };
    }

    private static async Task AskedForApprovalAsync(AgentsFixture fixture, string providerKey)
    {
        fixture.Scripted
            .Calling("call-write", SampleDomain.DomainKey, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("等你答复");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成一个反派法师", providerKey));

        Assert.Single(updates.OfType<GenerationUpdate.Approval>());
    }

    private static async Task PoisonAsync(
        AgentsFixture fixture,
        string providerKey,
        params ChatMessage[] added)
    {
        AgentHandle handle = await HandleAsync(fixture, providerKey);

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        history!.AddRange(added);

        handle.Session.SetInMemoryChatHistory(history);

        await fixture.Group.SaveAsync(handle, TestContext.Current.CancellationToken);
    }

    private static async Task<AgentHandle> HandleAsync(AgentsFixture fixture, string providerKey)
    {
        return (await fixture.Group.MainAsync(
            Ask("接着聊", providerKey),
            TestContext.Current.CancellationToken))!;
    }

    private static IReadOnlyList<ChatMessage> Stored(AgentHandle handle)
    {
        return handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history) && history is not null
            ? history
            : [];
    }

    private static GenerationRequest Ask(string body, string providerKey)
    {
        return new GenerationRequest("Work-0001", "Conversation-0001", new GenerationTurn.Message(body))
        {
            OperationId = GenerationOperation.Create(),
            ProviderKey = providerKey,
            ModelId = "sample-model"
        };
    }

    private static async Task<List<GenerationUpdate>> Collect(
        AgentsFixture fixture,
        GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner
            .RunAsync(request, TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }

    [Fact]
    public void AHistoryWithNothingToMendKeepsEveryMessageAndItsContentsUntouched()
    {
        FunctionCallContent call = Calling("call-1", "ListEntries");

        List<ChatMessage> history =
        [
            Said("列一下角色"),
            new ChatMessage(ChatRole.Assistant, [call]),
            Tooled(new FunctionResultContent("call-1", "两个角色")),
            Answered("有两个")
        ];

        ChatMessage[] messages = [.. history];
        IList<AIContent>[] contents = [.. history.Select(message => message.Contents)];

        AgentRepairReport keep = AgentRepair.Mend(history, AgentRepairMode.Keep);
        AgentRepairReport seal = AgentRepair.Mend(history, AgentRepairMode.Seal);

        Assert.False(keep.Mended);
        Assert.False(seal.Mended);
        Assert.Equal(messages, history);
        Assert.Equal(contents, history.Select(message => message.Contents));
    }

    private static List<ChatMessage> Waiting()
    {
        return
        [
            Said("分个卷"),
            new ChatMessage(
                ChatRole.Assistant,
                [new ToolApprovalRequestContent("ficc_call_793244", Calling("call_793244", "Volume"))])
        ];
    }

    private static FunctionCallContent Calling(string callId, string name)
    {
        return new FunctionCallContent(callId, name, new Dictionary<string, object?>());
    }

    private static ChatMessage Said(string body)
    {
        return new ChatMessage(ChatRole.User, body);
    }

    private static ChatMessage Answered(string body)
    {
        return new ChatMessage(ChatRole.Assistant, body);
    }

    private static ChatMessage Tooled(AIContent content)
    {
        return new ChatMessage(ChatRole.Tool, [content]);
    }

    private static IEnumerable<AIContent> Contents(IEnumerable<ChatMessage> messages)
    {
        return messages.SelectMany(message => message.Contents);
    }
}
