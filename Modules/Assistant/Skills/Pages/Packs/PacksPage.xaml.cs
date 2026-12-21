using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Assistant.Skills;

public partial class PacksPage : UserControl
{
    private readonly PacksViewModel _viewModel;

    public PacksPage(PacksViewModel viewModel)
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
