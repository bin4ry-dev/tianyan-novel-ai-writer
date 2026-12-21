using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsProbeTests
{
    private const string HomePage =
        "<!doctype html><html lang=\"en\"><head><meta charset=\"UTF-8\" /><title>Relay</title></head><body></body></html>";

    [Fact]
    public async Task CancellationTakesPriorityOverAnInvalidEndpointAddress()
    {
        using ModelsFixture fixture = new();
        using CancellationTokenSource source = new();

        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() => fixture.Probe.ProbeAsync(
            new ProbeTarget("opencode.ai/inference", ModelProtocols.Auto, ModelsFixture.KnownKey),
            source.Token));
    }

    [Theory]
    [InlineData("Bad Header", "value")]
    [InlineData("X-Test", "value\0suffix")]
    public async Task AProbeWithMalformedRequestHeadersReturnsAnErrorWithoutSending(string name, string value)
    {
        using ModelsFixture fixture = new();

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.OpenAI, ModelsFixture.KnownKey)
            {
                Headers = [new ProtocolHeader(name, value)]
            },
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.InvalidRequest, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
        Assert.All(
            fixture.ProbeLog.Messages,
            message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProbeWithAnUnsafeKeyValueReturnsAnErrorWithoutLoggingTheKey()
    {
        using ModelsFixture fixture = new();
        const string key = "unsafe\0key";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.OpenAI, key),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.InvalidRequest, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
        Assert.All(
            fixture.ProbeLog.Messages,
            message => Assert.DoesNotContain(key, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnHttpIoFailureIsReportedAsUnreachableWithoutLoggingItsExceptionMessage()
    {
        using ModelsFixture fixture = new();
        fixture.Http.Failure = new IOException("连接中断 " + ModelsFixture.KnownKey);

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Unreachable, result.Outcome);
        Assert.Single(fixture.Http.Requests);
        Assert.Contains(fixture.ProbeLog.Messages, message => message.Contains("IOException", StringComparison.Ordinal));
        Assert.All(
            fixture.ProbeLog.Messages,
            message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("opencode.ai/inference")]
    [InlineData("ftp://relay.example.com")]
    [InlineData("https://")]
    public async Task AProbeWithAnIncompleteOrUnsupportedAddressReturnsAnErrorWithoutSending(string address)
    {
        using ModelsFixture fixture = new();

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget(address, ModelProtocols.Auto, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.InvalidAddress, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
        Assert.NotEmpty(fixture.ProbeLog.Messages);
    }

    [Theory]
    [InlineData("opencode.ai/inference")]
    [InlineData("ftp://relay.example.com")]
    [InlineData("https://")]
    public async Task AModelProbeWithAnIncompleteOrUnsupportedAddressReturnsAnErrorWithoutSending(string address)
    {
        using ModelsFixture fixture = new();

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget(address, ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "gpt-5.6",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.InvalidAddress, result.Outcome);
        Assert.Empty(fixture.Http.Requests);
        Assert.NotEmpty(fixture.ProbeLog.Messages);
    }

    [Theory]
    [InlineData(ModelProtocols.Auto, "https://relay.example.com/", "{\"success\":true,\"data\":[],\"object\":\"list\"}", "https://relay.example.com/v1/models")]
    [InlineData(ModelProtocols.Anthropic, "https://relay.example.com/", "{\"data\":[],\"first_id\":\"\",\"has_more\":false,\"last_id\":\"\"}", "https://relay.example.com/v1/models")]
    [InlineData(ModelProtocols.Gemini, "https://relay.example.com/v1beta", "{\"models\":[],\"nextPageToken\":null}", "https://relay.example.com/v1beta/models")]
    public async Task AnEmptyCatalogOnTheRightPathIsReportedAsEmptyNotAsTheWrongProtocol(
        string protocol,
        string baseUrl,
        string body,
        string expected)
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = body;

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget(baseUrl, protocol, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Empty, result.Outcome);
        Assert.Equal(0, result.Count);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal(expected, request.RequestUri?.ToString());
        Assert.Contains(fixture.ProbeLog.Messages, message => message.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ModelProtocols.OpenAI)]
    [InlineData(ModelProtocols.Responses)]
    [InlineData(ModelProtocols.Gemini)]
    public async Task ARootAddressThatServesTheWebsiteHomePageIsCalledOutAsAPageNotAMismatch(string protocol)
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = HomePage;

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com/", protocol, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.WebPage, result.Outcome);
        Assert.Equal(string.Empty, result.Detail);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/models", request.RequestUri?.ToString());
    }

    [Fact]
    public async Task ASuccessStatusWhoseBodySaysItFailedCarriesTheServersOwnReason()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"success\":false,\"message\":\"get user group failed\"}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.Auto, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Refused, result.Outcome);
        Assert.Equal("get user group failed", result.Detail);
    }

    [Fact]
    public async Task AForeignDocumentIsAMismatchThatShowsWhatCameBackWithTheKeyMasked()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"error\":{\"message\":\"unknown key " + ModelsFixture.KnownKey + "\"}}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Mismatch, result.Outcome);
        Assert.Contains("unknown key", result.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(ModelsFixture.KnownKey, result.Detail, StringComparison.Ordinal);
        Assert.All(
            fixture.ProbeLog.Messages,
            message => Assert.DoesNotContain(ModelsFixture.KnownKey, message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task APlainTextReplyIsAMismatchThatQuotesTheText()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "Invalid token";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com/v1", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Mismatch, result.Outcome);
        Assert.Equal("Invalid token", result.Detail);
    }

    [Fact]
    public async Task ANullModelCatalogRowIsReportedAsAMismatchInsteadOfCrashing()
    {
        using ModelsFixture fixture = new();
        fixture.Http.Body = "{\"data\":[null]}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Mismatch, result.Outcome);
        Assert.NotEmpty(fixture.ProbeLog.Messages);
    }

    [Fact]
    public async Task NullProtocolAliasesAreIgnoredWhileReadingListedModels()
    {
        using ModelsFixture fixture = new();
        fixture.Http.Body = "{\"data\":[{\"id\":\"gpt-5.6\",\"supported_protocols\":[null,\"openai\"]}]}";

        ProbeResult result = await fixture.Probe.ProbeAsync(
            new ProbeTarget("https://relay.example.com", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Reachable, result.Outcome);
        Assert.Equal(1, result.Count);
    }

    [Fact]
    public async Task AModelTestThatLandsOnTheWebsiteHomePageIsNotReportedAsReachable()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = HomePage;

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://relay.example.com/", ModelProtocols.OpenAI, ModelsFixture.KnownKey),
            "grok-4.5",
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ProbeOutcome.WebPage, result.Outcome);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/chat/completions", request.RequestUri?.ToString());
    }

    [Fact]
    public async Task UnderAutoTheModelTestGoesThroughTheVersionedPathAndAJsonReplyIsReachable()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = "{\"choices\":[{\"message\":{\"content\":\"pong\"}}]}";

        ProbeResult result = await fixture.Probe.ProbeChatAsync(
            new ProbeTarget("https://relay.example.com/", ModelProtocols.Auto, ModelsFixture.KnownKey),
            "grok-4.5",
            CancellationToken.None);

        Assert.Equal(ProbeOutcome.Reachable, result.Outcome);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/v1/chat/completions", request.RequestUri?.ToString());
    }
}
