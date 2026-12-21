using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Dialogs;

namespace TY.Framework.Platform.Logging;

public sealed class GlobalExceptionLogger
{
    private static readonly TimeSpan PromptWait = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan OpenWait = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CopyWait = TimeSpan.FromSeconds(5);

    private readonly ILogger<GlobalExceptionLogger> _logger;

    private readonly Serilog.Core.Logger _sink;

    private readonly ICrashReports _reports;

    private readonly LogOptionsStore _options;

    private readonly IConfirm _confirm;

    private readonly IClipboard _clipboard;

    private readonly IStorageShell _shell;

    private int _handled;

    public GlobalExceptionLogger(
        ILogger<GlobalExceptionLogger> logger,
        Serilog.Core.Logger sink,
        ICrashReports reports,
        LogOptionsStore options,
        IConfirm confirm,
        IClipboard clipboard,
        IStorageShell shell)
    {
        _logger = logger;
        _sink = sink;
        _reports = reports;
        _options = options;
        _confirm = confirm;
        _clipboard = clipboard;
        _shell = shell;
    }

    public void Attach(Application application)
    {
        application.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    public CrashReport? Handle(Exception exception, CrashOrigin origin)
    {
        if (Interlocked.Exchange(ref _handled, 1) == 1)
        {
            _logger.LogWarning(exception, "本次运行已经处理过一次崩溃，这一条只记日志");

            return null;
        }

        CrashReport? report = _reports.Write(exception, origin);

        if (report is not null && _options.Current.CrashPrompt)
        {
            Prompt(report);
        }

        return report;
    }

    private void Prompt(CrashReport report)
    {
        bool confirmed = _confirm.Ask(new ConfirmRequest(
            LoggingText.CrashPromptTitle,
            LoggingText.CrashPromptMessage(report.Path),
            LoggingText.CrashPromptConfirm));

        if (!confirmed)
        {
            return;
        }

        string text = _reports.ReadText(report.Path);

        if (text.Length > 0)
        {
            Copy(text);
        }

        Task<bool> opening = _shell.TryOpenDirectoryAsync(_reports.Root);

        if (!opening.Wait(OpenWait))
        {
            _logger.LogWarning("崩溃报告目录在 {Seconds} 秒内没打开，不再等它", OpenWait.TotalSeconds);

            return;
        }

        if (!opening.Result)
        {
            _logger.LogWarning("崩溃报告目录没能打开 {Root}", _reports.Root);
        }
    }

    private void Copy(string text)
    {
        Task<bool> copying = _clipboard.TrySetTextAsync(text);

        if (!copying.Wait(CopyWait))
        {
            _logger.LogWarning("崩溃详情在 {Seconds} 秒内没写进剪贴板，不再等它", CopyWait.TotalSeconds);

            return;
        }

        if (!copying.Result)
        {
            _logger.LogWarning("崩溃详情没能写进剪贴板");
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger.LogCritical(e.Exception, "界面线程未处理异常");

        Handle(e.Exception, CrashOrigin.Dispatcher);
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            _logger.LogCritical(exception, "后台线程未处理异常，进程即将终止 {IsTerminating}", e.IsTerminating);

            OnInterfaceThread(() => Handle(exception, CrashOrigin.Background));
        }
        else
        {
            _logger.LogCritical("后台线程未处理异常，异常对象不是 Exception：{Object}", e.ExceptionObject);
        }

        if (e.IsTerminating)
        {
            _sink.Dispose();
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger.LogError(e.Exception, "未观察的任务异常");

        e.SetObserved();
    }

    private void OnInterfaceThread(Action action)
    {
        Dispatcher? dispatcher = Application.Current?.Dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();

            return;
        }

        try
        {
            dispatcher.Invoke(action, DispatcherPriority.Send, CancellationToken.None, PromptWait);
        }
        catch (Exception failure) when (failure is TimeoutException or TaskCanceledException or InvalidOperationException)
        {
            _logger.LogWarning(failure, "崩溃提示没能显示，界面线程在 {Seconds} 秒内没有响应", PromptWait.TotalSeconds);
        }
    }
}
