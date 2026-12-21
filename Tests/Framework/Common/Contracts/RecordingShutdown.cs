using System;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common.Contracts;

public sealed class RecordingShutdown : IAppShutdown
{
    public int Requested { get; private set; }

    public bool IsReady { get; private set; }

    public bool AllowExit { get; set; } = true;

    public void Request(Action? onReady = null)
    {
        Requested++;
        IsReady = AllowExit;

        if (IsReady)
        {
            onReady?.Invoke();
        }
    }

    public Task<bool> StopAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IsReady = AllowExit;

        return Task.FromResult(IsReady);
    }
}
