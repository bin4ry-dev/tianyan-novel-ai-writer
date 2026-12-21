using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsDiscoveryTests
{
    [Fact]
    public async Task FetchingAddsNewRowsWithoutEnablingThem()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"},{\"id\":\"deepseek-v4-flash\"}]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Added);
        Assert.Equal(2, fixture.Options.Current.Models.Count);
        Assert.All(fixture.Options.Current.Models, row => Assert.False(row.IsEnabled));
    }

    [Theory]
    [InlineData("opencode.ai/inference")]
    [InlineData("ftp://relay.example.com")]
    [InlineData("https://")]
    public async Task FetchingAnInvalidEndpointReturnsAFailureWithoutChangingItsModelRows(string address)
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro", baseUrl: address);

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ProbeOutcome.InvalidAddress, result.Failure?.Outcome);
        Assert.False(fixture.Options.Current.Models.Single().IsRetired);
        Assert.Empty(fixture.Http.Requests);
        Assert.NotEmpty(fixture.DiscoveryLog.Messages);
    }

    [Fact]
    public async Task FetchingWithMalformedRequestHeadersReturnsAFailureWithoutSending()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].Headers = [new ProtocolHeader("X-Test", "value\0suffix")];
        await fixture.Options.SaveAsync(options);

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ProbeOutcome.InvalidRequest, result.Failure?.Outcome);
        Assert.Empty(fixture.Http.Requests);
    }

    [Fact]
    public async Task FetchingFillsCapabilitiesFromTheBundledArtifact()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";

        await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        ModelRow row = Assert.Single(fixture.Options.Current.Models);

        Assert.True(row.Context >= 1_000_000);
        Assert.True(row.Tools);
        Assert.Equal(TemperatureSupport.Yes, row.Temperature);
    }

    [Fact]
    public async Task AModelTheProviderDroppedIsMarkedRetiredNotDeleted()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-flash\"}]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.Equal(1, result.Retired);
        Assert.Equal(2, fixture.Options.Current.Models.Count);

        ModelRow retired = fixture.Options.Current.Models.Single(row => row.Id == "deepseek-v4-pro");

        Assert.True(retired.IsRetired);
        Assert.True(retired.IsEnabled);
    }

    [Fact]
    public async Task AModelAddedByHandSurvivesARefreshThatDoesNotListIt()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-private",
            Kind = ModelKind.Chat,
            IsEnabled = true,
            IsUserAdded = true
        });

        await fixture.Options.SaveAsync(options);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(0, result.Retired);

        ModelRow handed = fixture.Options.Current.Models.Single(row => row.Id == "deepseek-private");

        Assert.False(handed.IsRetired);
        Assert.True(handed.IsUserAdded);
    }

    [Fact]
    public async Task AUserEditedLimitKeepsItsValueAcrossARefresh()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;
        options.Models[0].Context = 4096;
        options.Models[0].IsUserEdited = true;

        await fixture.Options.SaveAsync(options);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";

        await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        ModelRow row = Assert.Single(fixture.Options.Current.Models);

        Assert.Equal(4096, row.Context);
        Assert.True(row.IsUserEdited);
    }

    [Fact]
    public async Task ARejectedFetchChangesNothingAndLogsAWarning()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Status = HttpStatusCode.Unauthorized;

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Single(fixture.Options.Current.Models);
        Assert.NotEmpty(fixture.DiscoveryLog.Messages);
    }

    [Fact]
    public async Task FetchingRecordsWhenItLastRan()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        fixture.Http.Body = "{\"data\":[{\"id\":\"deepseek-v4-pro\"}]}";

        await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.NotEqual(string.Empty, fixture.Options.Current.Providers[0].FetchedAt);
    }

    [Fact]
    public async Task FetchingSpeaksTheProtocolTheEndpointWasSavedWith()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(ModelsFixture.CustomKey, string.Empty);

        ModelsOptions options = fixture.Options.Current;
        options.Providers[0].ProtocolKey = ModelProtocols.Anthropic;
        options.Providers[0].BaseUrl = "https://relay.example.com";

        await fixture.Options.SaveAsync(options);

        fixture.Http.Body = "{\"data\":[{\"id\":\"claude-opus-4-5\"}]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync(ModelsFixture.CustomKey, CancellationToken.None);

        Assert.True(result.Succeeded);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/v1/models", request.RequestUri?.ToString());
        Assert.True(request.Headers.Contains("x-api-key"));
    }

    [Fact]
    public async Task AnAutoEndpointListsTheOpenAIWayAndKeepsEachModelsDeclaredProtocol()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            string.Empty,
            string.Empty,
            "https://relay.example.com/v1");

        fixture.Http.Body =
            "{\"data\":[{\"id\":\"claude-opus-4-8\",\"supported_endpoint_types\":[\"anthropic\",\"openai\"]},"
            + "{\"id\":\"gpt-5.6\"}]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync(ModelsFixture.CustomKey, CancellationToken.None);

        Assert.True(result.Succeeded);

        HttpRequestMessage request = Assert.Single(fixture.Http.Requests);

        Assert.Equal("https://relay.example.com/v1/models", request.RequestUri?.ToString());

        ModelRow claude = fixture.Options.Current.Models.Single(row => row.Id == "claude-opus-4-8");
        ModelRow gpt = fixture.Options.Current.Models.Single(row => row.Id == "gpt-5.6");

        Assert.Equal(ModelProtocols.Anthropic, claude.ProtocolKey);
        Assert.Equal(string.Empty, gpt.ProtocolKey);
    }

    [Fact]
    public async Task AnEmptyCatalogNeverRetiresTheRowsThatAreAlreadyThere()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Body = "{\"data\":[]}";

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ProbeOutcome.Empty, result.Failure?.Outcome);
        Assert.False(fixture.Options.Current.Models.Single().IsRetired);
        Assert.NotEmpty(fixture.DiscoveryLog.Messages);
    }

    [Fact]
    public async Task AFetchThatLandsOnTheWebsiteHomePageSaysSoAndChangesNothing()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Body = "<!doctype html><html><head><title>Relay</title></head></html>";

        ModelFetchResult result = await fixture.Discovery.FetchAsync("deepseek", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ProbeOutcome.WebPage, result.Failure?.Outcome);
        Assert.False(fixture.Options.Current.Models.Single().IsRetired);
    }

    [Fact]
    public async Task CancellingTheFetchThrowsSoThePageCanSayItWasCanceled()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", string.Empty);

        using CancellationTokenSource source = new();
        await source.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => fixture.Discovery.FetchAsync("deepseek", source.Token));
    }
}
