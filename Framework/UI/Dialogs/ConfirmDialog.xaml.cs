using System.Windows;
using System.Windows.Input;

namespace TY.Framework.UI.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(ConfirmRequest request)
    {
        InitializeComponent();

        DataContext = request;
        CancelButton.Visibility = request.ShowsCancelButton
            ? Visibility.Visible
            : Visibility.Collapsed;
        ConfirmButton.IsDefault = request.ConfirmsOnEnter;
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
