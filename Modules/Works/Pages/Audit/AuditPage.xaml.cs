using System.Windows;
using System.Windows.Controls;

namespace TY.Modules.Works;

public partial class AuditPage : UserControl
{
    private readonly AuditViewModel _viewModel;

    public AuditPage(AuditViewModel viewModel)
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
