using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.Data.Defaults;

public partial class DefaultsPage : UserControl
{
    private readonly DefaultsViewModel _viewModel;

    public DefaultsPage(DefaultsViewModel viewModel)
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
