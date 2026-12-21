using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.UI.Shell;

public sealed class ShellShutdown(IEnumerable<AppShutdownStep> steps, ILogger<ShellShutdown> logger) : IAppShutdown
{
    private readonly object _gate = new();
    private Task<bool>? _stopping;
    private bool _requested;

    public void Attach(Window window, Func<bool> hidesOnClose)
    {
        window.Closing += (_, args) =>
        {
            if (IsReady || hidesOnClose() || args.Cancel)
            {
                return;
            }

            args.Cancel = true;
            _ = window.Dispatcher.InvokeAsync(() => Request());
        };
    }

    public bool IsReady { get; private set; }

    public Task<bool> StopAsync(CancellationToken token)
    {
        TaskCompletionSource<bool>? source = null;
        Task<bool> stopping;

        lock (_gate)
        {
            if (_stopping is null)
            {
                source = new(TaskCreationOptions.RunContinuationsAsynchronously);
                _stopping = source.Task;
            }

            stopping = _stopping;
        }

        if (source is not null)
        {
            _ = CompleteAsync(source);
        }

        return stopping.WaitAsync(token);
    }

    private async Task CompleteAsync(TaskCompletionSource<bool> source)
    {
        List<Exception> failures = [];

        foreach (AppShutdownStep step in steps.OrderBy(step => step.Order))
        {
            try
            {
                if (!await step.TryStop(CancellationToken.None))
                {
                    lock (_gate)
                    {
                        _stopping = null;
                        source.TrySetResult(false);
                    }

                    return;
                }
            }
            catch (Exception failure)
            {
                failures.Add(failure);
                logger.LogWarning(failure, "退出前的任务收尾失败，继续处理其他任务");
            }
        }

        IsReady = true;

        if (failures.Count > 0)
        {
            source.TrySetException(failures);
        }
        else
        {
            source.TrySetResult(true);
        }
    }

    public void Request(Action? onReady = null)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            logger.LogWarning("没有应用实例，退出请求未执行");

            return;
        }

        if (!application.Dispatcher.CheckAccess())
        {
            _ = application.Dispatcher.InvokeAsync(() => Request(onReady));

            return;
        }

        if (_requested)
        {
            return;
        }

        _requested = true;
        _ = ExitAsync(application, onReady);
    }

    private async Task ExitAsync(Application application, Action? onReady)
    {
        try
        {
            if (!await StopAsync(CancellationToken.None))
            {
                _requested = false;

                return;
            }
        }
        catch (Exception failure)
        {
            logger.LogWarning(failure, "退出收尾存在失败，详情已记录");
        }

        onReady?.Invoke();
        application.Shutdown();
    }
}
