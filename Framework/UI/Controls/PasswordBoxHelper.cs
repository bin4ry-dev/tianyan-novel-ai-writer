using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.UI.Controls;

public static class PasswordBoxHelper
{
    private static bool _watching;

    public static void WatchEmptiness()
    {
        if (_watching)
        {
            return;
        }

        _watching = true;

        EventManager.RegisterClassHandler(
            typeof(PasswordBox),
            PasswordBox.PasswordChangedEvent,
            new RoutedEventHandler(OnAnyPasswordChanged));
    }

    private static void OnAnyPasswordChanged(object sender, RoutedEventArgs args)
    {
        if (sender is PasswordBox box)
        {
            SetIsEmpty(box, box.Password.Length == 0);
        }
    }

    public static readonly DependencyProperty BoundPasswordProperty = DependencyProperty.RegisterAttached(
        "BoundPassword",
        typeof(string),
        typeof(PasswordBoxHelper),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnBoundPasswordChanged));

    private static readonly DependencyProperty AttachedProperty = DependencyProperty.RegisterAttached(
        "Attached",
        typeof(bool),
        typeof(PasswordBoxHelper),
        new PropertyMetadata(false));

    private static readonly DependencyProperty UpdatingProperty = DependencyProperty.RegisterAttached(
        "Updating",
        typeof(bool),
        typeof(PasswordBoxHelper),
        new PropertyMetadata(false));

    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.RegisterAttached(
        "IsEmpty",
        typeof(bool),
        typeof(PasswordBoxHelper),
        new PropertyMetadata(true));

    public static bool GetIsEmpty(DependencyObject target)
    {
        return (bool)target.GetValue(IsEmptyProperty);
    }

    private static void SetIsEmpty(DependencyObject target, bool value)
    {
        target.SetValue(IsEmptyProperty, value);
    }

    public static string GetBoundPassword(DependencyObject target)
    {
        return target.GetValue(BoundPasswordProperty) as string ?? string.Empty;
    }

    public static void SetBoundPassword(DependencyObject target, string value)
    {
        target.SetValue(BoundPasswordProperty, value);
    }

    private static void OnBoundPasswordChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        if (sender is not PasswordBox box || (bool)box.GetValue(UpdatingProperty))
        {
            return;
        }

        if (!(bool)box.GetValue(AttachedProperty))
        {
            box.SetValue(AttachedProperty, true);
            box.PasswordChanged += OnPasswordChanged;
        }

        string value = args.NewValue as string ?? string.Empty;

        if (box.Password != value)
        {
            box.Password = value;
        }
    }

    private static void OnPasswordChanged(object sender, RoutedEventArgs args)
    {
        PasswordBox box = (PasswordBox)sender;

        box.SetValue(UpdatingProperty, true);
        box.SetCurrentValue(BoundPasswordProperty, box.Password);
        box.GetBindingExpression(BoundPasswordProperty)?.UpdateSource();
        box.SetValue(UpdatingProperty, false);
    }
}
