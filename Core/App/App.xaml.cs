using System;
using System.Diagnostics;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TY.Bootstrap;
using TY.Framework.Appearance.Themes;
using TY.Framework.Appearance.Typography;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.General.Language;
using TY.Framework.General.Notifications;
using TY.Framework.General.Windowing;
using TY.Framework.Platform.Logging;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Windowing;
using TY.Modules.Works;

namespace TY;

public partial class App : Application
{
    static App()
    {
        FocusVisualHelper.DisableGlobally();
        PasswordBoxHelper.WatchEmptiness();
    }

    private readonly SingleInstance _instance = new();

    private IServiceProvider? _serviceProvider;

    public SingleInstance Instance => _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (!_instance.TryAcquire())
        {
            Shutdown();

            return;
        }

        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _serviceProvider = DependencyInjection.Build();
        _serviceProvider.GetRequiredService<GlobalExceptionLogger>().Attach(this);
        _serviceProvider.GetRequiredService<LanguageService>().ApplyStored();
        _serviceProvider.GetRequiredService<ThemeService>().ApplyStored();
        _serviceProvider.GetRequiredService<TypographyService>().ApplyStored();

        IStoragePathHelper paths = _serviceProvider.GetRequiredService<IStoragePathHelper>();
        ILogger<App> logger = _serviceProvider.GetRequiredService<ILogger<App>>();

        logger.LogInformation(
            "控制台判据：输出已重定向 {Redirected}，有控制台窗口 {Window}",
            Console.IsOutputRedirected,
            LogBootstrapper.HasConsoleWindow());

        _instance.ActivationRequested += (_, _) => logger.LogInformation("收到重复启动请求，已置顶当前窗口");

        _serviceProvider.GetRequiredService<NotificationService>().ApplyStored();
        _serviceProvider.GetRequiredService<WindowingService>().ApplyStored();
        _serviceProvider.GetRequiredService<WorkActivation>().ApplyStored();
        _serviceProvider.GetRequiredService<WorkIndexNotice>();

        MainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.ContentRendered += (_, _) =>
            logger.LogInformation("启动耗时 {Elapsed} 毫秒，主窗口已显示", ElapsedSinceProcessStart());
        MainWindow.Show();

        logger.LogInformation(
            "天衍启动，存储根 {Root}，便携模式 {IsPortable}",
            paths.Root,
            paths.IsPortable);

        _serviceProvider.GetRequiredService<LogMaintenance>().Start();

        if (_instance.Failure is not null)
        {
            logger.LogWarning(_instance.Failure, "单实例锁不可用，本次不限制重复启动");
        }

        if (!_instance.CanActivate)
        {
            logger.LogWarning("激活消息注册失败，重复启动只会静默退出，不会置顶已有窗口");
        }
    }

    private static long ElapsedSinceProcessStart()
    {
        using Process process = Process.GetCurrentProcess();

        return (long)(DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalMilliseconds;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_serviceProvider is not null)
        {
            _serviceProvider.GetRequiredService<ILogger<App>>().LogInformation("天衍退出，退出码 {ExitCode}", e.ApplicationExitCode);

            if (_serviceProvider is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }

        _instance.Dispose();

        base.OnExit(e);
    }
}
