using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using TY.Framework.UI.Icons;

namespace TY.Framework.UI.Shell;

public partial class ShellView : UserControl
{
    private const double ProjectMinRatio = 0.15;
    private const double ProjectMaxRatio = 0.25;
    private const double ChatMinRatio = 0.35;
    private const double ChatMaxRatio = 0.45;
    private const double LeftBarExpandedWidth = 64;
    private const double LeftBarCollapsedWidth = 10;
    private const double LimitEpsilon = 0.5;
    private const double BrandIconSize = 22;

    private readonly ShellViewModel _viewModel;

    private Window? _window;

    public ShellView(ShellViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += OnLoaded;
    }

    public void ApplyState(ShellState state)
    {
        if (state.ProjectWeight > 0 && state.EditorWeight > 0 && state.ChatWeight > 0)
        {
            ProjectColumn.Width = new GridLength(state.ProjectWeight, GridUnitType.Star);
            EditorColumn.Width = new GridLength(state.EditorWeight, GridUnitType.Star);
            ChatColumn.Width = new GridLength(state.ChatWeight, GridUnitType.Star);
        }

        SetLeftBar(state.IsLeftBarExpanded);
    }

    public void CollectState(ShellState state)
    {
        if (ProjectColumn.ActualWidth > 0 && EditorColumn.ActualWidth > 0 && ChatColumn.ActualWidth > 0)
        {
            state.ProjectWeight = ProjectColumn.ActualWidth;
            state.EditorWeight = EditorColumn.ActualWidth;
            state.ChatWeight = ChatColumn.ActualWidth;
        }

        state.IsLeftBarExpanded = _viewModel.IsLeftBarExpanded;
        state.SelectedEntry = _viewModel.SelectedItem?.Title;
    }

    private void ApplyBrandIcon()
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int pixels = (int)Math.Round(BrandIconSize * (scale > 0 ? scale : 1));

        BrandIcon.Source = IconCache.TryLoadFrame(IconKeys.AppIcon, pixels);
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        ApplyBrandIcon();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyBrandIcon();

        if (_window is null)
        {
            _window = Window.GetWindow(this);

            if (_window is not null)
            {
                _window.StateChanged += OnWindowStateChanged;
                _window.DpiChanged += OnDpiChanged;
            }
        }

        if (_window is not null)
        {
            UpdateMaximizeGlyph(_window);
            UpdatePinGlyph(_window);
        }

        ApplyColumnLimits();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_window is not null)
        {
            UpdateMaximizeGlyph(_window);
        }
    }

    private void OnCenterSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ApplyColumnLimits();
    }

    private void ApplyColumnLimits()
    {
        double fixedWidth = LeftBarColumn.ActualWidth
            + LeftSplitterColumn.ActualWidth
            + RightSplitterColumn.ActualWidth
            + RightDecorColumn.ActualWidth;

        double available = CenterGrid.ActualWidth - fixedWidth;

        if (available <= 0)
        {
            return;
        }

        Limit(ProjectColumn, available * ProjectMinRatio, available * ProjectMaxRatio);
        Limit(ChatColumn, available * ChatMinRatio, available * ChatMaxRatio);
    }

    private static void Limit(ColumnDefinition column, double minimum, double maximum)
    {
        if (Math.Abs(column.MinWidth - minimum) > LimitEpsilon)
        {
            column.MinWidth = minimum;
        }

        if (Math.Abs(column.MaxWidth - maximum) > LimitEpsilon)
        {
            column.MaxWidth = maximum;
        }
    }

    private void OnToggleLeftBar(object sender, RoutedEventArgs e)
    {
        SetLeftBar(!_viewModel.IsLeftBarExpanded);
    }

    private void SetLeftBar(bool expanded)
    {
        _viewModel.IsLeftBarExpanded = expanded;

        LeftBarColumn.Width = new GridLength(expanded ? LeftBarExpandedWidth : LeftBarCollapsedWidth);

        LeftBarList.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        ApplyColumnLimits();
    }

    private void OnMinimize(object sender, RoutedEventArgs e)
    {
        Window window = Window.GetWindow(this);

        if (window is not null)
        {
            window.WindowState = WindowState.Minimized;
        }
    }

    private void OnToggleMaximize(object sender, RoutedEventArgs e)
    {
        Window window = Window.GetWindow(this);

        if (window is null)
        {
            return;
        }

        window.WindowState = window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        Window window = Window.GetWindow(this);

        if (window is null || !_viewModel.RequestClose())
        {
            return;
        }

        window.Close();
    }

    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        Window window = Window.GetWindow(this);

        if (window is null)
        {
            return;
        }

        window.Topmost = !window.Topmost;

        UpdatePinGlyph(window);
    }

    private void UpdatePinGlyph(Window window)
    {
        bool pinned = window.Topmost;

        PinButton.SetResourceReference(
            ForegroundProperty,
            pinned ? "ShellAccentBrush" : "ShellChromeForegroundBrush");

        PinButton.ToolTip = pinned ? ShellText.Unpin : ShellText.Pin;
        AutomationProperties.SetName(PinButton, pinned ? ShellText.Unpin : ShellText.Pin);
    }

    private void UpdateMaximizeGlyph(Window window)
    {
        bool maximized = window.WindowState == WindowState.Maximized;
        string key = maximized ? Icons.IconKeys.WindowRestore : Icons.IconKeys.WindowMaximize;

        MaximizeButton.Content = TryFindResource(key);
        MaximizeButton.ToolTip = maximized ? ShellText.Restore : ShellText.Maximize;
        AutomationProperties.SetName(MaximizeButton, maximized ? ShellText.Restore : ShellText.Maximize);
    }
}
