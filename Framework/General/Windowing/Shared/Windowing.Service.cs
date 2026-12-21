using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.General.Windowing;

public sealed class WindowingService
{
    private readonly WindowingOptionsStore _store;

    private readonly IStartupEntry _startup;

    private readonly IWindowTray _tray;

    private readonly ILogger<WindowingService> _logger;

    public WindowingService(
        WindowingOptionsStore store,
        IStartupEntry startup,
        IWindowTray tray,
        ILogger<WindowingService> logger)
    {
        _store = store;
        _startup = startup;
        _tray = tray;
        _logger = logger;
    }

    public WindowingOptions Stored => _store.Current;

    public bool RemembersPlacement => _store.Current.RememberPlacement;

    public StartupEntryState ReadStartup()
    {
        return _startup.Read();
    }

    public void ApplyStored()
    {
        Apply(_store.Current);
        RepairStartupEntry();
    }

    public void Apply(WindowingOptions options)
    {
        _tray.IsVisible = options.ShowTrayIcon;
        _tray.HidesOnClose = options.ShowTrayIcon && WindowCloseActions.HidesToTray(options.CloseAction);
        _tray.HidesOnMinimize = options.ShowTrayIcon && options.HideOnMinimize;

        _logger.LogInformation(
            "应用窗口行为，启动时 {StartupState}，关闭按钮 {CloseAction}，最小化隐藏到托盘 {HideOnMinimize}，托盘图标 {ShowTrayIcon}",
            options.StartupState,
            options.CloseAction,
            options.HideOnMinimize,
            options.ShowTrayIcon);
    }

    public async Task SaveAsync(WindowingOptions options)
    {
        await _store.SaveAsync(options);

        Apply(_store.Current);
    }

    public async Task ResetAsync()
    {
        if (!await Task.Run(() => _startup.TrySet(false)))
        {
            _logger.LogWarning("重置时关不掉开机自启，启动项可能被组策略或安全软件锁住");
        }

        await SaveAsync(new WindowingOptions());
    }

    public bool TrySetLaunchAtLogin(bool enabled)
    {
        return _startup.TrySet(enabled);
    }

    public WindowState ResolveStartupState(bool storedMaximized)
    {
        return StartupStates.Resolve(_store.Current.StartupState, storedMaximized);
    }

    private void RepairStartupEntry()
    {
        StartupEntryState startup = _startup.Read();

        if (!startup.IsEnabled || startup.IsCurrent)
        {
            return;
        }

        _logger.LogInformation("开机自启项指向的路径已过期，按当前可执行文件重写");

        _startup.TrySet(true);
    }
}
