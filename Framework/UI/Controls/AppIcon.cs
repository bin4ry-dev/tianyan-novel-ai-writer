using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TY.Framework.UI.Icons;

namespace TY.Framework.UI.Controls;

public sealed class AppIcon : Image
{
    public const double DefaultSize = 18;

    public static readonly DependencyProperty IconKeyProperty = DependencyProperty.Register(
        nameof(IconKey),
        typeof(string),
        typeof(AppIcon),
        new PropertyMetadata(null, OnIconKeyChanged));

    public AppIcon()
    {
        Stretch = Stretch.Uniform;
        Width = DefaultSize;
        Height = DefaultSize;
        VerticalAlignment = VerticalAlignment.Center;
        SnapsToDevicePixels = true;
    }

    public string? IconKey
    {
        get => (string?)GetValue(IconKeyProperty);
        set => SetValue(IconKeyProperty, value);
    }

    private static void OnIconKeyChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        AppIcon icon = (AppIcon)target;

        icon.Source = IconKeys.Resolve(e.NewValue as string);
        icon.Visibility = icon.Source is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
