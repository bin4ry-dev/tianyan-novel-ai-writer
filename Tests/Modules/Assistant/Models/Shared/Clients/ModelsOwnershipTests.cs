using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ModelsOwnershipTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailingToBuildTheFallbackReturnsTheAlreadyCreatedPrimary(bool picked)
    {
        using ModelsFixture fixture = new();
        await fixture.EnableProviderAsync("deepseek", "primary");
        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow { ProviderKey = "deepseek", Id = "fallback", Kind = ModelKind.Chat, IsEnabled = true, Context = 200000, MaxOutput = 8192 });
        options.Assignments = [new ModelAssignment
        {
            Purpose = ModelPurpose.Chat,
            Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "primary" },
            Fallback = new ModelReference { ProviderKey = "deepseek", ModelId = "fallback" }
        }];
        await fixture.Options.SaveAsync(options);
        Source source = new();
        ModelClientFactory factory = new(fixture.Options, fixture.Resolver, new ModelSources([source], [], [], []),
            fixture.Usage, fixture.Learning, fixture.Http, fixture.Protector, fixture.Failover,
            NullLoggerFactory.Instance, NullLogger<ModelClientFactory>.Instance, TimeProvider.System);
        Assert.Throws<InvalidOperationException>(() =>
        {
            if (picked)
            {
                factory.TryCreatePicked(ModelPurpose.Chat, options.Assignments[0].Primary, out _, out _);
            }
            else
            {
                factory.TryCreateFor(ModelPurpose.Chat, out _, out _);
            }
        });
        Assert.Equal(2, fixture.Http.StreamingCreated);
        Assert.Equal(2, fixture.Http.Disposed);
        Assert.Equal(1, source.Primary.Disposals);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public void AThrowingPrimaryDisposalDoesNotLeakTheFallback()
    {
        Client first = new() { ThrowOnDispose = true };
        Client second = new();
        using ModelsFixture fixture = new();
        PurposeFailoverChatClient combined = new(ModelPurpose.Chat, first, second, fixture.Failover);
        Assert.Throws<InvalidOperationException>(combined.Dispose);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
        combined.Dispose();
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
    }

    [Fact]
    public async Task CancellingAProbeWaiterDoesNotDisposeTheStillRunningSharedProbe()
    {
        using ModelsFixture fixture = new();
        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        ModelClientFactory factory = ModelsFactoryTests.Factory(fixture);
        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? client, out _));
        using IChatClient owned = client;
        fixture.Http.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Http.Body = "{\"id\":\"probe\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"deepseek-v4-pro\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"完整答复\"},\"finish_reason\":\"stop\"}]}";
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ChatResponse> pending = client.GetResponseAsync([new ChatMessage(ChatRole.User, "测试")],
            new ChatOptions { Tools = [AIFunctionFactory.Create(() => "完成", "test_tool")] }, stop.Token);
        await fixture.Http.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        client.Dispose();
        Task drained = factory.DrainAsync(Token);

        try
        {
            Assert.False(drained.IsCompleted);
            Assert.Equal(0, fixture.Http.Disposed);
        }
        finally
        {
            fixture.Http.Gate.TrySetResult();
        }

        await drained.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(fixture.Http.StreamingCreated, fixture.Http.Disposed);
        Assert.Single(fixture.Http.Requests);
    }

    [Fact]
    public async Task ADisposalFailureAfterADetachedProbeIsLoggedInsteadOfFaultingAnUnobservedTask()
    {
        using ModelsFixture fixture = new();
        ToolProbes probes = new();
        RecordingLogger<ToolEmulationChatClient> log = new();
        Client inner = new() { ThrowOnDispose = true, Reply = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using ToolEmulationChatClient client = new(inner, fixture.Learning,
            ModelLearningScope.Legacy("test", "model"), probes, false, log);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task<ChatResponse> pending = client.GetResponseAsync([new ChatMessage(ChatRole.User, "测试")],
            new ChatOptions { Tools = [AIFunctionFactory.Create(() => "完成", "test_tool")] }, stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        client.Dispose();
        inner.Reply.TrySetResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "完整回复")));
        await probes.DrainAsync(Token).WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.Equal(1, inner.Disposals);
        Assert.Contains(log.Messages, message => message.Contains("释放失败", StringComparison.Ordinal));
    }

    private sealed class Source : IChatClientSource
    {
        public Client Primary { get; } = new();

        public string ProtocolKey => ModelProtocols.OpenAI;

        public IChatClient CreateChat(ModelEndpoint endpoint, System.Net.Http.HttpClient http)
        {
            if (endpoint.ModelId == "fallback")
            {
                throw new InvalidOperationException("备选构建失败");
            }

            return Primary;
        }
    }

    private sealed class Client : IChatClient
    {
        public int Disposals { get; private set; }

        public bool ThrowOnDispose { get; init; }

        public TaskCompletionSource<ChatResponse>? Reply { get; init; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => Reply?.Task ?? throw new InvalidOperationException("本用例不允许调用模型");

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("本用例不允许调用模型");

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
            Disposals++;

            if (ThrowOnDispose)
            {
                throw new InvalidOperationException("主客户端处置失败");
            }
        }
    }
}
