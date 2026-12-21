using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsUncountedTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task 对话后可直接压缩内容()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? chat, out _));
        Assert.True(factory.TryCreateFor(ModelPurpose.Polish, out IChatClient? summarizing, out _));

        using IChatClient held = chat;
        using IChatClient compacting = summarizing;

        ChatResponse answer = await held.GetResponseAsync("写一段", cancellationToken: Token);
        ChatResponse summary = await compacting.GetResponseAsync("压一压", cancellationToken: Token);

        Assert.Equal("好了", answer.Text);
        Assert.Equal("好了", summary.Text);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task 配置嵌入模型即可生成向量()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "openai",
            "text-embedding-3-large",
            kind: ModelKind.Embedding);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateEmbedding(
            new ModelReference { ProviderKey = "openai", ModelId = "text-embedding-3-large" },
            out IEmbeddingGenerator<string, Embedding<float>>? generator));

        using IEmbeddingGenerator<string, Embedding<float>> held = generator;
        GeneratedEmbeddings<Embedding<float>> result = await held.GenerateAsync(["向量检索"], cancellationToken: Token);

        Assert.Equal(2, Assert.Single(result).Vector.Length);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task 未进入创作流程也可连续调用配置的模型()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? chat, out _));

        using IChatClient held = chat;
        ChatResponse first = await held.GetResponseAsync("第一次", cancellationToken: Token);
        ChatResponse second = await held.GetResponseAsync("第二次", cancellationToken: Token);

        Assert.Equal("好了", first.Text);
        Assert.Equal("好了", second.Text);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task 主模型连接失败时切到备用模型()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-air",
            Kind = ModelKind.Chat,
            IsEnabled = true,
            Context = 200_000,
            MaxOutput = 8_192
        });

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
                Fallback = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-air" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        StumblingSource source = new();

        ModelClientFactory factory = new(
            fixture.Options,
            fixture.Resolver,
            new ModelSources([source], [source], [], []),
            fixture.Usage,
            fixture.Learning,
            fixture.Http,
            fixture.Protector,
            fixture.Failover,
            NullLoggerFactory.Instance,
            NullLogger<ModelClientFactory>.Instance,
            fixture.Clock);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? client, out _));

        using IChatClient held = client;

        ChatResponse answered = await held.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "写一段")],
            null,
            Token);

        Assert.NotNull(answered);
        Assert.True(source.Primary!.Calls > 0, "主模型没被调到");
        Assert.True(source.Fallback!.Calls > 0, "没有切到备用模型");
        Assert.Empty(fixture.Http.Requests);
    }

    private static ModelClientFactory Factory(ModelsFixture fixture)
    {
        CapturingSource source = new();

        return new ModelClientFactory(
            fixture.Options,
            fixture.Resolver,
            new ModelSources([source], [source], [], []),
            fixture.Usage,
            fixture.Learning,
            fixture.Http,
            fixture.Protector,
            fixture.Failover,
            NullLoggerFactory.Instance,
            NullLogger<ModelClientFactory>.Instance,
            fixture.Clock);
    }

    private sealed class StumblingSource : IChatClientSource, IEmbeddingSource
    {
        public string ProtocolKey => ModelProtocols.OpenAI;

        public ScriptedFailoverClient? Primary { get; private set; }

        public ScriptedFailoverClient? Fallback { get; private set; }

        public IChatClient CreateChat(ModelEndpoint endpoint, System.Net.Http.HttpClient client)
        {
            if (Primary is null)
            {
                Primary = new ScriptedFailoverClient("主");
                Primary.Fails(new System.Net.Http.HttpRequestException("主模型连不上"), 8);

                return Primary;
            }

            Fallback ??= new ScriptedFailoverClient("备").Answers(8);

            return Fallback;
        }

        public IEmbeddingGenerator<string, Embedding<float>> CreateEmbedding(
            ModelEndpoint endpoint,
            System.Net.Http.HttpClient client)
        {
            throw new NotSupportedException();
        }
    }

    private sealed class CapturingSource : IChatClientSource, IEmbeddingSource
    {
        public string ProtocolKey => ModelProtocols.OpenAI;

        public IChatClient CreateChat(ModelEndpoint endpoint, System.Net.Http.HttpClient client)
        {
            return new AnsweringClient();
        }

        public IEmbeddingGenerator<string, Embedding<float>> CreateEmbedding(
            ModelEndpoint endpoint,
            System.Net.Http.HttpClient client)
        {
            return new CountingGenerator();
        }
    }

    private sealed class AnsweringClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "好了")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();

            yield return new ChatResponseUpdate(ChatRole.Assistant, "好了");
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class CountingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                [.. values.Select(_ => new Embedding<float>(new float[] { 0.1f, 0.2f }))]));
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }
}
