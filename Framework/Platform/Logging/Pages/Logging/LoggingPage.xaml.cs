using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.Platform.Logging;

public partial class LoggingPage : UserControl
{
    private readonly LoggingViewModel _viewModel;

    public LoggingPage(LoggingViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.RefreshCommand.CanExecute(null))
        {
            _viewModel.RefreshCommand.Execute(null);
        }
    }
}
