using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Secrets;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Network;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Platform.Network;

public class NetworkOptionsTests : IDisposable
{
    private readonly string _root;

    public NetworkOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void MissingFileFallsBackToFollowingTheSystemProxy()
    {
        NetworkOptions options = NewStore().Current;

        Assert.Equal(ProxyMode.System, options.ProxyMode);
        Assert.Equal(NetworkOptions.DefaultRequestTimeoutSeconds, options.RequestTimeoutSeconds);
        Assert.Equal(RetryBackoff.Jitter, options.Backoff);
        Assert.True(options.BypassLocal);
        Assert.False(options.AllowUntrustedCertificates);
    }

    [Fact]
    public void OptionsFileLandsInTheMirroredSettingsZone()
    {
        string expected = Path.Combine(_root, "Framework", "Platform", "Network", "Settings", NetworkOptionsStore.FileName);

        Assert.Equal(expected, NewStore().FilePath);
        Assert.Equal(@"Platform\Network", NetworkOptionsStore.FeaturePath);
    }

    [Fact]
    public async Task SavedOptionsRoundTrip()
    {
        await NewStore().SaveAsync(new NetworkOptions
        {
            ProxyMode = ProxyMode.Manual,
            ProxyProtocol = ProxyProtocol.Socks5,
            ProxyHost = "127.0.0.1",
            ProxyPort = 1080,
            ProxyAuthentication = ProxyAuthentication.UserName,
            ProxyUserName = "读者",
            Bypass = "*.internal",
            BypassLocal = false,
            ConnectTimeoutSeconds = 5,
            RequestTimeoutSeconds = 300,
            RetryCount = 4,
            Backoff = RetryBackoff.Fixed,
            RetryDelayMilliseconds = 800,
            MaxConnectionsPerServer = 32,
            Version = HttpProtocolVersion.Http11,
            ConnectionLifetimeMinutes = 10,
            AllowUntrustedCertificates = true,
            TestUrl = "https://example.com/probe"
        });

        NetworkOptions reloaded = NewStore().Current;

        Assert.Equal(ProxyMode.Manual, reloaded.ProxyMode);
        Assert.Equal(ProxyProtocol.Socks5, reloaded.ProxyProtocol);
        Assert.Equal("127.0.0.1", reloaded.ProxyHost);
        Assert.Equal(1080, reloaded.ProxyPort);
        Assert.Equal(ProxyAuthentication.UserName, reloaded.ProxyAuthentication);
        Assert.Equal("读者", reloaded.ProxyUserName);
        Assert.Equal("*.internal", reloaded.Bypass);
        Assert.False(reloaded.BypassLocal);
        Assert.Equal(300, reloaded.RequestTimeoutSeconds);
        Assert.Equal(RetryBackoff.Fixed, reloaded.Backoff);
        Assert.Equal(HttpProtocolVersion.Http11, reloaded.Version);
        Assert.True(reloaded.AllowUntrustedCertificates);
        Assert.Equal("https://example.com/probe", reloaded.TestUrl);
    }

    [Fact]
    public async Task ChoicesAreStoredByNameSoTheFileStaysReadable()
    {
        NetworkOptionsStore store = NewStore();

        await store.SaveAsync(new NetworkOptions { ProxyProtocol = ProxyProtocol.Socks5, Backoff = RetryBackoff.Exponential });

        string text = File.ReadAllText(store.FilePath);

        Assert.Contains("Socks5", text);
        Assert.Contains("Exponential", text);
    }

    [Fact]
    public void HandEditedValuesAreCollectedBackIntoTheAllowedRange()
    {
        NetworkOptions normalized = new NetworkOptions
        {
            ProxyMode = (ProxyMode)42,
            ProxyPort = 0,
            ProxyHost = "  127.0.0.1  ",
            ConnectTimeoutSeconds = -3,
            RequestTimeoutSeconds = 99999,
            RetryCount = 88,
            RetryDelayMilliseconds = 1,
            MaxConnectionsPerServer = 9999,
            ConnectionLifetimeMinutes = 0,
            Backoff = (RetryBackoff)9,
            Version = (HttpProtocolVersion)7,
            TestUrl = "根本不是地址"
        }.Normalized();

        Assert.Equal(ProxyMode.System, normalized.ProxyMode);
        Assert.Equal(NetworkOptions.DefaultProxyPort, normalized.ProxyPort);
        Assert.Equal("127.0.0.1", normalized.ProxyHost);
        Assert.Equal(NetworkOptions.DefaultConnectTimeoutSeconds, normalized.ConnectTimeoutSeconds);
        Assert.Equal(NetworkOptions.DefaultRequestTimeoutSeconds, normalized.RequestTimeoutSeconds);
        Assert.Equal(NetworkOptions.DefaultRetryCount, normalized.RetryCount);
        Assert.Equal(NetworkOptions.DefaultRetryDelayMilliseconds, normalized.RetryDelayMilliseconds);
        Assert.Equal(NetworkOptions.DefaultMaxConnectionsPerServer, normalized.MaxConnectionsPerServer);
        Assert.Equal(NetworkOptions.DefaultConnectionLifetimeMinutes, normalized.ConnectionLifetimeMinutes);
        Assert.Equal(RetryBackoff.Jitter, normalized.Backoff);
        Assert.Equal(HttpProtocolVersion.Http20, normalized.Version);
        Assert.Equal(NetworkOptions.DefaultTestUrl, normalized.TestUrl);
    }

    [Fact]
    public void OnlyCompleteHttpAddressesCountAsAProbeTarget()
    {
        Assert.True(NetworkOptions.IsProbeUrl("https://example.com"));
        Assert.True(NetworkOptions.IsProbeUrl("  http://example.com/x  "));
        Assert.False(NetworkOptions.IsProbeUrl("example.com"));
        Assert.False(NetworkOptions.IsProbeUrl("ftp://example.com"));
        Assert.False(NetworkOptions.IsProbeUrl(string.Empty));
    }

