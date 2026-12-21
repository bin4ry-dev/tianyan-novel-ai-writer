using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Assistant.Prompts;

public partial class EditorPage : UserControl
{
    private readonly EditorViewModel _viewModel;

    public EditorPage(EditorViewModel viewModel)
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
