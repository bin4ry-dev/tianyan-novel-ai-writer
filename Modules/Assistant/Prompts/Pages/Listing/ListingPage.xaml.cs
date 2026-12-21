using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Assistant.Prompts;

public partial class ListingPage : UserControl
{
    private readonly ListingViewModel _viewModel;

    public ListingPage(ListingViewModel viewModel)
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