    [Fact]
    public void TwoIdenticalOptionsCompareEqualSoTheSaveButtonCanTellThemApart()
    {
        Assert.Equal(new NetworkOptions(), new NetworkOptions());
        Assert.NotEqual(new NetworkOptions(), new NetworkOptions { RetryCount = 1 });
    }

    [Fact]
    public async Task CorruptedOptionsFileFallsBackToDefaults()
    {
        NetworkOptionsStore store = NewStore();

        await store.SaveAsync(new NetworkOptions { RetryCount = 7 });

        File.WriteAllText(store.FilePath, "坏了");
        File.WriteAllText(store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(NetworkOptions.DefaultRetryCount, NewStore().Current.RetryCount);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        NetworkOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new NetworkOptions { RetryCount = 5 }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.Equal(5, store.Current.RetryCount);
    }

    private NetworkOptionsStore NewStore()
    {
        return new NetworkOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}

public class ProxyResolutionTests
{
    [Fact]
    public void EveryChoiceInTheDropDownsCoversItsWholeEnum()
    {
        Assert.Equal(Enum.GetValues<ProxyMode>().OrderBy(value => value), ProxyModes.Choices.Select(choice => choice.Value).OrderBy(value => value));
        Assert.Equal(Enum.GetValues<ProxyProtocol>().OrderBy(value => value), ProxyProtocols.Choices.Select(choice => choice.Value).OrderBy(value => value));
        Assert.Equal(Enum.GetValues<ProxyAuthentication>().OrderBy(value => value), ProxyAuthentications.Choices.Select(choice => choice.Value).OrderBy(value => value));
        Assert.Equal(Enum.GetValues<RetryBackoff>().OrderBy(value => value), NetworkRetries.Choices.Select(choice => choice.Value).OrderBy(value => value));
        Assert.Equal(Enum.GetValues<HttpProtocolVersion>().OrderBy(value => value), HttpProtocolVersions.Choices.Select(choice => choice.Value).OrderBy(value => value));
    }

    [Fact]
    public void EveryRowCarriesADisplayName()
    {
        Assert.All(ProxyModes.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(ProxyProtocols.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(ProxyAuthentications.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(NetworkRetries.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(HttpProtocolVersions.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
    }

    [Fact]
    public void OnlyTheManualModeAsksForAServerButFollowingTheSystemStillTakesCredentials()
    {
        Assert.False(ProxyModes.NeedsServer(ProxyMode.System));
        Assert.False(ProxyModes.NeedsServer(ProxyMode.None));
        Assert.True(ProxyModes.NeedsServer(ProxyMode.Manual));

        Assert.True(ProxyModes.NeedsAuthentication(ProxyMode.System));
        Assert.False(ProxyModes.NeedsAuthentication(ProxyMode.None));
        Assert.True(ProxyModes.NeedsAuthentication(ProxyMode.Manual));
    }

    [Fact]
    public void CredentialsForTheSystemProxyOnlyComeOutInTheSystemMode()
    {
        Assert.Same(
            CredentialCache.DefaultCredentials,
            NetworkProxies.SystemCredentials(
                new NetworkOptions { ProxyMode = ProxyMode.System, ProxyAuthentication = ProxyAuthentication.Windows },
                null));

        NetworkCredential credential = Assert.IsType<NetworkCredential>(NetworkProxies.SystemCredentials(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.System,
                ProxyAuthentication = ProxyAuthentication.UserName,
                ProxyUserName = "读者"
            },
            "口令"));

        Assert.Equal("读者", credential.UserName);
        Assert.Equal("口令", credential.Password);

        Assert.Null(NetworkProxies.SystemCredentials(
            new NetworkOptions { ProxyMode = ProxyMode.System, ProxyAuthentication = ProxyAuthentication.None },
            null));

        Assert.Null(NetworkProxies.SystemCredentials(
            new NetworkOptions { ProxyMode = ProxyMode.Manual, ProxyAuthentication = ProxyAuthentication.Windows },
            null));

        Assert.Null(NetworkProxies.SystemCredentials(
            new NetworkOptions { ProxyMode = ProxyMode.None, ProxyAuthentication = ProxyAuthentication.Windows },
            null));
    }

    [Fact]
    public void TheSystemProxyIsResolvedSoTheUserCanSeeWhatFollowingTheSystemMeans()
    {
        string resolved = NetworkProxies.DescribeSystem("https://api.openai.com");

        Assert.True(
            resolved == NetworkText.SystemProxyNone
                || resolved.StartsWith(NetworkText.ModeSystem, StringComparison.Ordinal),
            $"没认出系统代理的描述：{resolved}");

        Assert.Equal(NetworkText.ModeSystem, NetworkProxies.DescribeSystem("根本不是地址"));
    }

    [Fact]
    public void OnlyTheUserNameOptionAsksForCredentials()
    {
        Assert.False(ProxyAuthentications.NeedsUserName(ProxyAuthentication.None));
        Assert.False(ProxyAuthentications.NeedsUserName(ProxyAuthentication.Windows));
        Assert.True(ProxyAuthentications.NeedsUserName(ProxyAuthentication.UserName));
    }

    [Fact]
    public void TheProtocolTableOffersExactlyTheSchemesTheRuntimeAllows()
    {
        Assert.Equal(
            ["http", "https", "socks4", "socks4a", "socks5"],
            ProxyProtocols.Table.Select(row => row.Scheme).ToArray());
    }

    [Fact]
    public async Task EveryOfferedSchemeIsOneTheRuntimeCanActuallyUse()
    {
        int dead;

        using (LoopbackServer closed = new())
        {
            dead = closed.Port;
        }

        foreach (ProxyProtocolRow row in ProxyProtocols.Table)
        {
            IWebProxy proxy = NetworkProxies.Resolve(
                new NetworkOptions
                {
                    ProxyMode = ProxyMode.Manual,
                    ProxyProtocol = row.Protocol,
                    ProxyHost = "127.0.0.1",
                    ProxyPort = dead,
                    BypassLocal = false
                },
                null)!;

            Assert.IsNotType<NotSupportedException>(await Reach(proxy));
        }

        Assert.IsType<NotSupportedException>(await Reach(new WebProxy(new Uri("socks://127.0.0.1:" + dead))));
    }

    private static async Task<Exception> Reach(IWebProxy proxy)
    {
        SocketsHttpHandler handler = new()
        {
            ConnectTimeout = TimeSpan.FromMilliseconds(120),
            UseProxy = true,
            Proxy = proxy
        };

        using HttpClient client = new(handler) { Timeout = TimeSpan.FromSeconds(5) };

        return await Assert.ThrowsAnyAsync<Exception>(
            () => client.GetAsync("http://127.0.0.1:2/", TestContext.Current.CancellationToken));
    }

    [Fact]
    public void TheProtocolDecidesTheSchemeInsteadOfBeingHardCoded()
    {
        Assert.Equal("http://127.0.0.1:7890/", Address(ProxyProtocol.Http, "127.0.0.1", 7890));
        Assert.Equal("https://127.0.0.1:8443/", Address(ProxyProtocol.Https, "127.0.0.1", 8443));
        Assert.Equal("socks4://127.0.0.1:1080/", Address(ProxyProtocol.Socks4, "127.0.0.1", 1080));
        Assert.Equal("socks4a://127.0.0.1:1080/", Address(ProxyProtocol.Socks4a, "127.0.0.1", 1080));
        Assert.Equal("socks5://127.0.0.1:1080/", Address(ProxyProtocol.Socks5, "127.0.0.1", 1080));
    }

    [Fact]
    public void AnEmptyOrBrokenHostProducesNoAddress()
    {
        Assert.Null(NetworkProxies.Address(new NetworkOptions { ProxyHost = string.Empty }));
        Assert.Null(NetworkProxies.Address(new NetworkOptions { ProxyHost = "有 空格" }));
    }

    [Fact]
    public void FollowingTheSystemAndSkippingTheProxyBothHandBackNoProxyObject()
    {
        Assert.Null(NetworkProxies.Resolve(new NetworkOptions { ProxyMode = ProxyMode.System }, null));
        Assert.Null(NetworkProxies.Resolve(new NetworkOptions { ProxyMode = ProxyMode.None }, null));
        Assert.True(NetworkProxies.UsesProxy(ProxyMode.System));
        Assert.False(NetworkProxies.UsesProxy(ProxyMode.None));
    }

    [Fact]
    public void ManualModeCarriesTheAddressAndTheCredentials()
    {
        IWebProxy proxy = Assert.IsAssignableFrom<IWebProxy>(NetworkProxies.Resolve(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.Manual,
                ProxyHost = "proxy.internal",
                ProxyPort = 3128,
                ProxyAuthentication = ProxyAuthentication.UserName,
                ProxyUserName = "读者"
            },
            "口令"));

        Assert.Equal("http://proxy.internal:3128/", proxy.GetProxy(new Uri("https://example.com"))?.ToString());

        NetworkCredential credential = Assert.IsType<NetworkCredential>(proxy.Credentials);

        Assert.Equal("读者", credential.UserName);
        Assert.Equal("口令", credential.Password);
    }

    [Fact]
    public void TheWindowsAccountOptionNeverBuildsACredentialOfItsOwn()
    {
        IWebProxy proxy = NetworkProxies.Resolve(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.Manual,
                ProxyHost = "proxy.internal",
                ProxyAuthentication = ProxyAuthentication.Windows
            },
            "不该被用到")!;

        Assert.Same(CredentialCache.DefaultCredentials, proxy.Credentials);
    }

    [Fact]
    public void TheDescriptionSaysWhatIsActuallyInEffect()
    {
        Assert.Equal(NetworkText.ModeSystem, NetworkProxies.Describe(new NetworkOptions { ProxyMode = ProxyMode.System }));
        Assert.Equal(NetworkText.ModeNone, NetworkProxies.Describe(new NetworkOptions { ProxyMode = ProxyMode.None }));
        Assert.Equal(
            "http://127.0.0.1:7890/",
            NetworkProxies.Describe(new NetworkOptions { ProxyMode = ProxyMode.Manual, ProxyHost = "127.0.0.1", ProxyPort = 7890 }));
        Assert.Equal(
            NetworkText.ValidationProxyHost,
            NetworkProxies.Describe(new NetworkOptions { ProxyMode = ProxyMode.Manual }));
    }

    private static string? Address(ProxyProtocol protocol, string host, int port)
    {
        return NetworkProxies
            .Address(new NetworkOptions { ProxyProtocol = protocol, ProxyHost = host, ProxyPort = port })
            ?.ToString();
    }
}

public class ProxyBypassTests
{
    [Fact]
    public void TheListAcceptsLinesSemicolonsAndCommasAndDropsRepeats()
    {
        Assert.Equal(
            ["localhost", "*.internal", "192.168.*"],
            ProxyBypass.Parse(" localhost \n *.internal ; 192.168.* , LOCALHOST "));

        Assert.Empty(ProxyBypass.Parse("  \n ; , "));
    }

    [Fact]
    public void WildcardsMatchWholeHostNamesCaseInsensitively()
    {
        Assert.True(ProxyBypass.Matches("*.internal", "api.internal"));
        Assert.True(ProxyBypass.Matches("*.INTERNAL", "api.internal"));
        Assert.False(ProxyBypass.Matches("*.internal", "internal.example.com"));
        Assert.True(ProxyBypass.Matches("192.168.*", "192.168.1.7"));
        Assert.True(ProxyBypass.Matches("example.com", "example.com"));
        Assert.False(ProxyBypass.Matches("example.com", "www.example.com"));
        Assert.False(ProxyBypass.Matches(string.Empty, "example.com"));
    }

    [Fact]
    public void ALeadingDotCoversTheDomainAndEverythingUnderIt()
    {
        Assert.True(ProxyBypass.Matches(".example.com", "www.example.com"));
        Assert.True(ProxyBypass.Matches(".example.com", "example.com"));
        Assert.False(ProxyBypass.Matches(".example.com", "counterexample.com"));
    }

    [Fact]
    public void LoopbackPrivateRangesAndSingleLabelHostsCountAsLocal()
    {
        Assert.True(ProxyBypass.IsLocal("localhost"));
        Assert.True(ProxyBypass.IsLocal("build-server"));
        Assert.True(ProxyBypass.IsLocal("127.0.0.1"));
        Assert.True(ProxyBypass.IsLocal("::1"));
        Assert.True(ProxyBypass.IsLocal("10.1.2.3"));
        Assert.True(ProxyBypass.IsLocal("172.16.0.1"));
        Assert.True(ProxyBypass.IsLocal("172.31.255.255"));
        Assert.True(ProxyBypass.IsLocal("192.168.1.7"));
        Assert.True(ProxyBypass.IsLocal("169.254.1.1"));
    }

    [Fact]
    public void PublicAddressesAreNotLocal()
    {
        Assert.False(ProxyBypass.IsLocal("api.openai.com"));
        Assert.False(ProxyBypass.IsLocal("8.8.8.8"));
        Assert.False(ProxyBypass.IsLocal("172.32.0.1"));
        Assert.False(ProxyBypass.IsLocal("11.0.0.1"));
    }

    [Fact]
    public void TheProxyObjectSkipsWhatTheListSaysToSkip()
    {
        IWebProxy proxy = NetworkProxies.Resolve(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.Manual,
                ProxyHost = "127.0.0.1",
                ProxyPort = 7890,
                Bypass = "*.internal",
                BypassLocal = true
            },
            null)!;

        Assert.True(proxy.IsBypassed(new Uri("https://api.internal/v1")));
        Assert.True(proxy.IsBypassed(new Uri("http://localhost:5000")));
        Assert.False(proxy.IsBypassed(new Uri("https://api.openai.com/v1")));
    }

    [Fact]
    public void TurningOffTheLocalSkipSendsLocalTrafficThroughTheProxyToo()
    {
        IWebProxy proxy = NetworkProxies.Resolve(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.Manual,
                ProxyHost = "127.0.0.1",
                ProxyPort = 7890,
                BypassLocal = false
            },
            null)!;

        Assert.False(proxy.IsBypassed(new Uri("http://localhost:5000")));
    }
}

public class NetworkRetryTests
{
    [Fact]
    public void FixedSpacingWaitsTheSameEveryTime()
    {
        Assert.Equal(500, Milliseconds(RetryBackoff.Fixed, 1, 500));
        Assert.Equal(500, Milliseconds(RetryBackoff.Fixed, 4, 500));
    }

    [Fact]
    public void DoublingStartsAtTheBaseAndGrowsFromThere()
    {
        Assert.Equal(500, Milliseconds(RetryBackoff.Exponential, 1, 500));
        Assert.Equal(1000, Milliseconds(RetryBackoff.Exponential, 2, 500));
        Assert.Equal(2000, Milliseconds(RetryBackoff.Exponential, 3, 500));
    }

    [Fact]
    public void JitterStaysWithinHalfAndOneAndAHalfOfTheDoubledValue()
    {
        Assert.Equal(250, Milliseconds(RetryBackoff.Jitter, 1, 500, 0d));
        Assert.Equal(500, Milliseconds(RetryBackoff.Jitter, 1, 500, 0.5d));
        Assert.Equal(750, Milliseconds(RetryBackoff.Jitter, 1, 500, 1d));
        Assert.Equal(750, Milliseconds(RetryBackoff.Jitter, 1, 500, 9d));
    }

    [Fact]
    public void NoBackoffEverWaitsLongerThanTheCeiling()
    {
        Assert.Equal(
            NetworkRetries.MaximumDelay,
            NetworkRetries.Delay(RetryBackoff.Exponential, 10, NetworkOptions.MaximumRetryDelayMilliseconds, 0d));
    }

    [Fact]
    public void OnlyTheTransientStatusCodesCountAsWorthRetrying()
    {
        Assert.True(NetworkRetries.IsRetryable(HttpStatusCode.TooManyRequests));
        Assert.True(NetworkRetries.IsRetryable(HttpStatusCode.ServiceUnavailable));
        Assert.True(NetworkRetries.IsRetryable(HttpStatusCode.RequestTimeout));
        Assert.False(NetworkRetries.IsRetryable(HttpStatusCode.OK));
        Assert.False(NetworkRetries.IsRetryable(HttpStatusCode.NotFound));
        Assert.False(NetworkRetries.IsRetryable(HttpStatusCode.Unauthorized));
    }

    [Fact]
    public void RetryAfterIsReadAsSecondsOrAsADateAndNeverGoesNegative()
    {
        DateTimeOffset now = new(2026, 8, 28, 9, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromSeconds(3), Advised("3", now));
        Assert.Equal(TimeSpan.Zero, Advised("0", now));
        Assert.Equal(TimeSpan.FromMinutes(1), Advised(now.AddMinutes(1).ToString("R"), now));
        Assert.Equal(TimeSpan.Zero, Advised(now.AddMinutes(-1).ToString("R"), now));
        Assert.Null(Advised(null, now));
        Assert.Null(Advised("根本不是数字", now));
    }

    [Fact]
    public void RequestsWithMemoryBackedContentCanBeSentAgain()
    {
        Assert.True(NetworkRetries.CanReplay(new HttpRequestMessage(HttpMethod.Get, "https://example.com")));
        Assert.True(NetworkRetries.CanReplay(new HttpRequestMessage(HttpMethod.Post, "https://example.com")
        {
            Content = new StringContent("{}")
        }));
        Assert.False(NetworkRetries.CanReplay(new HttpRequestMessage(HttpMethod.Post, "https://example.com")
        {
            Content = new StreamContent(new MemoryStream([1, 2, 3]))
        }));
    }

    [Fact]
    public void ReplayKeepsTheMethodAddressHeadersAndBody()
    {
        HttpRequestMessage original = new(HttpMethod.Post, "https://example.com/v1")
        {
            Content = new StringContent("{}")
        };

        original.Headers.TryAddWithoutValidation("X-Test", "1");

        HttpRequestMessage copy = NetworkRetries.Replay(original);

        Assert.Equal(HttpMethod.Post, copy.Method);
        Assert.Equal(original.RequestUri, copy.RequestUri);
        Assert.Same(original.Content, copy.Content);
        Assert.Equal("1", Assert.Single(copy.Headers.GetValues("X-Test")));
    }

    private static double Milliseconds(RetryBackoff kind, int attempt, int baseMilliseconds, double jitter = 0d)
    {
        return NetworkRetries.Delay(kind, attempt, baseMilliseconds, jitter).TotalMilliseconds;
    }

    private static TimeSpan? Advised(string? header, DateTimeOffset now)
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests);

        if (header is not null)
        {
            response.Headers.TryAddWithoutValidation("Retry-After", header);
        }

        return NetworkRetries.Advised(response, now);
    }
}

