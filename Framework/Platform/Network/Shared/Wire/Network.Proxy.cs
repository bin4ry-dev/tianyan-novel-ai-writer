using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Enumeration;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using TY.Framework.UI.Controls;

namespace TY.Framework.Platform.Network;

public sealed record ProxyModeRow(ProxyMode Mode, string Name, bool NeedsServer, bool NeedsAuthentication);

public static class ProxyModes
{
    public static IReadOnlyList<ProxyModeRow> Table { get; } =
    [
        new ProxyModeRow(ProxyMode.System, NetworkText.ModeSystem, false, true),
        new ProxyModeRow(ProxyMode.None, NetworkText.ModeNone, false, false),
        new ProxyModeRow(ProxyMode.Manual, NetworkText.ModeManual, true, true)
    ];

    public static IReadOnlyList<Choice<ProxyMode>> Choices { get; } =
        [.. Table.Select(row => new Choice<ProxyMode>(row.Name, row.Mode))];

    public static ProxyModeRow Find(ProxyMode mode)
    {
        return Table.FirstOrDefault(row => row.Mode == mode) ?? Table[0];
    }

    public static string Describe(ProxyMode mode)
    {
        return Find(mode).Name;
    }

    public static bool NeedsServer(ProxyMode mode)
    {
        return Find(mode).NeedsServer;
    }

    public static bool NeedsAuthentication(ProxyMode mode)
    {
        return Find(mode).NeedsAuthentication;
    }
}

public sealed record ProxyProtocolRow(ProxyProtocol Protocol, string Name, string Scheme);

public static class ProxyProtocols
{
    public static IReadOnlyList<ProxyProtocolRow> Table { get; } =
    [
        new ProxyProtocolRow(ProxyProtocol.Http, NetworkText.ProtocolHttp, "http"),
        new ProxyProtocolRow(ProxyProtocol.Https, NetworkText.ProtocolHttps, "https"),
        new ProxyProtocolRow(ProxyProtocol.Socks4, NetworkText.ProtocolSocks4, "socks4"),
        new ProxyProtocolRow(ProxyProtocol.Socks4a, NetworkText.ProtocolSocks4a, "socks4a"),
        new ProxyProtocolRow(ProxyProtocol.Socks5, NetworkText.ProtocolSocks5, "socks5")
    ];

    public static IReadOnlyList<Choice<ProxyProtocol>> Choices { get; } =
        [.. Table.Select(row => new Choice<ProxyProtocol>(row.Name, row.Protocol))];

    public static ProxyProtocolRow Find(ProxyProtocol protocol)
    {
        return Table.FirstOrDefault(row => row.Protocol == protocol) ?? Table[0];
    }

    public static string Scheme(ProxyProtocol protocol)
    {
        return Find(protocol).Scheme;
    }
}

public sealed record ProxyAuthenticationRow(ProxyAuthentication Authentication, string Name, bool NeedsUserName);

public static class ProxyAuthentications
{
    public static IReadOnlyList<ProxyAuthenticationRow> Table { get; } =
    [
        new ProxyAuthenticationRow(ProxyAuthentication.None, NetworkText.AuthNone, false),
        new ProxyAuthenticationRow(ProxyAuthentication.Windows, NetworkText.AuthWindows, false),
        new ProxyAuthenticationRow(ProxyAuthentication.UserName, NetworkText.AuthUserName, true)
    ];

    public static IReadOnlyList<Choice<ProxyAuthentication>> Choices { get; } =
        [.. Table.Select(row => new Choice<ProxyAuthentication>(row.Name, row.Authentication))];

    public static ProxyAuthenticationRow Find(ProxyAuthentication authentication)
    {
        return Table.FirstOrDefault(row => row.Authentication == authentication) ?? Table[0];
    }

    public static bool NeedsUserName(ProxyAuthentication authentication)
    {
        return Find(authentication).NeedsUserName;
    }
}

public static class ProxyBypass
{
    private static readonly char[] Separators = ['\r', '\n', ';', ','];

