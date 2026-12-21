using System;
using System.ComponentModel;
using System.Windows;
using Microsoft.Extensions.Logging;
using TY.Framework.General.Windowing;
using TY.Framework.UI.Documents;
using TY.Framework.UI.Shell;
using TY.Framework.UI.Windowing;

namespace TY;

public partial class MainWindow : Window
{
    private const double CornerRadius = 8;

    private readonly ILogger<MainWindow> _logger;

    private readonly ShellView _shell;

    private readonly WindowTray _tray;

    private readonly ShellStateStore _state;

    private readonly DocumentTabHost _documents;

    private readonly WindowingService _windowing;

    public MainWindow(
        ShellView shell,
        WindowTray tray,
        ShellStateStore state,
        DocumentTabHost documents,
        WindowingService windowing,
        ShellShutdown shutdown,
        ILogger<MainWindow> logger)
    {
        InitializeComponent();

        _logger = logger;
        _tray = tray;
        _shell = shell;
        _state = state;
        _documents = documents;
        _windowing = windowing;
        Content = shell;
        shutdown.Attach(this, () => tray.HidesOnClose);

        ApplyStoredPlacement();

        SourceInitialized += OnSourceInitialized;
        StateChanged += OnStateChanged;
        Closing += OnClosing;
    }

    private void ApplyStoredPlacement()
    {
        ShellState stored = _state.Current;
        Rect screen = ShellPlacement.VirtualScreen();

        if (_windowing.RemembersPlacement)
        {
            Size size = ShellPlacement.Clamp(stored, screen);

            Width = size.Width;
            Height = size.Height;

            if (ShellPlacement.IsUsable(stored, screen))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = stored.Left;
                Top = stored.Top;
            }
        }

        WindowState = _windowing.ResolveStartupState(stored.IsMaximized);
        Topmost = stored.IsTopmost;

        _shell.ApplyState(stored);
    }

    private ShellState Collect()
    {
        Rect bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : RestoreBounds;

        ShellState state = new()
        {
            IsMaximized = WindowState == WindowState.Maximized,
            IsTopmost = Topmost
        };

        if (_windowing.RemembersPlacement && !bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            state.Left = bounds.X;
            state.Top = bounds.Y;
            state.Width = bounds.Width;
            state.Height = bounds.Height;
            state.HasPosition = true;
        }

        _shell.CollectState(state);

        return state;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        MaximizeInsetHelper.Apply(this);
        WindowCornerHelper.Apply(this, CornerRadius);
        _tray.Attach(this);

        if (Application.Current is App app)
        {
            app.Instance.Attach(this);
        }

        if (WindowState == WindowState.Minimized && _tray.HidesOnMinimize)
        {
            _tray.Hide();
        }

        _logger.LogInformation("主窗口就绪，尺寸 {Width}×{Height}", (int)Width, (int)Height);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        _logger.LogDebug("窗口状态 {State}", WindowState);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _documents.Flush();
        _state.Capture(Collect());

        _logger.LogInformation("主窗口关闭，打开的编辑器已经写盘，外壳状态已记下");
    }
}
