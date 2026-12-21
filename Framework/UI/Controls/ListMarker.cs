using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Controls;

public enum ListMarkerKind
{
    Selection,
    Extent
}

public class ListMarker : Control
{
    public const double SelectionThickness = 3;

    public const double ExtentThickness = 2;

    public const double SelectionHeight = 26;

    public const double CompactHeight = 16;

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(ListMarkerKind),
        typeof(ListMarker),
        new FrameworkPropertyMetadata(ListMarkerKind.Selection));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive),
        typeof(bool),
        typeof(ListMarker),
        new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty IsAnimatedProperty = DependencyProperty.Register(
        nameof(IsAnimated),
        typeof(bool),
        typeof(ListMarker),
        new FrameworkPropertyMetadata(true));

    public ListMarkerKind Kind
    {
        get => (ListMarkerKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public bool IsAnimated
    {
        get => (bool)GetValue(IsAnimatedProperty);
        set => SetValue(IsAnimatedProperty, value);
    }
}
