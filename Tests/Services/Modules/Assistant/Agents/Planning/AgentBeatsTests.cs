using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentBeatsTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheSubDomainsThinkingReachesTheConversationBeforeItsToolReturns()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Thinks("先想反派的动机")
            .Says("{\"generated\":\"反派法师\"}")
            .Turn()
            .Says("写好了");

        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Ask("写一个反派法师"), Token))
        {
            updates.Add(update);
        }

        int working = updates.FindIndex(update => update is GenerationUpdate.Working { CallId: "call-write" });
        int returned = updates.FindIndex(update => update is GenerationUpdate.Tool { CallId: "call-write", Name: "" });

        Assert.True(working >= 0, "子域的思考没有传到主对话");
        Assert.True(returned >= 0, "工具结果没有回来");
        Assert.True(working < returned, "子域的思考在工具返回之后才到");

        GenerationUpdate.Working beat = (GenerationUpdate.Working)updates[working];

        Assert.Equal(domain.Key, beat.DomainKey);
        Assert.Equal("先想反派的动机", beat.Delta);
    }

    [Fact]
    public async Task StoppingWhileTheSubDomainIsStillThinkingEndsCleanlyAndKeepsTheQuestion()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted.HoldCall = 2;

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Thinks("先想反派的动机")
            .Turn()
            .Says("写好了");

        using CancellationTokenSource source = new();

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("写一个反派法师", "ui-hold"), source.Token)
            .GetAsyncEnumerator(source.Token))
        {
            while (await stream.MoveNextAsync())
            {
                if (stream.Current is GenerationUpdate.Working)
                {
                    await source.CancelAsync();

                    break;
                }
            }
        }

        fixture.Group.Forget();

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("写一个反派法师", spoken.Body);
    }

    [Fact]
    public async Task EveryPlanStepsThinkingArrivesUnderTheComposeCallThatScheduledIt()
    {
        SampleDomain upstream = new() { Key = "Upstream" };
        SampleDomain downstream = new() { Key = "Downstream" };

        using AgentsFixture fixture = new(upstream, downstream);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游"), ("Downstream", "下游")))
            .Turn()
            .Thinks("上游先定口径")
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Thinks("下游接着上游写")
            .Says("{\"generated\":\"乙\"}")
            .Turn()
            .Says("两步都做完了");

        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("先铺上游再铺下游"), Token))
        {
            updates.Add(update);
        }

        GenerationUpdate.Working[] thinking = [.. updates.OfType<GenerationUpdate.Working>()];

        Assert.Equal(
            [upstream.Key, downstream.Key],
            thinking.Select(beat => beat.DomainKey));

        Assert.Equal(["上游先定口径", "下游接着上游写"], thinking.Select(beat => beat.Delta));
        Assert.All(thinking, beat => Assert.Equal("call-plan", beat.CallId));

        int composed = updates.FindIndex(update => update is GenerationUpdate.Tool
        {
            CallId: "call-plan",
            Name: ComposeFunction.ToolName
        });

        Assert.True(composed >= 0, "计划的那次工具调用没有传出来");
        Assert.True(updates.IndexOf(thinking[0]) > composed, "子域的思考排在 Compose 之前");

        int settled = updates.FindIndex(update => update is GenerationUpdate.Tool
        {
            CallId: "call-plan",
            Name: ""
        });

        Assert.True(settled > composed, "Compose 的工具结果没有传出来");
        Assert.True(
            updates.IndexOf(thinking[0]) > settled,
            "计划模式下 Compose 先收结果再执行各步，子域的思考必然排在结果之后");
    }

    [Fact]
    public async Task ADirectRunForwardsTheDomainsThinkingWithNoCallIdSoTheConversationCanOpenItsOwnPanel()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Thinks("第一章收一收")
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Thinks("第二章把对白提亮")
            .Says("{\"generated\":\"乙\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        };

        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        GenerationUpdate.Working[] thinking = [.. updates.OfType<GenerationUpdate.Working>()];

        Assert.Equal(["第一章收一收", "第二章把对白提亮"], thinking.Select(beat => beat.Delta));
        Assert.All(thinking, beat => Assert.Equal(domain.Key, beat.DomainKey));
        Assert.All(thinking, beat => Assert.Equal(string.Empty, beat.CallId));

        int[] carded =
        [
            .. updates
                .Select((update, index) => (update, index))
                .Where(pair => pair.update is GenerationUpdate.Domain)
                .Select(pair => pair.index)
        ];

        Assert.Equal(2, carded.Length);
        Assert.True(updates.IndexOf(thinking[0]) < carded[0], "第一章的思考排在第一章的卡片之后");
        Assert.True(updates.IndexOf(thinking[1]) < carded[1], "第二章的思考排在第二章的卡片之后");
    }

    [Fact]
    public async Task EveryChaptersThinkingStaysBetweenItsOwnStartAndItsOwnCardEvenWhenTheReaderFallsBehind()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Thinks("第一章收一收")
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Thinks("第二章把对白提亮")
            .Says("{\"generated\":\"乙\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        };

        List<string> order = [];
        bool lagged = false;

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            if (!lagged && update is GenerationUpdate.Progress)
            {
                lagged = true;

                await Task.Delay(300, Token);
            }

            switch (update)
            {
                case GenerationUpdate.Progress progress:
                    order.Add("开始" + progress.Completed);

                    break;

                case GenerationUpdate.Working working:
                    order.Add(working.Delta);

                    break;

                case GenerationUpdate.Usage:
                    order.Add("用量");

                    break;

                case GenerationUpdate.Domain:
                    order.Add("卡片");

                    break;
            }
        }

        Assert.Equal(
            ["开始1", "第一章收一收", "用量", "卡片", "开始2", "第二章把对白提亮", "用量", "卡片"],
            order);
    }

    [Fact]
    public async Task APlanStepsLastThoughtIsNotLostWhenTheReaderFallsBehindAsTheStepEnds()
    {
        SampleDomain domain = new() { Key = "Upstream" };

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-plan", ComposeFunction.ToolName, Steps(("Upstream", "上游")))
            .Turn()
            .Thinks("先想甲")
            .Thinks("再想乙")
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("做完了");

        List<GenerationUpdate> updates = [];
        bool lagged = false;

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(Planned("铺一步上游"), Token))
        {
            updates.Add(update);

            if (!lagged && update is GenerationUpdate.Working)
            {
                lagged = true;

                await Task.Delay(300, Token);
            }
        }

        GenerationUpdate.Working[] thinking = [.. updates.OfType<GenerationUpdate.Working>()];

        Assert.Equal("先想甲再想乙", string.Concat(thinking.Select(beat => beat.Delta)));

        int carded = updates.FindIndex(update => update is GenerationUpdate.Domain);

        Assert.True(carded >= 0, "这一步的卡片没有出来");
        Assert.All(thinking, beat => Assert.True(updates.IndexOf(beat) < carded, "这一步的思考排在了自己的卡片之后"));
    }

    [Fact]
    public async Task AWholeDomainPlanRunThatNamesNoEntriesForwardsNoThinking()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Thinks("这一段不该露到对话里")
            .Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Resume())
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key
        };

        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        Assert.Single(updates.OfType<GenerationUpdate.Domain>());
        Assert.Empty(updates.OfType<GenerationUpdate.Working>());
    }

    [Fact]
    public async Task StoppingADirectRunWhileTheDomainIsStillThinkingEndsCleanly()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.HoldCall = 1;

        fixture.Scripted
            .Thinks("想到一半")
            .Says("{\"generated\":\"甲\"}");

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message(string.Empty))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001"]
        };

        using CancellationTokenSource source = new();

        bool heard = false;

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(request, source.Token)
            .GetAsyncEnumerator(source.Token))
        {
            while (await stream.MoveNextAsync())
            {
                if (stream.Current is GenerationUpdate.Working)
                {
                    heard = true;

                    await source.CancelAsync();

                    break;
                }
            }
        }

        Assert.True(heard, "想到一半的思考没有传出来");
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task ALongReplyWithNoBeatsInBetweenStillDeliversEveryChunkAndBothBeats()
    {
        DomainSink sink = new();
        List<string> arrived = [];

        await using (AgentBeats beats = new(sink))
        {
            await using IAsyncEnumerator<Microsoft.Agents.AI.AgentResponseUpdate> updates = Chunks(400, Token).GetAsyncEnumerator(Token);

            while (true)
            {
                AgentArrival arrival = await beats.NextAsync(updates, Token);

                if (arrival.Beat is { } beat)
                {
                    arrived.Add("心跳:" + beat.Delta);

                    continue;
                }

                if (arrival.Current is not { } current)
                {
                    break;
                }

                arrived.Add(current.Text);

                if (current.Text == "199")
                {
                    sink.Beat(new DomainBeat("Sample", "call-1", "中段"));
                }
            }

            sink.Beat(new DomainBeat("Sample", "call-1", "收尾"));

            arrived.AddRange(beats.Close().Select(beat => "收尾:" + beat.Delta));
        }

        Assert.Equal(
            [.. Enumerable.Range(0, 200).Select(index => index.ToString()), "心跳:中段", .. Enumerable.Range(200, 200).Select(index => index.ToString()), "收尾:收尾"],
            arrived);
    }

    [Fact]
    public async Task StoppingWhileWaitingOnAQuietStreamComesBackAsCancelledRightAway()
    {
        DomainSink sink = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        await using AgentBeats beats = new(sink);
        await using IAsyncEnumerator<Microsoft.Agents.AI.AgentResponseUpdate> updates = Quiet(stop.Token).GetAsyncEnumerator(stop.Token);

        stop.CancelAfter(TimeSpan.FromMilliseconds(50));

        AgentArrival arrival = await beats.NextAsync(updates, stop.Token).WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.True(arrival.Cancelled);
        Assert.Null(arrival.Current);
        Assert.Null(arrival.Beat);
    }

    [Fact]
    public async Task BeatsHeardWhileAStepRunsAndRightAfterItEndsAllComeOutAlongsideIt()
    {
        DomainSink sink = new();
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> heard = [];

        await using AgentBeats beats = new(sink);

        Task producer = Task.Run(async () =>
        {
            sink.Beat(new DomainBeat("Sample", "call-1", "一"));
            await Task.Delay(20, Token);
            sink.Beat(new DomainBeat("Sample", "call-1", "二"));
            await Task.Delay(20, Token);
            sink.Beat(new DomainBeat("Sample", "call-1", "三"));
            running.SetResult();
        }, Token);

        await foreach (DomainBeat beat in beats.AlongsideAsync(running.Task, Token))
        {
            heard.Add(beat.Delta);
        }

        await producer;

        Assert.Equal(["一", "二", "三"], heard);
    }

    private static async IAsyncEnumerable<Microsoft.Agents.AI.AgentResponseUpdate> Chunks(
        int count,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        for (int index = 0; index < count; index++)
        {
            await Task.Yield();

            token.ThrowIfCancellationRequested();

            yield return new Microsoft.Agents.AI.AgentResponseUpdate(Microsoft.Extensions.AI.ChatRole.Assistant, index.ToString());
        }
    }

    private static async IAsyncEnumerable<Microsoft.Agents.AI.AgentResponseUpdate> Quiet(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token = default)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, token);

        yield break;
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

    private static GenerationRequest Planned(string body)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body))
        {
            OperationId = GenerationOperation.Create(),
            ModeKey = GenerationModes.Plan
        };
    }

    private static GenerationRequest Ask(string body, string id = "")
    {
        return new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Message(body) { Id = id })
        {
            OperationId = GenerationOperation.Create()
        };
    }
}
