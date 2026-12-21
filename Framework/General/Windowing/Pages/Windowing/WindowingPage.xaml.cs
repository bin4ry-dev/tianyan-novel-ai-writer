using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.General.Windowing;

public partial class WindowingPage : UserControl
{
    private readonly WindowingViewModel _viewModel;

    public WindowingPage(WindowingViewModel viewModel)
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
