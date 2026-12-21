using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Shell;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Shell;

public sealed class ShellShutdownTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ShutdownKeepsTheDispatcherAvailableAndWaitsBeforeTheResourceStep()
    {
        await UIThread.RunAsync(async () =>
        {
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            List<string> seen = [];
            ShellShutdown shutdown = new([
                new AppShutdownStep(200, _ =>
                {
                    seen.Add("资源");

                    return Task.CompletedTask;
                }),
                new AppShutdownStep(100, async _ =>
                {
                    seen.Add("取消");
                    await release.Task;
                    seen.Add("保存完成");
                })
            ], new RecordingLogger<ShellShutdown>());
            Task first = shutdown.StopAsync(Token);
            Task second = shutdown.StopAsync(Token);
            Assert.False(first.IsCompleted);
            Assert.False(shutdown.IsReady);
            await System.Windows.Threading.Dispatcher.Yield();
            Assert.Equal(["取消"], seen);
            release.TrySetResult();
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5), Token);
            Assert.Equal(["取消", "保存完成", "资源"], seen);
            Assert.True(shutdown.IsReady);
            await shutdown.StopAsync(Token);
            Assert.Equal(3, seen.Count);
        });
    }

    [Fact]
    public async Task 保存未成功时中止本次退出且重试成功后才释放资源()
    {
        TaskCompletionSource<bool> firstAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        int releases = 0;
        ShellShutdown shutdown = new([
            new AppShutdownStep(100, TryStop: _ => ++attempts == 1 ? firstAttempt.Task : Task.FromResult(true)),
            new AppShutdownStep(200, _ =>
            {
                releases++;

                return Task.CompletedTask;
            })
        ], new RecordingLogger<ShellShutdown>());

        Task<bool> first = shutdown.StopAsync(Token);
        Task<bool> second = shutdown.StopAsync(Token);
        firstAttempt.SetResult(false);

        Assert.False(await first);
        Assert.False(await second);
        Assert.Equal(1, attempts);
        Assert.Equal(0, releases);
        Assert.False(shutdown.IsReady);

        Assert.True(await shutdown.StopAsync(Token));
        Assert.True(shutdown.IsReady);
        Assert.True(await shutdown.StopAsync(Token));
        Assert.Equal(2, attempts);
        Assert.Equal(1, releases);
    }

    [Fact]
    public async Task AFailedStepIsReportedAndDoesNotSkipTheRemainingResourceOwners()
    {
        RecordingLogger<ShellShutdown> log = new();
        bool released = false;
        InvalidOperationException failure = new("保存收尾失败");
        ShellShutdown shutdown = new([
            new AppShutdownStep(100, _ => Task.FromException(failure)),
            new AppShutdownStep(200, _ =>
            {
                released = true;

                return Task.CompletedTask;
            })
        ], log);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => shutdown.StopAsync(Token)));
        Assert.True(released);
        Assert.True(shutdown.IsReady);
        Assert.Contains(log.Messages, text => text.Contains("收尾失败", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellingOneWaiterDoesNotAbandonTheSharedShutdown()
    {
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ShellShutdown shutdown = new([new AppShutdownStep(100, _ => release.Task)], new RecordingLogger<ShellShutdown>());
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        Task first = shutdown.StopAsync(stop.Token);
        Task other = shutdown.StopAsync(Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.False(other.IsCompleted);
        release.TrySetResult();
        await other;
        Assert.True(shutdown.IsReady);
    }
}
