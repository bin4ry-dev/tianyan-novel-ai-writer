using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Secrets;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsFactoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SeparatelyBuiltClientsActuallyShareTheConfiguredEndpointLimit()
    {
        using ModelsFixture fixture = new();
        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].ConcurrencyLimit = 1;
        await fixture.Options.SaveAsync(options);
        ModelClientFactory factory = Factory(fixture);
        ModelReference reference = new() { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" };
        Assert.True(factory.TryCreate(reference, out var first, out _));
        Assert.True(factory.TryCreate(reference, out var second, out _));
        using IChatClient one = first;
        using IChatClient two = second;
        fixture.Http.Body = "{\"id\":\"test\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"deepseek-v4-pro\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"完整回复\"},\"finish_reason\":\"stop\"}]}";
        fixture.Http.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<ChatResponse> a = one.GetResponseAsync([new ChatMessage(ChatRole.User, "一")], cancellationToken: Token);
        await fixture.Http.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Task<ChatResponse> b = two.GetResponseAsync([new ChatMessage(ChatRole.User, "二")], cancellationToken: Token);
        Assert.Single(fixture.Http.Requests);
        fixture.Http.Gate.TrySetResult();
        ChatResponse[] replies = await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.All(replies, reply => Assert.Equal("完整回复", reply.Text));
        Assert.Equal(2, fixture.Http.Requests.Count);
        Assert.Equal(2, Assert.Single(await fixture.Usage.ReadAsync(Token)).Calls);
    }

    [Fact]
    public async Task DisposingAChatClientAlsoReturnsItsHttpLeaseEvenWhenTheSdkDoesNotOwnIt()
    {
        using ModelsFixture fixture = new();
        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        ModelClientFactory factory = Factory(fixture);
        Assert.True(factory.TryCreate(new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }, out var client, out _));
        Assert.Equal(0, fixture.Http.Disposed);
        client.Dispose();
        Assert.Equal(fixture.Http.StreamingCreated, fixture.Http.Disposed);
    }

    [Fact]
    public async Task HistoryAvailabilityUsesTheSameAssignmentRulesWithoutCreatingNetworkClients()
    {
        using ModelsFixture fixture = new();
        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.CanCreateFor(ModelPurpose.Chat));
        Assert.True(factory.CanCreateFor(ModelPurpose.Structured));
        Assert.True(factory.CanCreateFor(ModelPurpose.Polish));
        Assert.False(factory.CanCreateFor(ModelPurpose.Image));
        Assert.Equal(0, fixture.Http.StreamingCreated);
        Assert.Empty(fixture.Http.Requests);

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].IsEnabled = false;
        await fixture.Options.SaveAsync(options);

        Assert.False(factory.CanCreateFor(ModelPurpose.Chat));
        Assert.Equal(0, fixture.Http.StreamingCreated);
    }

    [Fact]
    public async Task TheClientAlwaysComesOutOfTheNetworkPipeline()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient held = client;

        Assert.Equal(1, fixture.Http.StreamingCreated);
    }

    [Fact]
    public async Task ADisabledProviderNeverProducesAClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].IsEnabled = false;

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.False(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));
        Assert.Null(client);
    }

    [Fact]
    public async Task AnInvalidEndpointAddressCannotBuildAModelClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "deepseek",
            "deepseek-v4-pro",
            baseUrl: "opencode.ai/inference");

        ModelClientFactory factory = Factory(fixture);

        Assert.False(factory.TryBuildEndpoint("deepseek", "deepseek-v4-pro", out ModelEndpoint? endpoint));
        Assert.False(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out ModelProfile? profile));
        Assert.Null(endpoint);
        Assert.Null(client);
        Assert.Null(profile);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task AnInvalidCustomHeaderCannotBuildAModelClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].Headers = [new ProtocolHeader("X-Test", "value\0suffix")];
        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.False(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out ModelProfile? profile));
        Assert.Null(client);
        Assert.Null(profile);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task ARetiredModelIsRejectedByDirectAndEndpointFactoryEntrances()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Models[0].IsRetired = true;
        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);
        ModelReference reference = new()
        {
            ProviderKey = "deepseek",
            ModelId = "deepseek-v4-pro"
        };

        Assert.False(factory.TryCreate(reference, out IChatClient? client, out ModelProfile? profile));
        Assert.False(factory.TryBuildEndpoint("deepseek", "deepseek-v4-pro", out ModelEndpoint? endpoint));
        Assert.Null(client);
        Assert.Null(profile);
        Assert.Null(endpoint);
        Assert.Equal(0, fixture.Http.StreamingCreated);
    }

    [Fact]
    public async Task AModelThatIsNotEnabledNeverProducesAClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelClientFactory factory = Factory(fixture);

        Assert.False(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out _,
            out _));
    }

    [Fact]
    public async Task ThePurposeChainFallsBackAndSaysSoInTheLog()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "不存在的模型" },
                Fallback = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? client, out ModelProfile? profile));

        Assert.NotNull(profile);

        using IChatClient held = client;

        Assert.Contains(log.Messages, message => message.Contains("备选", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 仅配置模型服务即可完成对话且首选模型保持可用()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current with { };

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
                Fallback = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        fixture.Http.Body = "{\"id\":\"test\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"deepseek-v4-pro\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"写好了\"},\"finish_reason\":\"stop\"}]}";

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? client, out _));

        using IChatClient held = client;
        ChatResponse response = await held.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.Equal("写好了", response.Text);
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        Assert.NotEmpty(fixture.Http.Requests);
        Assert.All(fixture.Http.Requests, request => Assert.Equal("api.deepseek.com", request.RequestUri!.Host));
    }

    [Fact]
    public async Task TheStructuredSlotRefusesAModelThatCannotReturnJsonSchema()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("openai", "gpt-4");

        ModelsOptions options = fixture.Options.Current;

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Structured,
                Primary = new ModelReference { ProviderKey = "openai", ModelId = "gpt-4" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.False(factory.CanCreateFor(ModelPurpose.Structured));
        Assert.Equal(0, fixture.Http.StreamingCreated);
        Assert.False(factory.TryCreateFor(ModelPurpose.Structured, out IChatClient? refused, out ModelProfile? none));
        Assert.Equal(fixture.Http.StreamingCreated, fixture.Http.Disposed);

        Assert.Null(refused);
        Assert.Null(none);
        Assert.Contains(log.Messages, message => message.Contains("结构化输出", StringComparison.Ordinal));

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "openai", ModelId = "gpt-4" },
            out IChatClient? direct,
            out ModelProfile? profile));

        using IChatClient held = direct;

        Assert.False(profile!.Structured);
    }

    [Fact]
    public async Task TheStructuredSlotHandsOutTheSameProfileEveryTime()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Structured,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Structured, out IChatClient? first, out ModelProfile? left));
        Assert.True(factory.TryCreateFor(ModelPurpose.Structured, out IChatClient? second, out ModelProfile? right));

        using IChatClient firstHeld = first;
        using IChatClient secondHeld = second;

        Assert.True(left!.Structured);
        Assert.Equal(left, right);
    }

    [Fact]
    public async Task AnEmptyStructuredSlotBorrowsTheChatModel()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Structured, out IChatClient? client, out ModelProfile? profile));

        using IChatClient held = client;

        Assert.Equal("deepseek-v4-pro", profile!.Id);
        Assert.True(profile.Structured);
    }

    [Fact]
    public async Task AnEmptyChatSlotResolvesToTheFirstEnabledModelsAndPolishFollows()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-first");

        ModelsOptions options = fixture.Options.Current;

        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-second",
            Kind = ModelKind.Chat,
            IsEnabled = true,
            Context = 200_000,
            MaxOutput = 8_192
        });

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? chat, out ModelProfile? chatProfile));
        Assert.True(factory.TryCreateFor(ModelPurpose.Polish, out IChatClient? polish, out ModelProfile? polishProfile));

        using IChatClient chatHeld = chat;
        using IChatClient polishHeld = polish;

        Assert.Equal("deepseek-first", chatProfile!.Id);
        Assert.Equal("deepseek-first", polishProfile!.Id);
    }

    [Fact]
    public async Task AStructuredSlotWithItsOwnModelIgnoresTheChatModel()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-chat-only",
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
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-chat-only" }
            },
            new ModelAssignment
            {
                Purpose = ModelPurpose.Structured,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Structured, out IChatClient? client, out ModelProfile? profile));

        using IChatClient held = client;

        Assert.Equal("deepseek-v4-pro", profile!.Id);
    }

    [Fact]
    public async Task TheKeyNeverReachesTheLogOrTheStoredFile()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        factory.TryCreate(new ModelReference { ProviderKey = "deepseek", ModelId = "缺席的模型" }, out _, out _);

        string stored = await File.ReadAllTextAsync(fixture.Options.FilePath, Token);

        Assert.DoesNotContain(ModelsFixture.KnownKey, stored, StringComparison.Ordinal);
        Assert.All(log.Messages, message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
        Assert.All(fixture.ProtectorLog.Messages, message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheProbeSendsTheKeyAsABearerHeaderAndReadsTheStatus()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.Unauthorized;

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Unauthorized, result.Outcome);
        Assert.Equal(401, result.StatusCode);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://api.example.com/v1/models", request.RequestUri?.ToString());
        Assert.True(request.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task ASuccessfulProbeReportsHowManyModelsTheEndpointLists()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"a\"},{\"id\":\"b\"}]}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Reachable, result.Outcome);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public async Task AnEndpointThatAnswersWithoutAModelCatalogIsAProtocolMismatch()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"choices\":[]}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.Anthropic, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Mismatch, result.Outcome);
        Assert.Equal(0, result.Count);
        Assert.NotEmpty(fixture.ProbeLog.Messages);
    }

    [Fact]
    public async Task TheProbeSpeaksTheProtocolItWasHandedNotAlwaysOpenAI()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.Anthropic, ModelsFixture.KnownKey),
            CancellationToken.None);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/v1/models", request.RequestUri?.ToString());
        Assert.True(request.Headers.Contains("x-api-key"));
        Assert.False(request.Headers.Contains("Authorization"));
    }

    [Fact]
    public async Task AnUnknownProtocolIsRefusedBeforeAnyRequestGoesOut()
    {
        using ModelsFixture fixture = new();

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://api.example.com/v1", "还没实现的协议", string.Empty),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.NotFound, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task AnUnreachableEndpointIsAWarningNotAThrow()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Throws = true;

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, string.Empty),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Unreachable, result.Outcome);
        Assert.NotEmpty(fixture.ProbeLog.Messages);
    }

    [Fact]
    public async Task TestingOneModelReallySendsAChatRequestToTheEndpoint()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"choices\":[{\"message\":{\"content\":\"pong\"}}]}";

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "deepseek-v4-pro",
            CancellationToken.None);

        Assert.True(result.Succeeded);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://api.example.com/v1/chat/completions", request.RequestUri?.ToString());
    }

    [Fact]
    public async Task ARefusedModelTestCarriesTheEndpointsOwnWordsWithTheKeyMaskedOut()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.BadRequest;
        fixture.Http.Body = "{\"error\":{\"message\":\"model not found for key " + ModelsFixture.KnownKey + "\"}}";

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "not-a-model",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Refused, result.Outcome);
        Assert.Contains("model not found", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(ModelsFixture.KnownKey, result.Detail, StringComparison.Ordinal);
        Assert.All(
            fixture.ProbeLog.Messages,
            message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARateLimitedEndpointIsCalledOutSeparatelyFromAFlatRefusal()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.TooManyRequests;

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "deepseek-v4-pro",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Throttled, result.Outcome);
        Assert.Equal(429, result.StatusCode);
    }

    [Fact]
    public async Task AGatewayChallengePageIsCalledOutAsABlockNotAKeyRejection()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.Forbidden;
        fixture.Http.Body = "<!DOCTYPE html><html><head><title>Just a moment...</title></head></html>";

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "gpt-6-luna",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Blocked, result.Outcome);
        Assert.Equal(403, result.StatusCode);
        Assert.Empty(result.Detail);
    }

    [Fact]
    public async Task AModelTestWithoutAModelIdNeverLeavesTheMachine()
    {
        using ModelsFixture fixture = new();

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://api.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "   ",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.NotFound, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task EveryProtocolInTheTableReallyBuildsAChatClient()
    {
        foreach (ModelProtocol protocol in ModelProtocols.All)
        {
            using ModelsFixture fixture = new();

            await fixture.EnableProviderAsync(
                ModelsFixture.CustomKey,
                "a-model",
                protocol.Key,
                "https://relay.example.com/v1");

            ModelClientFactory factory = Factory(fixture);

            Assert.True(
                factory.TryCreate(
                    new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "a-model" },
                    out IChatClient? client,
                    out _),
                protocol.Key);

            using IChatClient built = client;

            Assert.Equal(1, fixture.Http.StreamingCreated);
        }
    }

    [Fact]
    public void TheGeminiAddressKeepsItsApiVersionOutOfTheBaseUrl()
    {
        Assert.Equal(
            ("https://generativelanguage.googleapis.com", "v1beta"),
            GeminiChatSource.Split("https://generativelanguage.googleapis.com/v1beta/"));

        Assert.Equal(
            ("https://relay.example.com/gemini", "v1"),
            GeminiChatSource.Split("https://relay.example.com/gemini/v1"));

        Assert.Equal(
            ("https://generativelanguage.googleapis.com", string.Empty),
            GeminiChatSource.Split("https://generativelanguage.googleapis.com"));

        Assert.Equal(
            ("https://relay.example.com/gateway", string.Empty),
            GeminiChatSource.Split("https://relay.example.com/gateway"));
    }

    [Fact]
    public async Task AnEmbeddingModelComesOutOfThePlainPipelineNotTheStreamingOne()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "openai",
            "text-embedding-3-small",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Embedding);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateEmbedding(
            new ModelReference { ProviderKey = "openai", ModelId = "text-embedding-3-small" },
            out IEmbeddingGenerator<string, Embedding<float>>? generator));

        using IEmbeddingGenerator<string, Embedding<float>> built = generator;

        Assert.Equal(1, fixture.Http.PlainCreated);
        Assert.Equal(0, fixture.Http.StreamingCreated);
    }

    [Fact]
    public async Task AProtocolThatHasNoEmbeddingsSaysSoInsteadOfThrowing()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Embedding);

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.False(factory.TryCreateEmbedding(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IEmbeddingGenerator<string, Embedding<float>>? generator));

        Assert.Null(generator);
        Assert.Empty(fixture.Http.Requests);
        Assert.Contains(log.Messages, message => message.Contains("嵌入", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheClientCarriesTheModelIdEvenWhenTheCallerSendsNoOptions()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        CapturingSource source = new();

        ModelClientFactory factory = new(
            fixture.Options,
            fixture.Resolver,
            new ModelSources([source], [], [], []),
            fixture.Usage,
            fixture.Learning,
            fixture.Http,
            fixture.Protector,
            fixture.Failover,
            NullLoggerFactory.Instance,
            new RecordingLogger<ModelClientFactory>(),
            TimeProvider.System);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("ping", cancellationToken: Token);

        Assert.Equal("deepseek-v4-pro", source.Built.Options?.ModelId);
    }

    [Fact]
    public async Task AStreamedCallCountsItsTokensWithoutHoardingEveryUpdate()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        CapturingSource source = new();

        for (int index = 0; index < 500; index++)
        {
            source.Built.Updates.Add(new ChatResponseUpdate(ChatRole.Assistant, "字"));
        }

        source.Built.Updates.Add(new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            Contents = [new UsageContent(new UsageDetails { InputTokenCount = 11, OutputTokenCount = 7 })]
        });

        ModelClientFactory factory = new(
            fixture.Options,
            fixture.Resolver,
            new ModelSources([source], [], [], []),
            fixture.Usage,
            fixture.Learning,
            fixture.Http,
            fixture.Protector,
            fixture.Failover,
            NullLoggerFactory.Instance,
            new RecordingLogger<ModelClientFactory>(),
            TimeProvider.System);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        int seen = 0;

        await foreach (ChatResponseUpdate update in built.GetStreamingResponseAsync("ping", cancellationToken: Token))
        {
            seen++;
        }

        UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(CancellationToken.None));

        Assert.Equal(501, seen);
        Assert.Equal(1, row.Calls);
        Assert.Equal(0, row.Failures);
        Assert.Equal(11, row.InputTokens);
        Assert.Equal(7, row.OutputTokens);
    }

    [Fact]
    public async Task EveryProtocolCanFinishARequestAgainstAFakeEndpoint()
    {
        (string Protocol, string Body)[] cases =
        [
            (ModelProtocols.OpenAI, """
             {"id":"1","object":"chat.completion","created":1,"model":"a-model",
              "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}],
              "usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
             """),
            (ModelProtocols.Responses, """
             {"id":"resp_1","object":"response","created_at":1,"status":"completed","model":"a-model",
              "output":[{"type":"message","id":"msg_1","status":"completed","role":"assistant",
                         "content":[{"type":"output_text","text":"pong","annotations":[]}]}],
              "parallel_tool_calls":false,"tool_choice":"auto","tools":[],
              "usage":{"input_tokens":1,"output_tokens":1,"total_tokens":2}}
             """),
            (ModelProtocols.Anthropic, """
             {"id":"msg_1","type":"message","role":"assistant","model":"a-model",
              "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
              "usage":{"input_tokens":1,"output_tokens":1}}
             """),
            (ModelProtocols.Gemini, """
             {"candidates":[{"content":{"parts":[{"text":"pong"}],"role":"model"},"finishReason":"STOP"}],
              "usageMetadata":{"promptTokenCount":1,"candidatesTokenCount":1,"totalTokenCount":2}}
             """)
        ];

        foreach ((string protocol, string body) in cases)
        {
            using ModelsFixture fixture = new();

            fixture.Http.Body = body;

            await fixture.EnableProviderAsync(
                ModelsFixture.CustomKey,
                "a-model",
                protocol,
                "https://relay.example.com/v1");

            ModelClientFactory factory = Factory(fixture);

            Assert.True(
                factory.TryCreate(
                    new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "a-model" },
                    out IChatClient? client,
                    out _),
                protocol);

            using IChatClient built = client;

            ChatResponse response = await built.GetResponseAsync("ping", cancellationToken: Token);

            Assert.Contains("pong", response.Text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OneAutoRelayRoutesClaudeToAnthropicAndGptToResponsesOnTheSameAddress()
    {
        using ModelsFixture fixture = new();

        fixture.Protector.TryProtect(ModelsFixture.KnownKey, out string cipher);

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow
                {
                    Key = ModelsFixture.CustomKey,
                    ProtocolKey = ModelProtocols.Auto,
                    BaseUrl = "https://relay.example.com/v1",
                    KeyCipher = cipher,
                    IsEnabled = true
                }
            ],
            Models =
            [
                new ModelRow { ProviderKey = ModelsFixture.CustomKey, Id = "claude-opus-4-8", Kind = ModelKind.Chat, IsEnabled = true },
                new ModelRow { ProviderKey = ModelsFixture.CustomKey, Id = "gpt-5.6", Kind = ModelKind.Chat, IsEnabled = true }
            ]
        });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryBuildEndpoint(ModelsFixture.CustomKey, "claude-opus-4-8", out ModelEndpoint? claude));
        Assert.True(factory.TryBuildEndpoint(ModelsFixture.CustomKey, "gpt-5.6", out ModelEndpoint? gpt));

        Assert.Equal(ModelProtocols.Anthropic, claude.ProtocolKey);
        Assert.Equal("https://relay.example.com", claude.BaseUrl);

        Assert.Equal(ModelProtocols.Responses, gpt.ProtocolKey);
        Assert.Equal("https://relay.example.com/v1", gpt.BaseUrl);
    }

    [Fact]
    public async Task AnOpenAiModelOnAnAutoRelayFallsBackToChatWhenResponsesIsMissing()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.NotFound, "{\"error\":{\"message\":\"no such endpoint\"}}"));
        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.OK, """
             {"id":"1","object":"chat.completion","created":1,"model":"gpt-5.6",
              "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
             """));

        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            "gpt-5.6",
            ModelProtocols.Auto,
            "https://relay.example.com/v1");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "gpt-5.6" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        ChatResponse response = await built.GetResponseAsync("ping", cancellationToken: Token);

        Assert.Contains("pong", response.Text, StringComparison.Ordinal);
        Assert.Equal(2, fixture.Http.Requests.Count);
        Assert.EndsWith("/responses", fixture.Http.Requests[0].RequestUri?.AbsolutePath ?? string.Empty, StringComparison.Ordinal);
        Assert.EndsWith("/chat/completions", fixture.Http.Requests[1].RequestUri?.AbsolutePath ?? string.Empty, StringComparison.Ordinal);
        Assert.True(fixture.Learning.Find(ModelsFixture.CustomKey, "gpt-5.6").ResponsesRejected);
    }

    [Fact]
    public async Task OnceResponsesIsRejectedTheModelResolvesStraightToChat()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            "gpt-5.6",
            ModelProtocols.Auto,
            "https://relay.example.com/v1");

        await fixture.Learning.LearnAsync(
            ModelLearningScope.Legacy(ModelsFixture.CustomKey, "gpt-5.6"),
            RejectedCapability.Responses);

        fixture.Http.Body = """
         {"id":"1","object":"chat.completion","created":1,"model":"gpt-5.6",
          "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
         """;

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "gpt-5.6" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("ping", cancellationToken: Token);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.EndsWith("/chat/completions", request.RequestUri?.AbsolutePath ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelKeepsItsGatewayDeclaredProtocolEvenWhenTheIdCannotBeGuessed()
    {
        using ModelsFixture fixture = new();

        fixture.Protector.TryProtect(ModelsFixture.KnownKey, out string cipher);

        await fixture.Options.SaveAsync(new ModelsOptions
        {
            Providers =
            [
                new ProviderRow
                {
                    Key = ModelsFixture.CustomKey,
                    ProtocolKey = ModelProtocols.Auto,
                    BaseUrl = "https://relay.example.com/v1",
                    KeyCipher = cipher,
                    IsEnabled = true
                }
            ],
            Models =
            [
                new ModelRow
                {
                    ProviderKey = ModelsFixture.CustomKey,
                    Id = "mystery-1",
                    Kind = ModelKind.Chat,
                    ProtocolKey = ModelProtocols.Anthropic,
                    IsEnabled = true
                }
            ]
        });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryBuildEndpoint(ModelsFixture.CustomKey, "mystery-1", out ModelEndpoint? endpoint));

        Assert.Equal(ModelProtocols.Anthropic, endpoint.ProtocolKey);
        Assert.Equal("https://relay.example.com", endpoint.BaseUrl);
    }

    [Fact]
    public async Task AnImageModelGetsItsOwnClientOnTheProtocolsThatServeImages()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "openai",
            "gpt-image-1",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Image);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateImage(
            new ModelReference { ProviderKey = "openai", ModelId = "gpt-image-1" },
            out IImageClient? client));
        Assert.IsType<ModelIdleImageClient>(client);
    }

    [Fact]
    public async Task AProtocolThatServesNoImagesSaysSoInsteadOfThrowing()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Image);

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.False(factory.TryCreateImage(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IImageClient? client));

        Assert.Null(client);
        Assert.Contains(log.Messages, message => message.Contains("图像", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARerankModelPostsTheDocumentsAndReadsTheRankingBack()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"results":[{"index":2,"relevance_score":0.1},{"index":0,"relevance_score":0.9},
                     {"index":9,"relevance_score":0.5},{"index":0,"relevance_score":0.4}]}
         """;

        await fixture.EnableProviderAsync(
            "siliconflow",
            "bge-reranker-v2-m3",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Rerank);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateRerank(
            new ModelReference { ProviderKey = "siliconflow", ModelId = "bge-reranker-v2-m3" },
            out IRerankClient? client));

        IReadOnlyList<RerankMatch> matches = await client.RankAsync(
            new RerankRequest("gate", ["alpha", "beta", "gamma"]) { TopCount = 2 },
            CancellationToken.None);

        Assert.Equal([0, 2], matches.Select(match => match.Index).ToArray());
        Assert.Equal(0.9, matches[0].Score);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://api.siliconflow.cn/v1/rerank", request.RequestUri?.ToString());

        string body = Assert.Single(fixture.Http.Bodies);

        Assert.Contains("\"documents\":[\"alpha\",\"beta\",\"gamma\"]", body, StringComparison.Ordinal);
        Assert.Contains("\"top_n\":2", body, StringComparison.Ordinal);
        Assert.Contains("\"model\":\"bge-reranker-v2-m3\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyDocumentListNeverLeavesTheMachine()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "siliconflow",
            "bge-reranker-v2-m3",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Rerank);

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreateRerank(
            new ModelReference { ProviderKey = "siliconflow", ModelId = "bge-reranker-v2-m3" },
            out IRerankClient? client));

        Assert.Empty(await client.RankAsync(new RerankRequest("gate", []), CancellationToken.None));
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task APurposeThatIsNotAboutTalkingNeverReturnsAChatClient()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.False(factory.TryCreateFor(ModelPurpose.Image, out IChatClient? client, out _));
        Assert.False(factory.TryCreateFor(ModelPurpose.Rerank, out _, out _));
        Assert.Null(client);
        Assert.Contains(log.Messages, message => message.Contains("用途", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheEndpointCarriesTheStoredThinkingSpec()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { Thinking = true, Effort = ReasoningEfforts.High });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryBuildEndpoint("anthropic", "claude-opus-5", out ModelEndpoint? endpoint));
        Assert.True(endpoint.Reasoning.Enabled, "enabled");
        Assert.Equal(ReasoningEfforts.High, endpoint.Reasoning.Effort);
        Assert.Equal(ReasoningDialect.Effort, endpoint.Reasoning.Dialect);
        Assert.True(endpoint.Reasoning.Speaks, "speaks");
        Assert.Equal(8_192, endpoint.MaxOutput);
    }

    [Fact]
    public async Task TheStoredThinkingSettingsReallyReachTheWireOnEveryProtocol()
    {
        (string Provider, string Model, string Protocol, ModelTuning Tuning, string[] Expected)[] cases =
        [
            ("openai", "gpt-5.6", ModelProtocols.OpenAI,
                new ModelTuning { Thinking = true, Effort = ReasoningEfforts.Max },
                ["\"reasoning_effort\":\"max\""]),
            ("anthropic", "claude-opus-5", ModelProtocols.Anthropic,
                new ModelTuning { Thinking = true, Effort = ReasoningEfforts.High },
                ["\"thinking\":{\"type\":\"adaptive\",\"display\":\"summarized\"}", "\"output_config\":{\"effort\":\"high\"}"]),
            ("anthropic", "claude-sonnet-4-5", ModelProtocols.Anthropic,
                new ModelTuning { Thinking = true, ThinkingBudget = 4_096 },
                ["\"thinking\":{\"type\":\"enabled\",\"budget_tokens\":4096}"]),
            (ModelsFixture.CustomKey, "gemini-2-5-flash", ModelProtocols.Gemini,
                new ModelTuning { Thinking = true, ThinkingBudget = 2_048 },
                ["\"thinkingBudget\":2048"]),
            (ModelsFixture.CustomKey, "gemini-3-pro", ModelProtocols.Gemini,
                new ModelTuning { Thinking = true, Effort = ReasoningEfforts.High },
                ["\"thinkingLevel\""])
        ];

        foreach ((string provider, string model, string protocol, ModelTuning tuning, string[] expected) in cases)
        {
            using ModelsFixture fixture = new();

            fixture.Http.Body = protocol switch
            {
                ModelProtocols.Anthropic => """
                 {"id":"msg_1","type":"message","role":"assistant","model":"m",
                  "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
                  "usage":{"input_tokens":1,"output_tokens":1}}
                 """,
                ModelProtocols.Gemini => """
                 {"candidates":[{"content":{"parts":[{"text":"pong"}],"role":"model"},"finishReason":"STOP"}]}
                 """,
                _ => """
                 {"id":"1","object":"chat.completion","created":1,"model":"m",
                  "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
                 """
            };

            await fixture.EnableProviderAsync(
                provider,
                model,
                protocol,
                provider == ModelsFixture.CustomKey ? "https://relay.example.com/v1beta" : string.Empty,
                ModelKind.Chat,
                tuning);

            ModelClientFactory factory = Factory(fixture);

            Assert.True(
                factory.TryCreate(new ModelReference { ProviderKey = provider, ModelId = model }, out IChatClient? client, out _),
                model);

            using IChatClient built = client;

            await built.GetResponseAsync("ping", cancellationToken: Token);

            string body = Assert.Single(fixture.Http.Bodies);

            foreach (string fragment in expected)
            {
                Assert.True(body.Contains(fragment, StringComparison.Ordinal), model + " -> " + body);
            }
        }
    }

    [Fact]
    public async Task AnthropicEffortCarriesTheEffortBetaHeaderOnTheWire()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"msg_1","type":"message","role":"assistant","model":"m",
          "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
          "usage":{"input_tokens":1,"output_tokens":1}}
         """;

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { Thinking = true, Effort = ReasoningEfforts.Max });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("ping", cancellationToken: Token);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.True(
            request.Headers.TryGetValues("anthropic-beta", out IEnumerable<string>? betas)
                && string.Join(",", betas).Contains("effort-2025-11-24", StringComparison.Ordinal),
            "anthropic-beta effort flag missing");
    }

    [Fact]
    public async Task TheThinkingPatchAndTheCacheBreakpointLandInOneRequestBody()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"msg_1","type":"message","role":"assistant","model":"m",
          "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
          "usage":{"input_tokens":1,"output_tokens":1}}
         """;

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { Thinking = true, Effort = ReasoningEfforts.Max });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, "稳定前缀"),
                new ChatMessage(ChatRole.User, "问一"),
                new ChatMessage(ChatRole.Assistant, "答一"),
                new ChatMessage(ChatRole.User, "问二")
            ],
            cancellationToken: Token);

        string body = Assert.Single(fixture.Http.Bodies);

        Assert.Contains("\"effort\"", body, StringComparison.Ordinal);
        Assert.Contains("\"thinking\"", body, StringComparison.Ordinal);
        Assert.Contains("\"cache_control\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChosenContextTierCapsWhatWePackNotWhatTheModelClaims()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-opus-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { ContextTier = 200_000 });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IChatClient? client,
            out ModelProfile? capped));

        using IChatClient built = client;

        Assert.Equal(200_000, capped.Context);

        // 没设档位时照模型事实走，一个字不改
        using ModelsFixture untiered = new();

        await untiered.EnableProviderAsync("anthropic", "claude-opus-5", ModelProtocols.Anthropic);

        Assert.True(Factory(untiered).TryCreate(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-opus-5" },
            out IChatClient? plain,
            out ModelProfile? whole));

        using IChatClient plainBuilt = plain;

        Assert.True(whole.Context > 200_000);
    }

    [Fact]
    public async Task TheFastLaneOnlyGoesOutForModelsThatHaveIt()
    {
        (string Model, bool Fast, bool Expected)[] cases =
        [
            ("claude-opus-5", true, true),
            ("claude-opus-5", false, false),
            ("claude-sonnet-4-5", true, false)
        ];

        foreach ((string model, bool fast, bool expected) in cases)
        {
            using ModelsFixture fixture = new();

            fixture.Http.Body = """
             {"id":"msg_1","type":"message","role":"assistant","model":"m",
              "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
              "usage":{"input_tokens":1,"output_tokens":1}}
             """;

            await fixture.EnableProviderAsync(
                "anthropic",
                model,
                ModelProtocols.Anthropic,
                string.Empty,
                ModelKind.Chat,
                new ModelTuning { Fast = fast });

            ModelClientFactory factory = Factory(fixture);

            Assert.True(factory.TryCreate(
                new ModelReference { ProviderKey = "anthropic", ModelId = model },
                out IChatClient? client,
                out _));

            using IChatClient built = client;

            await built.GetResponseAsync("ping", cancellationToken: Token);

            string body = Assert.Single(fixture.Http.Bodies);

            Assert.Equal(expected, body.Contains("\"speed\":\"fast\"", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task TurningThinkingOffKeepsEveryThinkingFieldOffTheWire()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"msg_1","type":"message","role":"assistant","model":"m",
          "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
          "usage":{"input_tokens":1,"output_tokens":1}}
         """;

        await fixture.EnableProviderAsync(
            "anthropic",
            "claude-sonnet-5",
            ModelProtocols.Anthropic,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { Thinking = false, ThinkingBudget = 4_096 });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "anthropic", ModelId = "claude-sonnet-5" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("ping", cancellationToken: Token);

        string body = Assert.Single(fixture.Http.Bodies);

        Assert.Contains("\"thinking\":{\"type\":\"disabled\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("budget_tokens", body, StringComparison.Ordinal);
        Assert.DoesNotContain("adaptive", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryCallLandsInTheUsageDatabaseWithItsTokensAndOutcome()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"1","object":"chat.completion","created":1,"model":"deepseek-v4-pro",
          "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}],
          "usage":{"prompt_tokens":11,"completion_tokens":7,"total_tokens":18}}
         """;

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("ping", cancellationToken: Token);

        UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(CancellationToken.None));

        Assert.Equal("deepseek", row.ProviderKey);
        Assert.Equal("deepseek-v4-pro", row.ModelId);
        Assert.Equal(1, row.Calls);
        Assert.Equal(0, row.Failures);
        Assert.Equal(11, row.InputTokens);
        Assert.Equal(7, row.OutputTokens);
        Assert.Equal(0, row.FailureRate);
        Assert.True(File.Exists(fixture.Usage.FilePath));
    }

    [Fact]
    public async Task AFailedCallIsCountedAsAFailureAndTheExceptionStillReachesTheCaller()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Throws = true;

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await Assert.ThrowsAnyAsync<Exception>(() => built.GetResponseAsync("ping", cancellationToken: Token));

        UsageSummary row = Assert.Single(await fixture.Usage.ReadAsync(CancellationToken.None));

        Assert.Equal(1, row.Calls);
        Assert.Equal(1, row.Failures);
        Assert.Equal(1, row.FailureRate);
    }

    [Fact]
    public async Task AModelThatRefusesToolsKeepsItsToolsThroughTheTextProtocol()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Status = HttpStatusCode.BadRequest;
        fixture.Http.Body = "{\"error\":{\"message\":\"model does not support tools\"}}";

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        ChatOptions options = new()
        {
            Tools = [AIFunctionFactory.Create(() => "ok", "probe")]
        };

        await Assert.ThrowsAnyAsync<Exception>(() => built.GetResponseAsync("ping", options, cancellationToken: Token));

        Assert.True(fixture.Learning.Find("deepseek", "deepseek-v4-pro").ToolsRejected);
        Assert.True(File.Exists(fixture.Learning.FilePath));
        Assert.Contains(
            fixture.LearningLog.Messages,
            message => message.Contains("Tools", StringComparison.Ordinal));

        fixture.Http.Status = HttpStatusCode.OK;
        fixture.Http.Body = """
         {"id":"1","object":"chat.completion","created":1,"model":"deepseek-v4-pro",
          "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
         """;
        fixture.Http.Bodies.Clear();

        await built.GetResponseAsync("ping", options, cancellationToken: Token);

        string sent = fixture.Http.Bodies[^1];

        Assert.DoesNotContain("\"tools\":", sent, StringComparison.Ordinal);
        Assert.Contains(ToolMarkupReader.CallOpen, sent, StringComparison.Ordinal);
        Assert.Contains("probe", sent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnUnknownNativeDialectSkipsThinkingAndStillSendsTheRequest()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"msg_1","type":"message","role":"assistant","model":"m",
          "content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn",
          "usage":{"input_tokens":1,"output_tokens":1}}
         """;

        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            "opus-preview",
            ModelProtocols.Anthropic,
            "https://relay.example.com",
            ModelKind.Chat,
            new ModelTuning { Thinking = true, Effort = ReasoningEfforts.High });

        ModelsOptions options = fixture.Options.Current;
        options.Models[0].Dialect = null;
        options.Models[0].IsUserEdited = true;
        await fixture.Options.SaveAsync(options);

        RecordingLogger<ModelClientFactory> log = new();
        ModelClientFactory factory = Factory(fixture, log);

        Assert.True(factory.TryCreate(
            new ModelReference
            {
                ProviderKey = ModelsFixture.CustomKey,
                ModelId = "opus-preview"
            },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        ChatResponse response = await built.GetResponseAsync("ping", cancellationToken: Token);
        string body = Assert.Single(fixture.Http.Bodies);

        Assert.Contains("pong", response.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"thinking\"", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\"effort\"", body, StringComparison.Ordinal);
        Assert.Contains(log.Messages, message => message.Contains("不发送思考参数", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARejectedReasoningShapeRetriesWithoutItAndRemembersTheFallback()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"reasoning_effort is not supported\"}}"));
        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.OK, """
             {"id":"1","object":"chat.completion","created":1,"model":"gpt-5.6",
              "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
             """));

        await fixture.EnableProviderAsync(
            "openai",
            "gpt-5.6",
            ModelProtocols.OpenAI,
            string.Empty,
            ModelKind.Chat,
            new ModelTuning { Thinking = true, Effort = ReasoningEfforts.Max });

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "openai", ModelId = "gpt-5.6" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        ChatResponse response = await built.GetResponseAsync("ping", cancellationToken: Token);

        Assert.Contains("pong", response.Text, StringComparison.Ordinal);
        Assert.Equal(2, fixture.Http.Bodies.Count);
        Assert.Contains("reasoning_effort", fixture.Http.Bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("reasoning_effort", fixture.Http.Bodies[1], StringComparison.Ordinal);
        Assert.True(fixture.Learning.Find("openai", "gpt-5.6").ReasoningRejected);

        fixture.Http.Status = HttpStatusCode.OK;
        fixture.Http.Body = """
         {"id":"1","object":"chat.completion","created":1,"model":"gpt-5.6",
          "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
         """;
        fixture.Http.Bodies.Clear();

        ModelClientFactory rebuiltFactory = Factory(fixture);

        Assert.True(rebuiltFactory.TryCreate(
            new ModelReference { ProviderKey = "openai", ModelId = "gpt-5.6" },
            out IChatClient? rebuilt,
            out _));

        using IChatClient remembered = rebuilt;

        await remembered.GetResponseAsync("ping", cancellationToken: Token);

        Assert.DoesNotContain("reasoning_effort", Assert.Single(fixture.Http.Bodies), StringComparison.Ordinal);
    }

    [Fact]
    public void RejectionDetectionReadsNestedProviderErrors()
    {
        Exception failure = new InvalidOperationException(
            "请求失败",
            new InvalidOperationException("reasoning_effort is not supported"));

        Assert.Equal(RejectedCapability.Reasoning, RejectionWords.Read(failure));
    }

    [Fact]
    public async Task ConcurrentCapabilityLearningKeepsEveryLearnedFlag()
    {
        using ModelsFixture fixture = new();

        await Task.WhenAll(
            fixture.Learning.LearnAsync("provider", "model", RejectedCapability.Tools),
            fixture.Learning.LearnAsync("provider", "model", RejectedCapability.Vision),
            fixture.Learning.LearnAsync("provider", "model", RejectedCapability.Reasoning));

        ModelLearningRow row = fixture.Learning.Find("provider", "model");

        Assert.True(row.ToolsRejected);
        Assert.True(row.VisionRejected);
        Assert.True(row.ReasoningRejected);
    }

    [Fact]
    public async Task LearnedReasoningRejectionDoesNotCrossEndpointOrDialectChanges()
    {
        using ModelsFixture fixture = new();

        ModelLearningScope first = ModelLearningScope.Create(
            "provider",
            "model",
            ModelProtocols.Anthropic,
            "https://one.example.com/",
            "/v1/messages",
            ReasoningDialect.Budget);
        ModelLearningScope changed = ModelLearningScope.Create(
            "provider",
            "model",
            ModelProtocols.Anthropic,
            "https://two.example.com/",
            "/v1/messages",
            ReasoningDialect.Effort);

        await fixture.Learning.LearnAsync(first, RejectedCapability.Reasoning);

        Assert.True(fixture.Learning.Find(first).ReasoningRejected);
        Assert.False(fixture.Learning.Find(changed).ReasoningRejected);
    }

    [Fact]
    public async Task ACallerReasoningOverrideAlsoGetsTheSafeRetry()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"reasoning_effort is not supported\"}}"));
        fixture.Http.Responses.Enqueue(
            (HttpStatusCode.OK, """
             {"id":"1","object":"chat.completion","created":1,"model":"gpt-5.6",
              "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
             """));

        await fixture.EnableProviderAsync("openai", "gpt-5.6");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "openai", ModelId = "gpt-5.6" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        ChatOptions options = new()
        {
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High }
        };

        ChatResponse response = await built.GetResponseAsync("ping", options, cancellationToken: Token);

        Assert.Contains("pong", response.Text, StringComparison.Ordinal);
        Assert.Equal(2, fixture.Http.Bodies.Count);
        Assert.Contains("reasoning_effort", fixture.Http.Bodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("reasoning_effort", fixture.Http.Bodies[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task StreamingReasoningRejectionRetriesOnlyOnceWithoutTheParameter()
    {
        using ModelsFixture fixture = new();
        ReasoningRetryClient inner = new();
        ReasoningSpec reasoning = new()
        {
            Enabled = true,
            Effort = ReasoningEfforts.High,
            Dialect = ReasoningDialect.Effort
        };
        using IChatClient client = new LearningChatClient(
            inner,
            fixture.Learning,
            "provider",
            "model",
            reasoning);

        ChatOptions options = new()
        {
            Reasoning = new ReasoningOptions { Effort = ReasoningEffort.High }
        };
        List<string> output = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(
            "ping",
            options,
            Token))
        {
            output.Add(update.Text);
        }

        Assert.Equal(["pong"], output);
        Assert.Equal(2, inner.StreamCalls);
        Assert.NotNull(inner.Options[0]?.Reasoning);
        Assert.Null(inner.Options[1]?.Reasoning);
        Assert.True(reasoning.Suppressed);
    }

    [Fact]
    public async Task EveryEndpointClientMarksToolFaultsSoTheyAreNotBlamedOnTheModel()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelClientFactory factory = Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        FunctionInvokingChatClient? looping = built.GetService<FunctionInvokingChatClient>();

        Assert.NotNull(looping);
        Assert.Equal(nameof(ModelFailover.InvokeToolAsync), looping.FunctionInvoker?.Method.Name);
    }

    [Fact]
    public async Task AFaultInOurOwnCodeIsNeverLearnedAsTheModelRejectingSomething()
    {
        using ModelsFixture fixture = new();

        ScriptedFailoverClient inner = new("模型");

        inner.Fails(new ArgumentException("tools is not supported"));

        using IChatClient client = new LearningChatClient(
            inner,
            fixture.Learning,
            "provider",
            "model",
            new ReasoningSpec());

        ChatOptions options = new()
        {
            Tools = [AIFunctionFactory.Create(() => "列出来了", "ListEntries")]
        };

        await Assert.ThrowsAsync<ArgumentException>(async () =>
        {
            await foreach (ChatResponseUpdate _ in client.GetStreamingResponseAsync("ping", options, Token))
            {
            }
        });

        Assert.False(fixture.Learning.Find(ModelLearningScope.Legacy("provider", "model")).ToolsRejected);
    }

    internal static ModelClientFactory Factory(ModelsFixture fixture, RecordingLogger<ModelClientFactory>? log = null, IHttpAccess? http = null)
    {
        OpenAIChatSource openAI = new(new RecordingLogger<OpenAIChatSource>());
        ResponsesChatSource responses = new(new RecordingLogger<ResponsesChatSource>());
        GeminiChatSource gemini = new(new RecordingLogger<GeminiChatSource>());

        return new ModelClientFactory(
            fixture.Options,
            fixture.Resolver,
            new ModelSources(
                [openAI, responses, new AnthropicChatSource(fixture.Learning, new RecordingLogger<AnthropicChatSource>()), gemini],
                [openAI, responses, gemini],
                [openAI, responses],
                [openAI, responses]),
            fixture.Usage,
            fixture.Learning,
            http ?? fixture.Http,
            fixture.Protector,
            fixture.Failover,
            NullLoggerFactory.Instance,
            log ?? new RecordingLogger<ModelClientFactory>(),
            TimeProvider.System);
    }
}

public sealed class CapturingChatClient : IChatClient
{
    public ChatOptions? Options { get; private set; }

    public List<ChatResponseUpdate> Updates { get; } = [];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Options = options;

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "pong")));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Options = options;

        return Scripted(Updates);

        static async IAsyncEnumerable<ChatResponseUpdate> Scripted(List<ChatResponseUpdate> updates)
        {
            await Task.CompletedTask;

            foreach (ChatResponseUpdate update in updates)
            {
                yield return update;
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}

public sealed class CapturingSource : IChatClientSource
{
    public CapturingChatClient Built { get; } = new();

    public string ProtocolKey => ModelProtocols.OpenAI;

    public IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client)
    {
        return Built;
    }
}
