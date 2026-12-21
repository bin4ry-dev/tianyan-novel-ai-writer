using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.Platform.Network;

public partial class NetworkPage : UserControl
{
    private readonly NetworkViewModel _viewModel;

    public NetworkPage(NetworkViewModel viewModel)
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
