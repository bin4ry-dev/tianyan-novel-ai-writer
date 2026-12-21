using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ModelsConcurrencyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportSharedLimiterSerialRequestOverhead()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("模型共享限流");
        ModelConcurrency limits = new();
        Calls isolatedCalls = new();
        Calls sharedCalls = new();
        using IChatClient isolated = new ConcurrencyChatClient(new Client(isolatedCalls), 1);
        using IChatClient shared = limits.Wrap(new Client(sharedCalls), "厂商", "地址", 1);

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            foreach (var pair in new[] { (Name: "B15 独立限流串行", Client: isolated), (Name: "B15 共享限流串行", Client: shared) })
            {
                int count = await report.MeasureAsync(pair.Name, async () =>
                {
                    int completed = 0;

                    for (int index = 0; index < 1000; index++)
                    {
                        ChatResponse reply = await pair.Client.GetResponseAsync([], cancellationToken: Token);

                        if (reply.Text == "完成")
                        {
                            completed++;
                        }
                    }

                    return completed;
                });
                Assert.Equal(1000, count);
            }
        }

        Assert.Equal(isolatedCalls.Entered, sharedCalls.Entered);
        report.Output("调用次数", sharedCalls.Entered.ToString());
        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task IndependentClientsAtOneEndpointShareTheSameLimitAndReturnItAfterStreaming()
    {
        ModelConcurrency limits = new();
        Calls calls = new();
        using IChatClient first = limits.Wrap(new Client(calls), "厂商", "https://example.test", 1);
        using IChatClient second = limits.Wrap(new Client(calls), "厂商", "https://example.test", 1);
        await using IAsyncEnumerator<ChatResponseUpdate> stream = first.GetStreamingResponseAsync([], cancellationToken: Token).GetAsyncEnumerator(Token);
        Assert.True(await stream.MoveNextAsync());
        Task<ChatResponse> pending = second.GetResponseAsync([], cancellationToken: Token);
        Assert.False(pending.IsCompleted);
        Assert.Equal(1, calls.Entered);
        await stream.DisposeAsync();
        await pending.WaitAsync(TimeSpan.FromSeconds(3), Token);
        Assert.Equal(1, calls.Maximum);
        Assert.Equal(2, calls.Entered);
    }

    [Fact]
    public async Task DisposingOneClientCannotCloseTheLimiterOfAnotherAndQueuedCancellationDoesNotSend()
    {
        ModelConcurrency limits = new();
        Calls calls = new();
        using IChatClient first = limits.Wrap(new Client(calls), "厂商", "地址", 1);
        using IChatClient second = limits.Wrap(new Client(calls), "厂商", "地址", 1);
        await using IAsyncEnumerator<ChatResponseUpdate> stream = first.GetStreamingResponseAsync([], cancellationToken: Token).GetAsyncEnumerator(Token);
        Assert.True(await stream.MoveNextAsync());
        using CancellationTokenSource stop = new();
        Task<ChatResponse> pending = second.GetResponseAsync([], cancellationToken: stop.Token);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(1, calls.Entered);
        first.Dispose();
        await stream.DisposeAsync();
        await second.GetResponseAsync([], cancellationToken: Token);
        Assert.Equal(2, calls.Entered);
    }

    [Fact]
    public async Task ToolExecutionCanUseTheSameEndpointAtLimitOneAfterTheOuterNetworkCallEnds()
    {
        ModelConcurrency limits = new();
        Calls calls = new();
        using IChatClient child = limits.Wrap(new Client(calls), "厂商", "地址", 1);
        using IChatClient parent = new ChatClientBuilder(limits.Wrap(new ToolClient(), "厂商", "地址", 1))
            .UseFunctionInvocation().Build();
        AIFunction tool = AIFunctionFactory.Create(async (CancellationToken token) =>
        {
            ChatResponse response = await child.GetResponseAsync([], cancellationToken: token);
            return response.Text;
        }, "child");
        ChatResponse result = await parent.GetResponseAsync([new ChatMessage(ChatRole.User, "调用子请求")],
            new ChatOptions { Tools = [tool] }, Token).WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal("完成", result.Text);
        Assert.Equal(1, calls.Entered);
    }

    [Fact]
    public async Task SeparateEndpointsAndChangedLimitsHaveIndependentGenerations()
    {
        ModelConcurrency limits = new();
        Calls calls = new();
        using IChatClient first = limits.Wrap(new Client(calls), "厂商", "旧地址", 1);
        using IChatClient second = limits.Wrap(new Client(calls), "厂商", "新地址", 1);
        using IChatClient changed = limits.Wrap(new Client(calls), "厂商", "旧地址", 2);
        await using var held = first.GetStreamingResponseAsync([], cancellationToken: Token).GetAsyncEnumerator(Token);
        Assert.True(await held.MoveNextAsync());
        await second.GetResponseAsync([], cancellationToken: Token).WaitAsync(TimeSpan.FromSeconds(3), Token);
        await changed.GetResponseAsync([], cancellationToken: Token).WaitAsync(TimeSpan.FromSeconds(3), Token);
        Assert.Equal(3, calls.Entered);
    }

    private sealed class Calls
    {
        public int Active;
        public int Maximum;
        public int Entered;

        public void Enter()
        {
            Entered++;
            Maximum = Math.Max(Maximum, ++Active);
        }
    }

    private sealed class Client(Calls calls) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            calls.Enter();
            calls.Active--;

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "完成")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            calls.Enter();

            try
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "完整内容");
                await Task.Yield();
            }
            finally
            {
                calls.Active--;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ToolClient : IChatClient
    {
        private int _calls;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            ChatMessage message = _calls++ == 0
                ? new(ChatRole.Assistant, [new FunctionCallContent("call-1", "child")])
                : new(ChatRole.Assistant, "完成");
            return Task.FromResult(new ChatResponse(message));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
