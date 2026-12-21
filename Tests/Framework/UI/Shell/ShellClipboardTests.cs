using System;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Shell;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Shell;

public class StaWorkTests
{
    [Fact]
    public async Task WorkRunsOnAnStaThreadThatIsNotTheCallingThread()
    {
        int caller = Environment.CurrentManagedThreadId;

        (ApartmentState Apartment, int Thread) done = await StaWork.RunAsync(
            () => (Thread.CurrentThread.GetApartmentState(), Environment.CurrentManagedThreadId));

        Assert.Equal(ApartmentState.STA, done.Apartment);
        Assert.NotEqual(caller, done.Thread);
    }

    [Fact]
    public async Task UnexpectedFailuresSurfaceOnTheAwaitingSideInsteadOfOnThatThread()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => StaWork.RunAsync<bool>(() => throw new InvalidOperationException("测试用失败")));
    }
}

public class ShellClipboardTests
{
    [Fact]
    public async Task EmptyTextIsRejectedWithoutTouchingTheClipboard()
    {
        RecordingLogger<ShellClipboard> logger = new();
        ShellClipboard clipboard = new(logger);

        Assert.False(await clipboard.TrySetTextAsync(string.Empty));
        Assert.Empty(logger.Messages);
    }
}
