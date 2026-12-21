using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Controls;

public class PageBody : ItemsControl
{
    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(bool), typeof(PageBody));

    public bool Fill
    {
        get => (bool)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }
}
