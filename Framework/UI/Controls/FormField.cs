using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Controls;

public class FormField : ContentControl
{
    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(FormField));

    public static readonly DependencyProperty IsArticleProperty =
        DependencyProperty.Register(
            nameof(IsArticle),
            typeof(bool),
            typeof(FormField),
            new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty ShowsExtentProperty =
        DependencyProperty.Register(
            nameof(ShowsExtent),
            typeof(bool),
            typeof(FormField),
            new FrameworkPropertyMetadata(true));

    public string? Header
    {
        get => (string?)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public bool IsArticle
    {
        get => (bool)GetValue(IsArticleProperty);
        set => SetValue(IsArticleProperty, value);
    }

    public bool ShowsExtent
    {
        get => (bool)GetValue(ShowsExtentProperty);
        set => SetValue(ShowsExtentProperty, value);
    }
}