public class RetryHandlerTests
{
    [Fact]
    public async Task ATransientStatusIsRetriedUntilItSucceeds()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.ServiceUnavailable).Reply(HttpStatusCode.TooManyRequests).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 3);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, stub.Requests.Count);
    }

    [Fact]
    public async Task RetryingStopsAtTheConfiguredCount()
    {
        StubHttpHandler stub = new();

        for (int index = 0; index < 6; index++)
        {
            stub.Reply(HttpStatusCode.ServiceUnavailable);
        }

        using HttpClient client = Client(stub, 2);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(3, stub.Requests.Count);
    }

    [Fact]
    public async Task APermanentStatusIsHandedBackWithoutRetrying()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.NotFound).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 3);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task ZeroAttemptsMeansTheRequestGoesOutExactlyOnce()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.ServiceUnavailable).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 0);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task ConnectionFailuresAreRetriedAndTheLastOneIsThrown()
    {
        StubHttpHandler stub = new();

        stub.Fail().Fail().Fail();

        using HttpClient client = Client(stub, 2);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            client.GetAsync("https://example.com", TestContext.Current.CancellationToken));

        Assert.Equal(3, stub.Requests.Count);
    }

    [Fact]
    public async Task AConnectionFailureThatLaterRecoversNeverReachesTheCaller()
    {
        StubHttpHandler stub = new();

        stub.Fail().Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 2);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, stub.Requests.Count);
    }

    [Fact]
    public async Task RetryAfterIsObeyedInsteadOfTheComputedBackoff()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.TooManyRequests, "0").Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 2, RetryBackoff.Fixed, 30000);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, stub.Requests.Count);
    }

    [Fact]
    public async Task RetryAfterBeyondTheCeilingGivesTheAnswerBackInsteadOfWaiting()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.TooManyRequests, "3600").Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 3);

        HttpResponseMessage response = await client.GetAsync("https://example.com", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public async Task AStreamBodyOfKnownLengthIsBufferedAndRetriedWithTheSameBytes()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.TooManyRequests).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 3);
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.com")
        {
            Content = new StreamContent(new MemoryStream([1, 2, 3]))
        };

        HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, stub.Requests.Count);
        Assert.Equal([[1, 2, 3], [1, 2, 3]], stub.Bodies);
    }

    [Fact]
    public async Task ABodyOfUnknownLengthIsNeverSentTwice()
    {
        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.ServiceUnavailable).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 3);
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.com")
        {
            Content = new StreamContent(new UnmeasuredStream([1, 2, 3]))
        };

        HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Single(stub.Requests);
    }

    [Fact]
    public void ABodyBeyondTheReplayCeilingIsNotBuffered()
    {
        using HttpRequestMessage oversized = new(HttpMethod.Post, "https://example.com")
        {
            Content = new DeclaredLengthContent(NetworkRetries.MaximumReplayBytes + 1)
        };

        using HttpRequestMessage allowed = new(HttpMethod.Post, "https://example.com")
        {
            Content = new DeclaredLengthContent(NetworkRetries.MaximumReplayBytes)
        };

        Assert.False(NetworkRetries.CanBuffer(oversized));
        Assert.True(NetworkRetries.CanBuffer(allowed));
    }

    private sealed class UnmeasuredStream : MemoryStream
    {
        public UnmeasuredStream(byte[] buffer)
            : base(buffer)
        {
        }

        public override bool CanSeek => false;
    }

    private sealed class DeclaredLengthContent : HttpContent
    {
        private readonly long _length;

        public DeclaredLengthContent(long length)
        {
            _length = length;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return Task.CompletedTask;
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;

            return true;
        }
    }

    [Fact]
    public async Task CancellingDuringABackoffStopsTheRetries()
    {
        using CancellationTokenSource cancellation = new();

        StubHttpHandler stub = new();

        stub.Reply(HttpStatusCode.ServiceUnavailable).Reply(HttpStatusCode.OK);

        using HttpClient client = Client(stub, 5, RetryBackoff.Fixed, 5000);

        Task<HttpResponseMessage> pending = client.GetAsync("https://example.com", cancellation.Token);

        await Task.Delay(80, TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Assert.Single(stub.Requests);
    }

    private static HttpClient Client(StubHttpHandler stub, int count, RetryBackoff backoff = RetryBackoff.Fixed, int delay = 1)
    {
        return new HttpClient(new RetryHandler(count, backoff, delay, NullLogger.Instance) { InnerHandler = stub });
    }
}

