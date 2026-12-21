using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Launching;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Launching;

public class LinkLauncherTests
{
    [Theory]
    [InlineData("https://example.com/download.zip", true)]
    [InlineData("http://example.com", true)]
    [InlineData(" https://example.com ", true)]
    [InlineData("HTTPS://EXAMPLE.COM", true)]
    [InlineData("file:///C:/Windows/notepad.exe", false)]
    [InlineData("mailto:a@example.com", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("example.com", false)]
    [InlineData("", false)]
    public void OnlyCompleteWebAddressesAreOpenable(string url, bool expected)
    {
        Assert.Equal(expected, LinkLauncher.IsOpenable(url));
    }

    [Fact]
    public async Task ARefusedAddressIsReportedAndLoggedInsteadOfHandedToTheShell()
    {
        RecordingLogger<LinkLauncher> logger = new();
        LinkLauncher launcher = new(logger);

        Assert.False(await launcher.TryOpenAsync("file:///C:/Windows/notepad.exe"));
        Assert.Contains(logger.Messages, message => message.Contains("拒绝打开"));
    }
}
