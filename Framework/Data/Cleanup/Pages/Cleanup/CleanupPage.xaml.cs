using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.Data.Cleanup;

public partial class CleanupPage : UserControl
{
    private readonly CleanupViewModel _viewModel;

    public CleanupPage(CleanupViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.MeasureCommand.CanExecute(null))
        {
            _viewModel.MeasureCommand.Execute(null);
        }
    }
}
