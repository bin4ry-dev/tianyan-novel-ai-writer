using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public class EndpointFaultsTests
{
    private const string Key = "sk-test-4f7a1c9e-secret";

    private const string Busy =
        "{\"error\":{\"message\":\"当前分组上游负载已饱和，请稍后再试\",\"type\":\"upstream_error\"}}";

    private const string Limited = "{\"error\":{\"message\":\"请求过于频繁\",\"type\":\"rate_limit_error\"}}";

    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(3);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheNumberThatCutsAQuietStreamIsOursAndNoLongerTheSdksHiddenHundredSeconds()
    {
        using EndpointStubServer server = EndpointStubServer.Streaming(
            2,
            Silence,
            EndpointStubServer.Closing);

        using HttpClient client = Plain(TimeSpan.FromSeconds(1));

        List<string> seen = [];

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await foreach (ChatResponseUpdate update in Chat(server, client)
                .GetStreamingResponseAsync("写", cancellationToken: Token))
            {
                seen.Add(update.Text);
            }
        });

        Assert.Equal(2, seen.Count);
    }

    [Fact]
    public async Task AnUnlimitedClientLetsTheSameQuietStreamFinishInsteadOfDyingAtTheSdkDefault()
    {
        using EndpointStubServer server = EndpointStubServer.Streaming(
            2,
            Silence,
            EndpointStubServer.Chunk("尾"),
            EndpointStubServer.Closing);

        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        List<string> seen = [];

        await foreach (ChatResponseUpdate update in Chat(server, client)
            .GetStreamingResponseAsync("写", cancellationToken: Token))
        {
            seen.Add(update.Text);
        }

        Assert.Equal("字字尾", string.Concat(seen));
    }

    [Fact]
    public async Task ARefusedCallIsSentOnceBecauseTheSdkNoLongerRetriesBehindOurBack()
    {
        using EndpointStubServer server = EndpointStubServer.Refusing(503, Busy);
        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => Chat(server, client).GetResponseAsync("写", cancellationToken: Token));

        Assert.Equal(1, server.Requests);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.Code);
        Assert.Equal("当前分组上游负载已饱和，请稍后再试", failure.Detail);
        Assert.Equal(
            ModelsText.StatusWithDetail(ModelsText.StatusFaultServer(503), failure.Detail),
            ModelFaults.Describe(failure));
    }

    [Fact]
    public async Task AStreamRefusedUpFrontIsNormalizedTheSameWayAsAPlainCall()
    {
        using EndpointStubServer server = EndpointStubServer.Refusing(503, Busy);
        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(async () =>
        {
            await foreach (ChatResponseUpdate _ in Chat(server, client)
                .GetStreamingResponseAsync("写", cancellationToken: Token))
            {
            }
        });

        Assert.Equal(1, server.Requests);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.Code);
        Assert.Equal("当前分组上游负载已饱和，请稍后再试", failure.Detail);
    }

    [Fact]
    public async Task AThrottledGeminiEmbeddingIsRecognizedAsThrottlingToo()
    {
        using EndpointStubServer server = EndpointStubServer.Refusing(429, Limited);
        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        GeminiChatSource source = new(new RecordingLogger<GeminiChatSource>());

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => source.CreateEmbedding(Endpoint(server, ModelProtocols.Gemini), client)
                .GenerateAsync(["一段正文"], cancellationToken: Token));

        Assert.True(ModelFailover.IsThrottled(failure));
        Assert.Equal("请求过于频繁", failure.Detail);
    }

    [Fact]
    public async Task AThrottledAnthropicCallIsRecognizedAsThrottlingInsteadOfAFlatFailure()
    {
        using ModelsFixture fixture = new();
        using EndpointStubServer server = EndpointStubServer.Refusing(429, Limited);
        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        AnthropicChatSource source = new(fixture.Learning, new RecordingLogger<AnthropicChatSource>());

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => source.CreateChat(Endpoint(server, ModelProtocols.Anthropic), client)
                .GetResponseAsync("写", cancellationToken: Token));

        Assert.Equal(1, server.Requests);
        Assert.True(ModelFailover.IsThrottled(failure));
        Assert.True(ModelFailover.IsTransient(failure));
        Assert.Equal("请求过于频繁", failure.Detail);
        Assert.Equal(ModelsText.StatusFaultThrottled, ModelFaults.Describe(failure).Split('；')[0]);
    }

    [Fact]
    public async Task ARejectedGeminiKeyIsNotMistakenForSomethingWorthRetrying()
    {
        using EndpointStubServer server = EndpointStubServer.Refusing(
            401,
            "{\"error\":{\"message\":\"API key not valid: " + Key + "\"}}");

        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        GeminiChatSource source = new(new RecordingLogger<GeminiChatSource>());

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => source.CreateChat(Endpoint(server, ModelProtocols.Gemini), client)
                .GetResponseAsync("写", cancellationToken: Token));

        Assert.Equal(HttpStatusCode.Unauthorized, failure.Code);
        Assert.False(ModelFailover.IsTransient(failure));
        Assert.False(ModelFailover.IsThrottled(failure));
        Assert.Equal(
            ModelsText.StatusWithDetail(ModelsText.StatusFaultUnauthorized, "API key not valid: ***"),
            ModelFaults.Describe(failure));

        Assert.DoesNotContain(Key, failure.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AThrottledGeminiCallIsRecognizedThroughItsOwnStatusProperty()
    {
        using EndpointStubServer server = EndpointStubServer.Refusing(429, Limited);
        using HttpClient client = Plain(System.Threading.Timeout.InfiniteTimeSpan);

        GeminiChatSource source = new(new RecordingLogger<GeminiChatSource>());

        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => source.CreateChat(Endpoint(server, ModelProtocols.Gemini), client)
                .GetResponseAsync("写", cancellationToken: Token));

        Assert.True(ModelFailover.IsThrottled(failure));
    }

    [Fact]
    public async Task RetryAfterSurvivesSdkNormalization()
    {
        using HttpClient http = new(new LimitedHandler());
        using IChatClient client = new OpenAIChatSource(new RecordingLogger<OpenAIChatSource>()).CreateChat(
            new ModelEndpoint("test", ModelProtocols.OpenAI, "https://example.invalid/v1", Key, "m"),
            http);
        DateTimeOffset start = DateTimeOffset.UtcNow;
        ModelEndpointException failure = await Assert.ThrowsAsync<ModelEndpointException>(
            () => client.GetResponseAsync("写", cancellationToken: Token));
        Assert.NotNull(failure.RetryAt);
        Assert.InRange(failure.RetryAt.Value, start.AddSeconds(120), DateTimeOffset.UtcNow.AddSeconds(120));
    }

    private sealed class LimitedHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            HttpResponseMessage response = new(HttpStatusCode.TooManyRequests) { Content = new StringContent(Limited) };
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(120));

            return Task.FromResult(response);
        }
    }

    private static IChatClient Chat(EndpointStubServer server, HttpClient client)
    {
        OpenAIChatSource source = new(new RecordingLogger<OpenAIChatSource>());

        return source.CreateChat(Endpoint(server, ModelProtocols.OpenAI), client);
    }

    private static ModelEndpoint Endpoint(EndpointStubServer server, string protocol)
    {
        string address = protocol == ModelProtocols.OpenAI ? server.BaseUrl + "/v1" : server.BaseUrl;

        return new ModelEndpoint("stub", protocol, address, Key, "m");
    }

    private static HttpClient Plain(TimeSpan timeout)
    {
        return new HttpClient(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            Timeout = timeout
        };
    }
}
