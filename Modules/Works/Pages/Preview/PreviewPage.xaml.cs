using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Works;

public partial class PreviewPage : UserControl
{
    private readonly PreviewViewModel _viewModel;

    public PreviewPage(PreviewViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _viewModel.HideCommand.Execute(null);
    }
}
