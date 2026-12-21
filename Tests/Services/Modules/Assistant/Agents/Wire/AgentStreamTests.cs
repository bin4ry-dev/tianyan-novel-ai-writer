using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentStreamTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABurstOfDeltasArrivesWholeAndInOrderWithEveryBoundaryKept()
    {
        List<GenerationUpdate> updates = await Collect(_ => Burst());

        Assert.Equal(
            string.Concat(Enumerable.Range(0, 40).Select(index => "甲" + index)),
            Spoken(updates, "message-1"));
        Assert.Equal(
            string.Concat(Enumerable.Range(0, 10).Select(index => "乙" + index)),
            Spoken(updates, "message-2"));
        Assert.Equal(
            "想一想再想",
            string.Concat(updates.OfType<GenerationUpdate.Reasoning>().Select(thinking => thinking.Delta)));
        Assert.True(updates.Count < 56, $"连成一串的增量没有合并：{updates.Count} 条");
        Assert.Equal(
            ["思考", "正文:message-1", "工具", "正文:message-2", "用量", "完成"],
            Collapsed(updates));
    }

    [Fact]
    public async Task TheProducerRunsOffTheConsumersThreadWhenTheConsumerSitsOnTheUiThread()
    {
        int consumer = -1;
        List<int> produced = [];

        await UIThread.RunAsync(async () =>
        {
            consumer = Environment.CurrentManagedThreadId;

            await foreach (GenerationUpdate update in AgentStream.Pumped(_ => Recorded(produced), Token))
            {
                Assert.Equal(consumer, Environment.CurrentManagedThreadId);
            }
        });

        Assert.Equal(3, produced.Count);
        Assert.DoesNotContain(consumer, produced);
    }

    [Fact]
    public async Task AConsumerThatStopsAfterTheFirstUpdateLeavesTheProducerWhereItWas()
    {
        int pulled = 0;

        IAsyncEnumerator<GenerationUpdate> updates = AgentStream.Pumped(_ => Counted(() => pulled++), Token)
            .GetAsyncEnumerator(Token);

        try
        {
            Assert.True(await updates.MoveNextAsync());
            Assert.IsType<GenerationUpdate.Domain>(updates.Current);
        }
        finally
        {
            await updates.DisposeAsync();
        }

        Assert.Equal(1, pulled);
    }

    [Fact]
    public async Task StoppingWhileTheProducerIsWaitingCancelsItAndWaitsForItToLeave()
    {
        TaskCompletionSource left = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> seen = [];

        await foreach (GenerationUpdate update in AgentStream.Pumped(stop => Hanging(left, stop), Token))
        {
            seen.Add(((GenerationUpdate.Text)update).Delta);

            if (string.Concat(seen) == "甲乙")
            {
                break;
            }
        }

        Assert.True(left.Task.IsCompleted, "停下之后生产端还没有退出");
        Assert.Equal("甲乙", string.Concat(seen));
    }

    [Fact]
    public async Task AFailureAfterHeldDeltasStillDeliversThemFirst()
    {
        List<GenerationUpdate> updates = [];

        InvalidOperationException failure = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (GenerationUpdate update in AgentStream.Pumped(_ => Failing(), Token))
            {
                updates.Add(update);
            }
        });

        Assert.Equal("中转断开了", failure.Message);
        Assert.Equal("甲乙丙丁", Spoken(updates, "message-1"));
    }

    [Fact]
    public async Task CancellingTheConsumersTokenReachesTheProducerAndItsClosingUpdateStillArrives()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in AgentStream.Pumped(Closing, stop.Token))
        {
            updates.Add(update);

            if (update is GenerationUpdate.Domain)
            {
                await stop.CancelAsync();
            }
        }

        Assert.IsType<GenerationUpdate.Domain>(updates[0]);
        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public void OnlyDisplayDeltasAreMerged()
    {
        Assert.True(AgentStream.Mergeable(new GenerationUpdate.Text("甲") { MessageId = "message-1" }));
        Assert.True(AgentStream.Mergeable(new GenerationUpdate.Reasoning("甲") { MessageId = "message-1" }));
        Assert.True(AgentStream.Mergeable(new GenerationUpdate.Working("Sample", "call-1", "甲")));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Text("甲")));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Text(string.Empty) { MessageId = "message-1" }));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Tool("call-1", "Sample", string.Empty)));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Approval("call-1", "Sample", string.Empty)));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Thought(3)));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Waiting(5, 300)));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Usage(1, 2, 3)));
        Assert.False(AgentStream.Mergeable(new GenerationUpdate.Completion(false, string.Empty)));
    }

    private static async Task<List<GenerationUpdate>> Collect(Func<CancellationToken, IAsyncEnumerable<GenerationUpdate>> source)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in AgentStream.Pumped(source, Token))
        {
            updates.Add(update);
        }

        return updates;
    }

    private static string Spoken(IEnumerable<GenerationUpdate> updates, string messageId)
    {
        return string.Concat(updates
            .OfType<GenerationUpdate.Text>()
            .Where(text => text.MessageId == messageId)
            .Select(text => text.Delta));
    }

    private static List<string> Collapsed(IEnumerable<GenerationUpdate> updates)
    {
        List<string> kinds = [];

        foreach (GenerationUpdate update in updates)
        {
            string kind = update switch
            {
                GenerationUpdate.Text text => "正文:" + text.MessageId,
                GenerationUpdate.Reasoning => "思考",
                GenerationUpdate.Tool => "工具",
                GenerationUpdate.Usage => "用量",
                GenerationUpdate.Completion => "完成",
                _ => update.GetType().Name
            };

            if (kinds.Count == 0 || kinds[^1] != kind)
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }

    private static async IAsyncEnumerable<GenerationUpdate> Burst()
    {
        await Task.Yield();

        yield return new GenerationUpdate.Reasoning("想一想") { MessageId = "message-1" };
        yield return new GenerationUpdate.Reasoning("再想") { MessageId = "message-1" };

        for (int index = 0; index < 40; index++)
        {
            yield return new GenerationUpdate.Text("甲" + index) { MessageId = "message-1" };
        }

        yield return new GenerationUpdate.Tool("call-1", "Sample", "查一下");

        for (int index = 0; index < 10; index++)
        {
            yield return new GenerationUpdate.Text("乙" + index) { MessageId = "message-2" };
        }

        yield return new GenerationUpdate.Usage(10, 20, 100);
        yield return new GenerationUpdate.Completion(false, string.Empty);
    }

    private static async IAsyncEnumerable<GenerationUpdate> Recorded(List<int> produced)
    {
        for (int index = 0; index < 3; index++)
        {
            await Task.Yield();

            produced.Add(Environment.CurrentManagedThreadId);

            yield return new GenerationUpdate.Domain("Sample", []);
        }
    }

    private static async IAsyncEnumerable<GenerationUpdate> Counted(Action pulled)
    {
        for (int index = 0; index < 3; index++)
        {
            await Task.Yield();

            pulled();

            yield return new GenerationUpdate.Domain("Sample", []);
        }
    }

    private static async IAsyncEnumerable<GenerationUpdate> Hanging(
        TaskCompletionSource left,
        [EnumeratorCancellation] CancellationToken token)
    {
        try
        {
            yield return new GenerationUpdate.Text("甲") { MessageId = "message-1" };
            yield return new GenerationUpdate.Text("乙") { MessageId = "message-1" };

            await Task.Delay(Timeout.InfiniteTimeSpan, token);

            yield return new GenerationUpdate.Text("不该出来") { MessageId = "message-1" };
        }
        finally
        {
            left.TrySetResult();
        }
    }

    private static async IAsyncEnumerable<GenerationUpdate> Failing()
    {
        await Task.Yield();

        yield return new GenerationUpdate.Text("甲") { MessageId = "message-1" };
        yield return new GenerationUpdate.Text("乙") { MessageId = "message-1" };
        yield return new GenerationUpdate.Text("丙") { MessageId = "message-1" };
        yield return new GenerationUpdate.Text("丁") { MessageId = "message-1" };

        throw new InvalidOperationException("中转断开了");
    }

    private static async IAsyncEnumerable<GenerationUpdate> Closing([EnumeratorCancellation] CancellationToken token)
    {
        yield return new GenerationUpdate.Domain("Sample", []);

        bool cancelled = false;

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        yield return new GenerationUpdate.Completion(cancelled, string.Empty);
    }
}
