using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace TY.Framework.UI.Dialogs;

public partial class ProgressDialog : Window
{
    private readonly Action _cancel;

    private bool _open;

    private bool _settled;

    private bool _stopping;

    private int _percent = -1;

    public ProgressDialog(ProgressRequest request, Action cancel)
    {
        InitializeComponent();

        _cancel = cancel;

        DataContext = request;
    }

    public void Report(double share)
    {
        int percent = (int)(Math.Clamp(share, 0d, 1d) * 100d);

        if (percent == _percent)
        {
            return;
        }

        _percent = percent;

        ProgressMeter.IsIndeterminate = false;
        ProgressMeter.Value = percent;
        PercentText.Text = percent.ToString(CultureInfo.InvariantCulture) + "%";
    }

    public void Settle()
    {
        _settled = true;

        if (_open)
        {
            Close();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _open = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = !_settled;

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _open = false;

        base.OnClosed(e);
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        if (_settled || _stopping)
        {
            return;
        }

        _stopping = true;
        CancelButton.IsEnabled = false;

        _cancel();
    }

    private void OnDragArea(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
}
