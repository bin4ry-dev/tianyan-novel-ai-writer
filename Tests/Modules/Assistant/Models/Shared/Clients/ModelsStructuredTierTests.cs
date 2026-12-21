using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsStructuredTierTests
{
    private static System.Threading.CancellationToken Token => TestContext.Current.CancellationToken;

    private static ChatOptions Asked()
    {
        using JsonDocument schema = JsonDocument.Parse(
            "{\"type\":\"object\",\"properties\":{\"ok\":{\"type\":\"boolean\"}}}");

        return new ChatOptions
        {
            ResponseFormat = ChatResponseFormat.ForJsonSchema(schema.RootElement.Clone(), "Sample", "样例")
        };
    }

    private static LearningChatClient Wrap(StructuredTierClient inner, ModelsFixture fixture)
    {
        return new LearningChatClient(
            inner,
            fixture.Learning,
            "provider",
            "model",
            new ReasoningSpec());
    }

    [Fact]
    public void AFreshModelStartsAtTheSchemaTier()
    {
        using ModelsFixture fixture = new();

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task ASchemaRefusalDropsToJsonModeAndRetriesTheSameTurn()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new();

        inner.Refusals.Enqueue("json_schema is not supported by this endpoint");

        using LearningChatClient client = Wrap(inner, fixture);

        ChatResponse response = await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Contains("ok", response.Text, StringComparison.Ordinal);
        Assert.Equal(2, inner.Calls);

        Assert.NotNull((inner.Options[0]?.ResponseFormat as ChatResponseFormatJson)?.Schema);
        Assert.Null((inner.Options[1]?.ResponseFormat as ChatResponseFormatJson)?.Schema);
        Assert.IsType<ChatResponseFormatJson>(inner.Options[1]?.ResponseFormat);

        Assert.Equal(StructuredTier.JsonMode, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task AJsonModeRefusalDropsAllTheWayToThePromptTier()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new();

        inner.Refusals.Enqueue("response_format is not supported");

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(2, inner.Calls);
        Assert.Null(inner.Options[1]?.ResponseFormat);

        Assert.Equal(StructuredTier.Prompt, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task ALearnedTierIsAppliedBeforeTheNextRequestLeaves()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.LearnAsync("provider", "model", RejectedCapability.Schema);

        StructuredTierClient inner = new();

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(1, inner.Calls);
        Assert.IsType<ChatResponseFormatJson>(inner.Options[0]?.ResponseFormat);
        Assert.Null((inner.Options[0]?.ResponseFormat as ChatResponseFormatJson)?.Schema);
    }

    [Fact]
    public async Task TwoSilentlyIgnoredSchemasDropTheTierWithoutAnyErrorFromTheEndpoint()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new() { Fallback = "好的，这本书的世界观是这样的。" };

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);

        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(StructuredTier.JsonMode, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task AnObedientReplyInBetweenClearsTheStrikesSoOneOffChatterNeverDemotes()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new();

        inner.Replies.Enqueue("先说明一下，这是结果。");
        inner.Replies.Enqueue("{\"ok\":true}");
        inner.Replies.Enqueue("又在闲聊。");

        using LearningChatClient client = Wrap(inner, fixture);

        for (int round = 0; round < 3; round++)
        {
            await client.GetResponseAsync("ping", Asked(), Token);
        }

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task ATruncatedJsonBodyIsNeverCountedAgainstTheEndpoint()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new()
        {
            Fallback = "{\"title\":\"拆解\",\"WorldBuildingMethod\":\"写到一半就断了"
        };

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", Asked(), Token);
        await client.GetResponseAsync("ping", Asked(), Token);
        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task AFencedJsonBodyStillCountsAsObedient()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new() { Fallback = "```json\n{\"ok\":true}\n```" };

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", Asked(), Token);
        await client.GetResponseAsync("ping", Asked(), Token);

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public async Task ARequestWithoutAnySchemaIsNeverJudgedAtAll()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new() { Fallback = "这一章就写到这里。" };

        using LearningChatClient client = Wrap(inner, fixture);

        await client.GetResponseAsync("ping", cancellationToken: Token);
        await client.GetResponseAsync("ping", cancellationToken: Token);
        await client.GetResponseAsync("ping", cancellationToken: Token);

        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find("provider", "model").Structured);
    }

    [Fact]
    public void TheTierLadderOnlyEverWalksDownwards()
    {
        Assert.Equal(
            StructuredTier.Schema,
            new ModelLearningRow().Structured);

        Assert.Equal(
            StructuredTier.JsonMode,
            new ModelLearningRow { SchemaRejected = true }.Structured);

        Assert.Equal(
            StructuredTier.Prompt,
            new ModelLearningRow { SchemaRejected = true, JsonModeRejected = true }.Structured);

        Assert.Equal(
            StructuredTier.Prompt,
            new ModelLearningRow { JsonModeRejected = true }.Structured);
    }

    [Fact]
    public void BothStructuredRefusalsAreRecognizedFromProviderWording()
    {
        Assert.Equal(
            RejectedCapability.Schema,
            RejectionWords.Read("Invalid value: 'json_schema' is not one of the supported formats"));

        Assert.Equal(
            RejectedCapability.JsonMode,
            RejectionWords.Read("response_format is not supported for this model"));

        Assert.Null(RejectionWords.Read("rate limit exceeded"));
    }

    [Fact]
    public void ACacheRefusalIsRecognizedFromProviderWording()
    {
        Assert.Equal(
            RejectedCapability.Cache,
            RejectionWords.Read("Invalid request: cache_control is not supported on this endpoint"));

        Assert.Equal(
            RejectedCapability.Cache,
            RejectionWords.Read("prompt caching is not available for this model"));
    }

    [Fact]
    public async Task ACacheRefusalIsLearnedAndTheTurnRetriesWithoutIt()
    {
        using ModelsFixture fixture = new();
        StructuredTierClient inner = new();

        inner.Refusals.Enqueue("cache_control is not supported by this endpoint");

        using LearningChatClient client = Wrap(inner, fixture);

        ChatResponse response = await client.GetResponseAsync("ping", cancellationToken: Token);

        Assert.Equal(2, inner.Calls);
        Assert.True(fixture.Learning.Find("provider", "model").CacheRejected);
        Assert.Contains("ok", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ALearnedTierStaysInsideItsOwnEndpoint()
    {
        using ModelsFixture fixture = new();

        ModelLearningScope one = ModelLearningScope.Create(
            "provider",
            "model",
            ModelProtocols.OpenAI,
            "https://one.example.com",
            "/v1/chat/completions",
            null);

        ModelLearningScope two = ModelLearningScope.Create(
            "provider",
            "model",
            ModelProtocols.OpenAI,
            "https://two.example.com",
            "/v1/chat/completions",
            null);

        await fixture.Learning.LearnAsync(one, RejectedCapability.Schema);

        Assert.Equal(StructuredTier.JsonMode, fixture.Learning.Find(one).Structured);
        Assert.Equal(StructuredTier.Schema, fixture.Learning.Find(two).Structured);
    }
}