public class SecretProtectorTests
{
    private readonly SecretProtector _protector = new(NullLogger<SecretProtector>.Instance);

    [Fact]
    public void APasswordSurvivesTheRoundTripWithoutAppearingInTheCipher()
    {
        Assert.True(_protector.TryProtect("口令-secret", out string cipher));
        Assert.DoesNotContain("secret", cipher);
        Assert.True(_protector.TryUnprotect(cipher, out string plain));
        Assert.Equal("口令-secret", plain);
    }

    [Fact]
    public void AnEmptyPasswordStaysEmptyInsteadOfBecomingCiphertext()
    {
        Assert.True(_protector.TryProtect(string.Empty, out string cipher));
        Assert.Equal(string.Empty, cipher);
        Assert.True(_protector.TryUnprotect(string.Empty, out string plain));
        Assert.Equal(string.Empty, plain);
    }

    [Fact]
    public void GarbageCipherTextFailsWithoutThrowing()
    {
        Assert.False(_protector.TryUnprotect("根本不是密文", out string plain));
        Assert.Equal(string.Empty, plain);

        Assert.False(_protector.TryUnprotect(Convert.ToBase64String([1, 2, 3, 4]), out plain));
        Assert.Equal(string.Empty, plain);
    }

    [Fact]
    public void TheSameTextEncryptsToSomethingDifferentEveryTime()
    {
        _protector.TryProtect("口令", out string first);
        _protector.TryProtect("口令", out string second);

        Assert.NotEqual(first, second);
    }
}

