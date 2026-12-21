using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.UI.Shell;

public static class StaWork
{
    public const string ThreadName = "TY-STA";

    public static Task<T> RunAsync<T>(Func<T> work)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Thread worker = new(() =>
        {
            try
            {
                completion.SetResult(work());
            }
            catch (Exception failure)
            {
                completion.SetException(failure);
            }
        })
        {
            IsBackground = true,
            Name = ThreadName
        };

        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();

        return completion.Task;
    }
}

public sealed class ShellClipboard : IClipboard
{
    private readonly ILogger<ShellClipboard> _logger;

    public ShellClipboard(ILogger<ShellClipboard> logger)
    {
        _logger = logger;
    }

    public Task<bool> TrySetTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return Task.FromResult(false);
        }

        return StaWork.RunAsync(() => Write(text));
    }

    private bool Write(string text)
    {
        try
        {
            System.Windows.Clipboard.SetDataObject(text, true);

            return true;
        }
        catch (Exception failure) when (failure is ExternalException or InvalidOperationException)
        {
            _logger.LogWarning(failure, "写入剪贴板失败");

            return false;
        }
    }
}
