using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Platform.Network;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(NetworkOptions))]
internal sealed partial class NetworkOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<ProxyMode>))]
public enum ProxyMode
{
    System,
    None,
    Manual
}

[JsonConverter(typeof(JsonStringEnumConverter<ProxyProtocol>))]
public enum ProxyProtocol
{
    Http,
    Https,
    Socks4,
    Socks4a,
    Socks5
}

[JsonConverter(typeof(JsonStringEnumConverter<ProxyAuthentication>))]
public enum ProxyAuthentication
{
    None,
    Windows,
    UserName
}

[JsonConverter(typeof(JsonStringEnumConverter<RetryBackoff>))]
public enum RetryBackoff
{
    Fixed,
    Exponential,
    Jitter
}

[JsonConverter(typeof(JsonStringEnumConverter<HttpProtocolVersion>))]
public enum HttpProtocolVersion
{
    Http11,
    Http20
}

public sealed record NetworkOptions
{
    public const int DefaultProxyPort = 8080;

    public const int DefaultConnectTimeoutSeconds = 10;

    public const int DefaultRequestTimeoutSeconds = 100;

    public const int DefaultRetryCount = 2;

    public const int DefaultRetryDelayMilliseconds = 500;

    public const int DefaultMaxConnectionsPerServer = 10;

    public const int DefaultConnectionLifetimeMinutes = 2;

    public const string DefaultTestUrl = "https://www.microsoft.com";

    public const int MinimumPort = 1;

    public const int MaximumPort = 65535;

    public const int MinimumTimeoutSeconds = 1;

    public const int MaximumTimeoutSeconds = 3600;

    public const int MinimumRetryCount = 0;

    public const int MaximumRetryCount = 10;

    public const int MinimumRetryDelayMilliseconds = 100;

    public const int MaximumRetryDelayMilliseconds = 60000;

    public const int MinimumConnections = 1;

    public const int MaximumConnections = 256;

    public const int MinimumLifetimeMinutes = 1;

    public const int MaximumLifetimeMinutes = 1440;

    public ProxyMode ProxyMode { get; set; } = ProxyMode.System;

    public ProxyProtocol ProxyProtocol { get; set; } = ProxyProtocol.Http;

    public string ProxyHost { get; set; } = string.Empty;

    public int ProxyPort { get; set; } = DefaultProxyPort;

    public ProxyAuthentication ProxyAuthentication { get; set; } = ProxyAuthentication.None;

    public string ProxyUserName { get; set; } = string.Empty;

    public string ProxyPasswordCipher { get; set; } = string.Empty;

    public string Bypass { get; set; } = string.Empty;

    public bool BypassLocal { get; set; } = true;

    public int ConnectTimeoutSeconds { get; set; } = DefaultConnectTimeoutSeconds;

    public int RequestTimeoutSeconds { get; set; } = DefaultRequestTimeoutSeconds;

    public int RetryCount { get; set; } = DefaultRetryCount;

    public RetryBackoff Backoff { get; set; } = RetryBackoff.Jitter;

    public int RetryDelayMilliseconds { get; set; } = DefaultRetryDelayMilliseconds;

    public int MaxConnectionsPerServer { get; set; } = DefaultMaxConnectionsPerServer;

    public HttpProtocolVersion Version { get; set; } = HttpProtocolVersion.Http20;

    public int ConnectionLifetimeMinutes { get; set; } = DefaultConnectionLifetimeMinutes;

    public bool AllowUntrustedCertificates { get; set; }

    public string TestUrl { get; set; } = DefaultTestUrl;

    public NetworkOptions Normalized()
    {
        return new NetworkOptions
        {
            ProxyMode = Enum.IsDefined(ProxyMode) ? ProxyMode : ProxyMode.System,
            ProxyProtocol = Enum.IsDefined(ProxyProtocol) ? ProxyProtocol : ProxyProtocol.Http,
            ProxyHost = ProxyHost.Trim(),
            ProxyPort = Clamp(ProxyPort, MinimumPort, MaximumPort, DefaultProxyPort),
            ProxyAuthentication = Enum.IsDefined(ProxyAuthentication) ? ProxyAuthentication : ProxyAuthentication.None,
            ProxyUserName = ProxyUserName.Trim(),
            ProxyPasswordCipher = ProxyPasswordCipher.Trim(),
            Bypass = Bypass.Trim(),
            BypassLocal = BypassLocal,
            ConnectTimeoutSeconds = Clamp(ConnectTimeoutSeconds, MinimumTimeoutSeconds, MaximumTimeoutSeconds, DefaultConnectTimeoutSeconds),
            RequestTimeoutSeconds = Clamp(RequestTimeoutSeconds, MinimumTimeoutSeconds, MaximumTimeoutSeconds, DefaultRequestTimeoutSeconds),
            RetryCount = Clamp(RetryCount, MinimumRetryCount, MaximumRetryCount, DefaultRetryCount),
            Backoff = Enum.IsDefined(Backoff) ? Backoff : RetryBackoff.Jitter,
            RetryDelayMilliseconds = Clamp(RetryDelayMilliseconds, MinimumRetryDelayMilliseconds, MaximumRetryDelayMilliseconds, DefaultRetryDelayMilliseconds),
            MaxConnectionsPerServer = Clamp(MaxConnectionsPerServer, MinimumConnections, MaximumConnections, DefaultMaxConnectionsPerServer),
            Version = Enum.IsDefined(Version) ? Version : HttpProtocolVersion.Http20,
            ConnectionLifetimeMinutes = Clamp(ConnectionLifetimeMinutes, MinimumLifetimeMinutes, MaximumLifetimeMinutes, DefaultConnectionLifetimeMinutes),
            AllowUntrustedCertificates = AllowUntrustedCertificates,
            TestUrl = IsProbeUrl(TestUrl) ? TestUrl.Trim() : DefaultTestUrl
        };
    }

    public static bool IsProbeUrl(string value)
    {
        return Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? url)
            && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);
    }

    private static int Clamp(int value, int minimum, int maximum, int fallback)
    {
        if (value < minimum || value > maximum)
        {
            return Math.Clamp(fallback, minimum, maximum);
        }

        return value;
    }
}

public sealed class NetworkOptionsStore
{
    public const string FeaturePath = @"Platform\Network";

    public const string FileName = "网络.json";

    private static readonly JsonTypeInfo<NetworkOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<NetworkOptions>(NetworkOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private NetworkOptions _current;

    public NetworkOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new NetworkOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public NetworkOptions Current => _current;

    public async Task SaveAsync(NetworkOptions options)
    {
        NetworkOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }
}
