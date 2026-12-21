using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;

namespace TY.Framework.UI.Dialogs;

public sealed record ProgressRequest(string Title, string Message);

public interface IProgressDialog
{
    Task<T> RunAsync<T>(
        ProgressRequest request,
        Func<IProgress<double>, CancellationToken, Task<T>> work,
        CancellationToken token);
}

public sealed class DialogProgress : IProgressDialog
{
    private readonly ILogger<DialogProgress> _logger;

    public DialogProgress(ILogger<DialogProgress> logger)
    {
        _logger = logger;
    }

    public Task<T> RunAsync<T>(
        ProgressRequest request,
        Func<IProgress<double>, CancellationToken, Task<T>> work,
        CancellationToken token)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            _logger.LogWarning("没有可用的应用实例，进度弹窗跳过，直接执行");

            return work(new Progress<double>(), token);
        }

        return application.Dispatcher.CheckAccess()
            ? OpenAsync(application, request, work, token)
            : application.Dispatcher.InvokeAsync(() => OpenAsync(application, request, work, token)).Task.Unwrap();
    }

    private async Task<T> OpenAsync<T>(
        Application application,
        ProgressRequest request,
        Func<IProgress<double>, CancellationToken, Task<T>> work,
        CancellationToken token)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(token);

        ProgressDialog dialog = new(request, stop.Cancel);

        Task<T> running = Track(dialog, work(new Progress<double>(dialog.Report), stop.Token));

        if (!running.IsCompleted)
        {
            dialog.Owner = Owner(application);

            _logger.LogInformation("进度弹窗 {Title} 打开", request.Title);

            dialog.ShowDialog();
        }

        return await running;
    }

    private static async Task<T> Track<T>(ProgressDialog dialog, Task<T> work)
    {
        try
        {
            return await work;
        }
        finally
        {
            dialog.Settle();
        }
    }

    private static Window? Owner(Application application)
    {
        Window[] windows = [.. application.Windows.OfType<Window>().Where(window => window.IsVisible)];

        return windows.FirstOrDefault(window => window.IsActive) ?? windows.FirstOrDefault();
    }
}
