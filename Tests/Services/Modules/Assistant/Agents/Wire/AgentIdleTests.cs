using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentIdleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AStreamThatKeepsTalkingIsNeverWarnedAbout()
    {
        int waited = 0;

        await using AgentIdle idle = new(
            new ModelIdlePolicy(TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(800), TimeSpan.FromSeconds(10)),
            TimeProvider.System,
            _ => Interlocked.Increment(ref waited));

        Stopwatch running = Stopwatch.StartNew();

        while (running.Elapsed < TimeSpan.FromMilliseconds(1500))
        {
            idle.Touch();

            await Task.Delay(20, Token);
        }

        Assert.Equal(0, Volatile.Read(ref waited));
    }

    [Fact]
    public async Task ASilentStreamIsWarnedOnceAndTheWarningNeverStopsTheStream()
    {
        int waited = 0;

        await using AgentIdle idle = new(
            new ModelIdlePolicy(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(10)),
            TimeProvider.System,
            _ => Interlocked.Increment(ref waited));

        await Until(() => Volatile.Read(ref waited) == 1);

        await Task.Delay(500, Token);

        Assert.Equal(1, Volatile.Read(ref waited));
    }

    [Fact]
    public async Task TheWarningComesBackOnceForEveryNewQuietStretch()
    {
        int waited = 0;

        await using AgentIdle idle = new(
            new ModelIdlePolicy(TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60)),
            TimeProvider.System,
            _ => Interlocked.Increment(ref waited));

        await Until(() => Volatile.Read(ref waited) == 1);

        idle.Touch();

        await Until(() => Volatile.Read(ref waited) == 2);
    }

    private static async Task Until(Func<bool> condition)
    {
        Stopwatch waiting = Stopwatch.StartNew();

        while (!condition())
        {
            Assert.True(waiting.Elapsed < TimeSpan.FromSeconds(10), "等了 10 秒条件还没成立");

            await Task.Delay(10, Token);
        }
    }
}
