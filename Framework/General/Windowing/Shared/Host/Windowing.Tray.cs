using System;
using System.Windows;
using System.Windows.Controls;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;
using TY.Framework.UI.Windowing;

namespace TY.Framework.General.Windowing;

public interface IWindowTray : ITray
{
    bool IsVisible { get; set; }

    bool HidesOnClose { get; set; }

    bool HidesOnMinimize { get; set; }
}

public sealed class WindowTray : IWindowTray, IDisposable
{
    public static string Title => AppText.Brand;

    private readonly ILogger<WindowTray> _logger;

    private readonly IConfirm _confirm;

    private readonly TaskbarIcon _icon;

    private readonly MenuItem _restore = new() { Header = WindowingText.TrayRestore };

    private readonly MenuItem _hide = new() { Header = WindowingText.TrayHide };

    private System.Drawing.Icon? _brand;

    private Window? _window;

    private bool _visible = true;

    private bool _exiting;

    private readonly IAppShutdown _shutdown;

    public WindowTray(IConfirm confirm, ILogger<WindowTray> logger, IAppShutdown shutdown)
    {
        _confirm = confirm;
        _logger = logger;
        _shutdown = shutdown;

        _icon = new TaskbarIcon
        {
            ToolTipText = Title,
            ContextMenu = BuildMenu()
        };

        _icon.TrayLeftMouseUp += OnActivateRequested;
        _icon.TrayLeftMouseDoubleClick += OnActivateRequested;
        _icon.TrayBalloonTipClicked += OnActivateRequested;
        _icon.TrayContextMenuOpen += OnContextMenuOpen;
    }

    public bool IsCreated => _icon.IsCreated;

    public ContextMenu Menu => _icon.ContextMenu;

    public bool IsVisible
    {
        get => _visible;
        set
        {
            _visible = value;

            Sync();
        }
    }

    public bool HidesOnClose { get; set; }

    public bool HidesOnMinimize { get; set; }

    public bool IsWindowVisible => _window is { IsVisible: true };

    public bool IsWindowInForeground
    {
        get
        {
            return _window is { IsVisible: true, IsActive: true, WindowState: not WindowState.Minimized };
        }
    }

    public void Attach(Window window)
    {
        _window = window;
        _window.Closing += OnWindowClosing;
        _window.StateChanged += OnWindowStateChanged;

        Sync();
    }

    private void Sync()
    {
        if (!_icon.IsCreated)
        {
            if (!_visible || _window is null)
            {
                return;
            }

            ApplyBrandIcon();

            _icon.ForceCreate(false);

            _logger.LogInformation("托盘图标已创建");

            return;
        }

        if (_visible)
        {
            _icon.TrayIcon.Show();
        }
        else
        {
            _icon.TrayIcon.Hide();
        }

        _logger.LogInformation("托盘图标 {State}", _visible ? "已显示" : "已隐藏");
    }

    private void ApplyBrandIcon()
    {
        if (_icon.Icon is not null)
        {
            return;
        }

        _brand = LoadBrandIcon();

        if (_brand is null)
        {
            _logger.LogWarning("没能从可执行文件取到程序图标，托盘将显示空白图标");

            return;
        }

        _icon.Icon = _brand;
    }

    public bool ShowBubble(NotificationLevel level, string title, string message, bool sound)
    {
        if (!_icon.IsCreated || !_visible)
        {
            return false;
        }

        _icon.ShowNotification(title, message, Translate(level), sound: sound);

        return true;
    }

    public void Restore()
    {
        if (_window is null)
        {
            return;
        }

        WindowActivationHelper.BringToFront(_window);
    }

    public void Hide()
    {
        if (_window is null)
        {
            return;
        }

        _window.Hide();

        _logger.LogInformation("主窗口已隐藏到托盘");
    }

    public void Exit()
    {
        if (!_confirm.Ask(WindowExit.Request()))
        {
            return;
        }

        _shutdown.Request(() => _exiting = true);
    }

    public void Dispose()
    {
        if (_window is not null)
        {
            _window.Closing -= OnWindowClosing;
            _window.StateChanged -= OnWindowStateChanged;
        }

        _icon.TrayLeftMouseUp -= OnActivateRequested;
        _icon.TrayLeftMouseDoubleClick -= OnActivateRequested;
        _icon.TrayBalloonTipClicked -= OnActivateRequested;
        _icon.TrayContextMenuOpen -= OnContextMenuOpen;
        _icon.Dispose();
        _brand?.Dispose();
    }

    public static NotificationIcon Translate(NotificationLevel level)
    {
        return level switch
        {
            NotificationLevel.Warning => NotificationIcon.Warning,
            NotificationLevel.Error => NotificationIcon.Error,
            _ => NotificationIcon.Info
        };
    }

    public static System.Drawing.Icon? LoadBrandIcon()
    {
        string? executable = Environment.ProcessPath;

        if (executable is null)
        {
            return null;
        }

        return System.Drawing.Icon.ExtractIcon(executable, 0, (int)SystemParameters.SmallIconWidth);
    }

    private ContextMenu BuildMenu()
    {
        _restore.Click += (_, _) => Restore();
        _hide.Click += (_, _) => Hide();

        MenuItem exit = new() { Header = WindowingText.TrayExit };
        exit.Click += (_, _) => Exit();

        ContextMenu menu = new();
        menu.Items.Add(_restore);
        menu.Items.Add(_hide);
        menu.Items.Add(new Separator());
        menu.Items.Add(exit);

        return menu;
    }

    private void OnContextMenuOpen(object sender, RoutedEventArgs e)
    {
        _restore.IsEnabled = !IsWindowInForeground;
        _hide.IsEnabled = IsWindowVisible;
    }

    private void OnActivateRequested(object sender, RoutedEventArgs e)
    {
        Restore();
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting || !HidesOnClose)
        {
            return;
        }

        e.Cancel = true;

        Hide();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (HidesOnMinimize && _window is { WindowState: WindowState.Minimized })
        {
            Hide();
        }
    }
}