public class HttpProtocolVersionTests
{
    [Fact]
    public void TheTableMapsEveryChoiceToARealProtocolVersion()
    {
        Assert.Equal(HttpVersion.Version11, HttpProtocolVersions.Resolve(HttpProtocolVersion.Http11));
        Assert.Equal(HttpVersion.Version20, HttpProtocolVersions.Resolve(HttpProtocolVersion.Http20));
    }

    [Fact]
    public void AnUnknownStoredValueFallsBackToTheVersionThatWorksEverywhere()
    {
        Assert.Equal(HttpVersion.Version11, HttpProtocolVersions.Resolve((HttpProtocolVersion)9));
        Assert.Equal(HttpProtocolVersion.Http20, new NetworkOptions { Version = (HttpProtocolVersion)9 }.Normalized().Version);
    }
}

public class NetworkClientTests : IDisposable
{
    private readonly string _root;

    private readonly NetworkOptionsStore _store;

    private readonly NetworkClient _client;

    public NetworkClientTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new NetworkOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
        _client = new NetworkClient(_store, new SecretProtector(NullLogger<SecretProtector>.Instance), NullLogger<NetworkClient>.Instance);
    }

    public void Dispose()
    {
        _client.Dispose();

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void TheClientCarriesTheStoredTimeoutVersionAndUserAgent()
    {
        using HttpClient client = _client.Create();

        Assert.Equal(TimeSpan.FromSeconds(NetworkOptions.DefaultRequestTimeoutSeconds), client.Timeout);
        Assert.Equal(HttpVersion.Version20, client.DefaultRequestVersion);
        Assert.Equal(HttpVersionPolicy.RequestVersionOrLower, client.DefaultVersionPolicy);
        Assert.NotEmpty(client.DefaultRequestHeaders.UserAgent.ToString());
    }

    [Fact]
    public async Task TheNextClientPicksUpSavedSettingsOnlyAfterTheOldPipelineIsDropped()
    {
        using HttpClient before = _client.Create();

        await _store.SaveAsync(new NetworkOptions { RequestTimeoutSeconds = 7, Version = HttpProtocolVersion.Http11 });

        using HttpClient stale = _client.Create();

        Assert.Equal(before.Timeout, stale.Timeout);

        _client.Invalidate();

        using HttpClient after = _client.Create();

        Assert.Equal(TimeSpan.FromSeconds(7), after.Timeout);
        Assert.Equal(HttpVersion.Version11, after.DefaultRequestVersion);
    }

    [Fact]
    public void AProbeClientUsesTheValuesHandedToItInsteadOfWhatIsStored()
    {
        using HttpClient client = _client.CreateFor(
            new NetworkOptions { RequestTimeoutSeconds = 3, Version = HttpProtocolVersion.Http11 },
            null);

        Assert.Equal(TimeSpan.FromSeconds(3), client.Timeout);
        Assert.Equal(HttpVersion.Version11, client.DefaultRequestVersion);
        Assert.Equal(TimeSpan.FromSeconds(NetworkOptions.DefaultRequestTimeoutSeconds), _client.Create().Timeout);
    }

    [Fact]
    public async Task AnUnreadableTestAddressNeverOpensAConnection()
    {
        NetworkProbe probe = new(_client, NullLogger<NetworkProbe>.Instance);

        NetworkProbeResult result = await probe.RunAsync(
            new NetworkOptions { TestUrl = "根本不是地址" } with { },
            string.Empty,
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal(NetworkText.ValidationTestUrl, result.Failure);
        Assert.Equal(NetworkText.ProbeFailed(NetworkText.ValidationTestUrl), result.Describe());
    }

    [Fact]
    public async Task ARealRequestGoesOutThroughThePipelineAndComesBackMeasured()
    {
        using LoopbackServer server = new(200);

        NetworkProbe probe = new(_client, NullLogger<NetworkProbe>.Instance);

        NetworkProbeResult result = await probe.RunAsync(
            new NetworkOptions { ProxyMode = ProxyMode.None, TestUrl = server.Url },
            string.Empty,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(200, result.Status);
        Assert.Equal(1, server.Requests);
        Assert.Null(server.Stopped);
    }

    [Fact]
    public async Task ATransientFailureOnTheWireIsRetriedWithoutTheCallerSeeingIt()
    {
        using LoopbackServer server = new(503, 503, 200);

        NetworkProbe probe = new(_client, NullLogger<NetworkProbe>.Instance);

        NetworkProbeResult result = await probe.RunAsync(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.None,
                RetryCount = 2,
                Backoff = RetryBackoff.Fixed,
                RetryDelayMilliseconds = NetworkOptions.MinimumRetryDelayMilliseconds,
                TestUrl = server.Url
            },
            string.Empty,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(200, result.Status);
        Assert.Equal(3, server.Requests);
    }

    [Fact]
    public async Task RunningOutOfAttemptsHandsTheLastStatusBack()
    {
        using LoopbackServer server = new(503, 503, 503);

        NetworkProbe probe = new(_client, NullLogger<NetworkProbe>.Instance);

        NetworkProbeResult result = await probe.RunAsync(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.None,
                RetryCount = 1,
                Backoff = RetryBackoff.Fixed,
                RetryDelayMilliseconds = NetworkOptions.MinimumRetryDelayMilliseconds,
                TestUrl = server.Url
            },
            string.Empty,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.Equal(503, result.Status);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task ARefusedConnectionBecomesAReadableFailureInsteadOfAnException()
    {
        int port;

        using (LoopbackServer server = new())
        {
            port = server.Port;
        }

        NetworkProbe probe = new(_client, NullLogger<NetworkProbe>.Instance);

        NetworkProbeResult result = await probe.RunAsync(
            new NetworkOptions
            {
                ProxyMode = ProxyMode.None,
                RetryCount = 0,
                TestUrl = "http://127.0.0.1:" + port + "/probe"
            },
            string.Empty,
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Failure));
    }

    [Fact]
    public async Task AStreamingClientCarriesNoTimeoutSoLongResponsesAreNotCutOff()
    {
        await _store.SaveAsync(new NetworkOptions { ProxyMode = ProxyMode.None });

        _client.Invalidate();

        using HttpClient streaming = _client.CreateStreaming();
        using HttpClient plain = _client.Create();

        Assert.Equal(System.Threading.Timeout.InfiniteTimeSpan, streaming.Timeout);
        Assert.Equal(TimeSpan.FromSeconds(NetworkOptions.DefaultRequestTimeoutSeconds), plain.Timeout);
    }

    [Fact]
    public async Task AStreamingClientStillGoesThroughTheSamePipeline()
    {
        await _store.SaveAsync(new NetworkOptions { ProxyMode = ProxyMode.None });

        _client.Invalidate();

        using LoopbackServer server = new(200);
        using HttpClient streaming = _client.CreateStreaming();

        using HttpResponseMessage response = await streaming.GetAsync(
            server.Url,
            HttpCompletionOption.ResponseHeadersRead,
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task CookiesFromOneReplyAreNotHandedBackOnTheNextRequest()
    {
        await _store.SaveAsync(new NetworkOptions { ProxyMode = ProxyMode.None });

        _client.Invalidate();

        using LoopbackServer server = new(200, 200) { SendsCookie = true };

        using (HttpClient first = _client.Create())
        {
            using HttpResponseMessage ignored = await first.GetAsync(server.Url, TestContext.Current.CancellationToken);
        }

        using (HttpClient second = _client.Create())
        {
            using HttpResponseMessage ignored = await second.GetAsync(server.Url, TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, server.Requests);
        Assert.All(server.Heads, head => Assert.DoesNotContain("Cookie:", head, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task EveryRequestCarriesTheUserAgentOnTheWire()
    {
        await _store.SaveAsync(new NetworkOptions { ProxyMode = ProxyMode.None });

        _client.Invalidate();

        using LoopbackServer server = new(200);

        using (HttpClient client = _client.Create())
        {
            using HttpResponseMessage ignored = await client.GetAsync(server.Url, TestContext.Current.CancellationToken);
        }

        Assert.Contains("User-Agent: TianYan", Assert.Single(server.Heads), StringComparison.Ordinal);
    }
}

public class NetworkViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly NetworkOptionsStore _store;

    private readonly NetworkClient _client;

    private readonly NetworkService _service;

    private readonly RecordingNetworkProbe _probe = new();

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingNotifier _notifier = new();

    public NetworkViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new NetworkOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
        _client = new NetworkClient(_store, Protector, NullLogger<NetworkClient>.Instance);
        _service = new NetworkService(_store, _client, Protector, NullLogger<NetworkService>.Instance);
    }

    private static SecretProtector Protector => new(NullLogger<SecretProtector>.Instance);

    public void Dispose()
    {
        _client.Dispose();

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void SaveIsDisabledUntilSomethingChanges()
    {
        NetworkViewModel viewModel = Create();

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Null(viewModel.Validation);

        viewModel.RetryCount = 5;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
    }

    [Fact]
    public void EachKindOfBadValueExplainsItselfAndBlocksSaving()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        Assert.Equal(NetworkText.ValidationProxyHost, viewModel.Validation);

        viewModel.ProxyHost = "127.0.0.1";
        Assert.Null(viewModel.Validation);

        viewModel.ProxyPort = 0;
        Assert.Equal(NetworkText.ValidationProxyPort, viewModel.Validation);
        viewModel.ProxyPort = 7890;

        viewModel.RequestTimeoutSeconds = 5;
        viewModel.ConnectTimeoutSeconds = 10;
        Assert.Equal(NetworkText.ValidationTimeout, viewModel.Validation);
        viewModel.RequestTimeoutSeconds = 100;

        viewModel.RetryDelayMilliseconds = 1;
        Assert.Equal(NetworkText.ValidationRetry, viewModel.Validation);
        viewModel.RetryDelayMilliseconds = 500;

        viewModel.MaxConnectionsPerServer = 0;
        Assert.Equal(NetworkText.ValidationConnection, viewModel.Validation);
        viewModel.MaxConnectionsPerServer = 10;

        viewModel.TestUrl = "根本不是地址";
        Assert.Equal(NetworkText.ValidationTestUrl, viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SavingPersistsAndTellsTheUserWhatTheProxyIsNow()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.ProxyProtocol = ProxyProtocol.Socks5;
        viewModel.ProxyHost = "127.0.0.1";
        viewModel.ProxyPort = 1080;

        await viewModel.SaveCommand.ExecuteAsync(null);

        NetworkOptions reloaded = NewStore().Current;

        Assert.Equal(ProxyMode.Manual, reloaded.ProxyMode);
        Assert.Equal(ProxyProtocol.Socks5, reloaded.ProxyProtocol);
        Assert.Equal(1080, reloaded.ProxyPort);
        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(NotificationLevel.Success, Assert.Single(_notifier.Shown).Level);
    }

    [Fact]
    public async Task TheProxyPasswordIsEncryptedOnDiskAndComesBackOnRefresh()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.ProxyHost = "proxy.internal";
        viewModel.ProxyAuthentication = ProxyAuthentication.UserName;
        viewModel.ProxyUserName = "读者";
        viewModel.Password = "口令-secret";

        await viewModel.SaveCommand.ExecuteAsync(null);

        string text = File.ReadAllText(_store.FilePath);

        Assert.DoesNotContain("secret", text);
        Assert.NotEqual(string.Empty, NewStore().Current.ProxyPasswordCipher);

        NetworkViewModel reopened = Create();

        Assert.Equal(string.Empty, reopened.Password);

        await reopened.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("口令-secret", reopened.Password);
        Assert.False(reopened.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ResetRestoresDefaultsWithoutSaving()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.RetryCount = 9;
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(ProxyMode.System, viewModel.ProxyMode);
        Assert.Equal(NetworkOptions.DefaultRetryCount, viewModel.RetryCount);
        Assert.Equal(FormText.StatusReset, viewModel.Status);
        Assert.Equal(ProxyMode.System, NewStore().Current.ProxyMode);
    }

    [Fact]
    public void TheServerAndCredentialFieldsOnlyLightUpWhenTheyMatter()
    {
        NetworkViewModel viewModel = Create();

        Assert.False(viewModel.ShowsServer);
        Assert.False(viewModel.ShowsUserName);

        viewModel.ProxyMode = ProxyMode.Manual;

        Assert.True(viewModel.ShowsServer);
        Assert.False(viewModel.ShowsUserName);

        viewModel.ProxyAuthentication = ProxyAuthentication.UserName;

        Assert.True(viewModel.ShowsUserName);

        viewModel.ProxyMode = ProxyMode.None;

        Assert.False(viewModel.ShowsUserName);
        Assert.False(viewModel.ShowsServer);
    }

    [Fact]
    public void TheEffectiveProxyFollowsTheUnsavedEdits()
    {
        NetworkViewModel viewModel = Create();

        Assert.Equal(NetworkText.ModeSystem, viewModel.EffectiveProxy);

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.ProxyHost = "127.0.0.1";
        viewModel.ProxyPort = 7890;

        Assert.Equal("http://127.0.0.1:7890/", viewModel.EffectiveProxy);
    }

    [Fact]
    public async Task TestingUsesWhatIsOnThePageInsteadOfWhatIsSaved()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.ProxyHost = "127.0.0.1";
        viewModel.ProxyPort = 7890;
        viewModel.Password = "口令";

        await viewModel.TestCommand.ExecuteAsync(null);

        NetworkOptions used = Assert.Single(_probe.Runs);

        Assert.Equal(ProxyMode.Manual, used.ProxyMode);
        Assert.Equal(7890, used.ProxyPort);
        Assert.Equal("口令", Assert.Single(_probe.Passwords));
        Assert.Equal(ProxyMode.System, NewStore().Current.ProxyMode);
    }

    [Fact]
    public async Task TheTestResultBecomesTheStatusLine()
    {
        NetworkViewModel viewModel = Create();

        _probe.Result = new NetworkProbeResult(true, 204, 37, string.Empty);

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Equal(NetworkText.ProbeSucceeded(204, 37), viewModel.Status);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task CancellingTheTestSaysSoInsteadOfThrowing()
    {
        NetworkViewModel viewModel = Create();

        _probe.Cancels = true;

        await viewModel.TestCommand.ExecuteAsync(null);

        Assert.Equal(NetworkText.StatusTestCanceled, viewModel.Status);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsTheSettingsFolder()
    {
        NetworkViewModel viewModel = Create();

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_store.DirectoryPath, Assert.Single(_shell.Opened));
        Assert.Equal(_store.FilePath, viewModel.OptionsFilePath);
    }

    [Fact]
    public async Task TurningOffPasswordAuthenticationWipesTheStoredCipher()
    {
        NetworkViewModel viewModel = Create();

        viewModel.ProxyMode = ProxyMode.Manual;
        viewModel.ProxyHost = "proxy.internal";
        viewModel.ProxyAuthentication = ProxyAuthentication.UserName;
        viewModel.ProxyUserName = "读者";
        viewModel.Password = "口令";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.NotEqual(string.Empty, NewStore().Current.ProxyPasswordCipher);

        viewModel.ProxyAuthentication = ProxyAuthentication.None;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, NewStore().Current.ProxyPasswordCipher);
    }

    [Fact]
    public void FollowingTheSystemStillOffersTheCredentialFields()
    {
        NetworkViewModel viewModel = Create();

        Assert.False(viewModel.ShowsServer);
        Assert.True(viewModel.ShowsAuthentication);
        Assert.False(viewModel.ShowsUserName);

        viewModel.ProxyAuthentication = ProxyAuthentication.UserName;

        Assert.True(viewModel.ShowsUserName);

        viewModel.ProxyMode = ProxyMode.None;

        Assert.False(viewModel.ShowsAuthentication);
        Assert.False(viewModel.ShowsUserName);
    }

    [Fact]
    public async Task ComingBackToThePageKeepsWhatWasTypedButNotSaved()
    {
        NetworkViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        int timeout = viewModel.ConnectTimeoutSeconds + 1;

        viewModel.ConnectTimeoutSeconds = timeout;
        viewModel.Password = "还没保存的口令";

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(timeout, viewModel.ConnectTimeoutSeconds);
        Assert.Equal("还没保存的口令", viewModel.Password);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
    }

    [Fact]
    public async Task ComingBackWithNothingTypedShowsWhatWasSavedElsewhere()
    {
        NetworkViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        NetworkViewModel other = Create();

        await other.RefreshCommand.ExecuteAsync(null);

        other.RetryCount = viewModel.RetryCount == 0 ? 1 : 0;

        await other.SaveCommand.ExecuteAsync(null);
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(other.RetryCount, viewModel.RetryCount);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(string.Empty, viewModel.Status);
    }

    [Fact]
    public async Task FollowingTheSystemSaysWhatTheSystemActuallyResolvesTo()
    {
        NetworkViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(NetworkProxies.DescribeSystem(viewModel.TestUrl), viewModel.EffectiveProxy);
    }

    private NetworkViewModel Create()
    {
        return new NetworkViewModel(_service, _store, _probe, _shell, _notifier);
    }

    private NetworkOptionsStore NewStore()
    {
        return new NetworkOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}
