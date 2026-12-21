using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace TY.Framework.UI.Windowing;

public static class FocusVisualHelper
{
    private static bool _disabled;

    public static void DisableGlobally()
    {
        if (_disabled)
        {
            return;
        }

        _disabled = true;

        FrameworkElement.FocusVisualStyleProperty.OverrideMetadata(
            typeof(Control),
            new FrameworkPropertyMetadata(
                defaultValue: null,
                flags: FrameworkPropertyMetadataOptions.None,
                propertyChangedCallback: null,
                coerceValueCallback: (_, _) => null));

        EventManager.RegisterClassHandler(
            typeof(Window),
            Window.PreviewKeyDownEvent,
            new KeyEventHandler(OnWindowPreviewKeyDown));
    }

    private static void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            return;
        }

        if (e.Key == Key.LeftAlt || e.SystemKey == Key.LeftAlt)
        {
            e.Handled = true;
        }
    }
}

public static class WindowActivationHelper
{
    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    public static void AllowForegroundHandover()
    {
        AllowSetForegroundWindow(AnyProcess);
    }

    public static void BringToFront(Window window)
    {
        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        bool topmost = window.Topmost;

        window.Topmost = true;
        window.Topmost = topmost;

        window.Activate();
    }
}

public static class WindowCornerHelper
{
    private const int WindowCornerPreferenceAttribute = 33;
    private const int RoundCornerPreference = 2;
    private const int FirstWindows11Build = 22000;

    private static readonly Dictionary<Window, (int Width, int Height)> Applied = new();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int cornerWidth, int cornerHeight);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);

    public static void Apply(Window window, double radius)
    {
        if (Environment.OSVersion.Version.Build >= FirstWindows11Build)
        {
            int preference = RoundCornerPreference;
            IntPtr handle = new WindowInteropHelper(window).Handle;
            DwmSetWindowAttribute(handle, WindowCornerPreferenceAttribute, ref preference, sizeof(int));

            return;
        }

        window.SizeChanged += (_, _) => ApplyRegion(window, radius);
        window.StateChanged += (_, _) => ApplyRegion(window, radius);
        window.Closed += (_, _) => Applied.Remove(window);

        ApplyRegion(window, radius);
    }

    private static void ApplyRegion(Window window, double radius)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;

        if (handle == IntPtr.Zero)
        {
            return;
        }

        if (window.WindowState == WindowState.Maximized)
        {
            if (Applied.TryGetValue(window, out (int Width, int Height) previous) && previous == default)
            {
                return;
            }

            Applied[window] = default;
            SetWindowRgn(handle, IntPtr.Zero, true);

            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        int width = (int)Math.Round(window.ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Round(window.ActualHeight * dpi.DpiScaleY);

        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (Applied.TryGetValue(window, out (int Width, int Height) current) && current == (width, height))
        {
            return;
        }

        Applied[window] = (width, height);

        int diameter = (int)Math.Round(radius * 2 * dpi.DpiScaleX);
        IntPtr region = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);

        SetWindowRgn(handle, region, true);
    }
}

public static class MaximizeInsetHelper
{
    private const int HorizontalSizeFrame = 32;
    private const int VerticalSizeFrame = 33;
    private const int PaddedBorder = 92;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    public static void Apply(Window window)
    {
        window.StateChanged += (_, _) => UpdateInset(window);

        UpdateInset(window);
    }

    private static void UpdateInset(Window window)
    {
        if (window.Content is not FrameworkElement content)
        {
            return;
        }

        if (window.WindowState != WindowState.Maximized)
        {
            content.Margin = new Thickness(0);

            return;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(window);

        double horizontal = (GetSystemMetrics(HorizontalSizeFrame) + GetSystemMetrics(PaddedBorder)) / dpi.DpiScaleX;
        double vertical = (GetSystemMetrics(VerticalSizeFrame) + GetSystemMetrics(PaddedBorder)) / dpi.DpiScaleY;

        content.Margin = new Thickness(horizontal, vertical, horizontal, vertical);
    }
}
