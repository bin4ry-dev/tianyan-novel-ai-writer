using System;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.Common.Contracts;

public sealed record AppShutdownStep(int Order, Func<CancellationToken, Task<bool>> TryStop)
{
    public AppShutdownStep(int order, Func<CancellationToken, Task> stop)
        : this(order, async token =>
        {
            await stop(token);

            return true;
        })
    {
    }
}

public interface IAppShutdown
{
    bool IsReady { get; }

    void Request(Action? onReady = null);

    Task<bool> StopAsync(CancellationToken token);
}
