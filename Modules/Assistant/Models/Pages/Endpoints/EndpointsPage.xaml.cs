using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Assistant.Models;

public partial class EndpointsPage : UserControl
{
    private readonly EndpointsViewModel _viewModel;

    public EndpointsPage(EndpointsViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }
}
