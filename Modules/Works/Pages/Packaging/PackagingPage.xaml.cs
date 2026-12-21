using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Works;

public partial class PackagingPage : UserControl
{
    private readonly PackagingViewModel _viewModel;

    public PackagingPage(PackagingViewModel viewModel)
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