    public static string[] Parse(string raw)
    {
        return
        [
            .. raw
                .Split(Separators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
        ];
    }

    public static bool Matches(string pattern, string host)
    {
        if (pattern.Length == 0 || host.Length == 0)
        {
            return false;
        }

        if (pattern[0] == '.')
        {
            return host.EndsWith(pattern, StringComparison.OrdinalIgnoreCase)
                || host.Equals(pattern[1..], StringComparison.OrdinalIgnoreCase);
        }

        return FileSystemName.MatchesSimpleExpression(pattern, host, true);
    }

    public static bool IsLocal(string host)
    {
        if (host.Length == 0)
        {
            return true;
        }

        if (IPAddress.TryParse(host, out IPAddress? address))
        {
            return IPAddress.IsLoopback(address) || IsPrivate(address);
        }

        return !host.Contains('.');
    }

    private static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6UniqueLocal;
        }

        Span<byte> bytes = stackalloc byte[4];

        if (!address.TryWriteBytes(bytes, out _))
        {
            return false;
        }

        return bytes[0] switch
        {
            10 => true,
            127 => true,
            169 => bytes[1] == 254,
            172 => bytes[1] >= 16 && bytes[1] <= 31,
            192 => bytes[1] == 168,
            _ => false
        };
    }
}

internal sealed class NetworkWebProxy : IWebProxy
{
    private readonly Uri _address;

    private readonly string[] _bypass;

    private readonly bool _bypassLocal;

    public NetworkWebProxy(Uri address, string[] bypass, bool bypassLocal, ICredentials? credentials)
    {
        _address = address;
        _bypass = bypass;
        _bypassLocal = bypassLocal;
        Credentials = credentials;
    }

    public ICredentials? Credentials { get; set; }

    public Uri? GetProxy(Uri destination)
    {
        return _address;
    }

    public bool IsBypassed(Uri host)
    {
        if (_bypassLocal && ProxyBypass.IsLocal(host.Host))
        {
            return true;
        }

        foreach (string pattern in _bypass)
        {
            if (ProxyBypass.Matches(pattern, host.Host))
            {
                return true;
            }
        }

        return false;
    }
}

public static class NetworkProxies
{
    public static bool UsesProxy(ProxyMode mode)
    {
        return mode != ProxyMode.None;
    }

    public static Uri? Address(NetworkOptions options)
    {
        if (options.ProxyHost.Length == 0)
        {
            return null;
        }

        string text = string.Concat(
            ProxyProtocols.Scheme(options.ProxyProtocol),
            "://",
            options.ProxyHost,
            ":",
            options.ProxyPort.ToString(CultureInfo.InvariantCulture));

        return Uri.TryCreate(text, UriKind.Absolute, out Uri? address) ? address : null;
    }

    public static IWebProxy? Resolve(NetworkOptions options, string? password)
    {
        if (options.ProxyMode != ProxyMode.Manual)
        {
            return null;
        }

        Uri? address = Address(options);

        if (address is null)
        {
            return null;
        }

        return new NetworkWebProxy(
            address,
            ProxyBypass.Parse(options.Bypass),
            options.BypassLocal,
            Credentials(options, password));
    }

    public static ICredentials? SystemCredentials(NetworkOptions options, string? password)
    {
        return options.ProxyMode == ProxyMode.System ? Credentials(options, password) : null;
    }

    public static string Describe(NetworkOptions options, string? system = null)
    {
        if (options.ProxyMode == ProxyMode.None)
        {
            return NetworkText.ModeNone;
        }

        if (options.ProxyMode != ProxyMode.Manual)
        {
            return system ?? NetworkText.ModeSystem;
        }

        return Address(options)?.ToString() ?? NetworkText.ValidationProxyHost;
    }

    public static string DescribeSystem(string target)
    {
        if (!Uri.TryCreate(target.Trim(), UriKind.Absolute, out Uri? url))
        {
            return NetworkText.ModeSystem;
        }

        try
        {
            Uri? resolved = HttpClient.DefaultProxy.GetProxy(url);

            return resolved is null
                ? NetworkText.SystemProxyNone
                : NetworkText.SystemProxyUsing(resolved.ToString());
        }
        catch (Exception failure)
            when (failure is NotSupportedException or PlatformNotSupportedException or InvalidOperationException)
        {
            return NetworkText.ModeSystem;
        }
    }

    private static ICredentials? Credentials(NetworkOptions options, string? password)
    {
        return options.ProxyAuthentication switch
        {
            ProxyAuthentication.Windows => CredentialCache.DefaultCredentials,
            ProxyAuthentication.UserName => new NetworkCredential(options.ProxyUserName, password ?? string.Empty),
            _ => null
        };
    }
}
