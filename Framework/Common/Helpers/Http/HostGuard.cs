using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.Common.Helpers.Http;

public static class HostGuard
{
    public static async ValueTask<IReadOnlyList<IPAddress>?> ResolvePublicAsync(string host, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return null;
        }

        try
        {
            IPAddress[] addresses = IPAddress.TryParse(host, out IPAddress? literal)
                ? [literal]
                : await Dns.GetHostAddressesAsync(host, token);

            return addresses.Length > 0 && addresses.All(IsPublic) ? addresses : null;
        }
        catch (Exception failure) when (failure is SocketException or ArgumentException)
        {
            return null;
        }
    }

    public static async ValueTask<bool> IsPublicAsync(string host, CancellationToken token)
    {
        return await ResolvePublicAsync(host, token) is not null;
    }

    public static bool IsForbiddenLiteral(string host)
    {
        return !string.IsNullOrEmpty(host)
            && IPAddress.TryParse(host, out IPAddress? address)
            && !IsPublic(address);
    }

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] octets = address.GetAddressBytes();

            return octets[0] switch
            {
                0 or 10 or 127 => false,
                100 => octets[1] < 64 || octets[1] > 127,
                169 => octets[1] != 254,
                172 => octets[1] < 16 || octets[1] > 31,
                192 => !(octets[1] == 168),
                _ => !(octets[0] >= 224)
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !address.IsIPv6LinkLocal
                && !address.IsIPv6SiteLocal
                && !address.IsIPv6UniqueLocal
                && !address.IsIPv6Multicast;
        }

        return false;
    }
}
