using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Assistant.Models;

public partial class ParametersPage : UserControl
{
    private readonly ParametersViewModel _viewModel;

    public ParametersPage(ParametersViewModel viewModel)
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
