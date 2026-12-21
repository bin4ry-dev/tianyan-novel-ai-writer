using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Http;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Http;

public class HostGuardTests
{
    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("114.114.114.114")]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("100.63.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("2001:4860:4860::8888")]
    [InlineData("::ffff:8.8.8.8")]
    public void PublicAddressesAreAllowed(string ip)
    {
        Assert.True(HostGuard.IsPublic(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.255")]
    [InlineData("192.168.1.1")]
    [InlineData("127.0.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("100.127.255.255")]
    [InlineData("224.0.0.1")]
    [InlineData("239.255.255.255")]
    [InlineData("255.255.255.255")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd00::1")]
    [InlineData("ff02::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:192.168.1.1")]
    public void PrivateReservedAndMappedAddressesAreRefused(string ip)
    {
        Assert.False(HostGuard.IsPublic(IPAddress.Parse(ip)));
    }

    [Fact]
    public async Task AnUnresolvableHostIsTreatedAsNonPublic()
    {
        bool ok = await HostGuard.IsPublicAsync(
            "no-such-host.invalid",
            TestContext.Current.CancellationToken);

        Assert.False(ok);
    }

    [Fact]
    public async Task LiteralPrivateHostsAreRefusedWithoutNetwork()
    {
        Assert.False(await HostGuard.IsPublicAsync("127.0.0.1", TestContext.Current.CancellationToken));
        Assert.False(await HostGuard.IsPublicAsync("10.0.0.1", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    public void ForbiddenLiteralFlagsPrivateIpHosts(string host)
    {
        Assert.True(HostGuard.IsForbiddenLiteral(host));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("2001:4860:4860::8888")]
    [InlineData("example.com")]
    [InlineData("")]
    public void ForbiddenLiteralIgnoresPublicIpsAndDomainNames(string host)
    {
        Assert.False(HostGuard.IsForbiddenLiteral(host));
    }

    [Fact]
    public async Task ResolvePublicPinsALiteralPublicAddress()
    {
        IReadOnlyList<IPAddress>? vetted = await HostGuard.ResolvePublicAsync(
            "8.8.8.8",
            TestContext.Current.CancellationToken);

        Assert.NotNull(vetted);
        Assert.Equal("8.8.8.8", Assert.Single(vetted!).ToString());
    }

    [Fact]
    public async Task ResolvePublicRejectsALiteralPrivateAddress()
    {
        Assert.Null(await HostGuard.ResolvePublicAsync("192.168.1.1", TestContext.Current.CancellationToken));
    }
}
