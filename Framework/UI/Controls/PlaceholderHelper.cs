using System.Windows;

namespace TY.Framework.UI.Controls;

public static class PlaceholderHelper
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder",
        typeof(string),
        typeof(PlaceholderHelper),
        new PropertyMetadata(string.Empty));

    public static string GetPlaceholder(DependencyObject target)
    {
        return (string)target.GetValue(PlaceholderProperty);
    }

    public static void SetPlaceholder(DependencyObject target, string value)
    {
        target.SetValue(PlaceholderProperty, value);
    }
}
