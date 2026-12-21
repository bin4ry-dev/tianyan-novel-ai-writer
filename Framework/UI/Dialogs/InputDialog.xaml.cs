using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TY.Framework.UI.Dialogs;

public partial class InputDialog : Window
{
    public InputDialog(InputRequest request)
    {
        InitializeComponent();

        DataContext = request;

        Loaded += OnLoaded;
    }

    public string Value => ValueBox.Text.Trim();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ValueBox.Focus();
        ValueBox.SelectAll();

        Sync();
    }

    private void OnValueChanged(object sender, TextChangedEventArgs e)
    {
        Sync();
    }

    private void Sync()
    {
        ConfirmButton.IsEnabled = !string.IsNullOrWhiteSpace(ValueBox.Text);
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
