using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.Appearance.Typography;

public partial class TypographyPage : UserControl
{
    private readonly TypographyViewModel _viewModel;

    public TypographyPage(TypographyViewModel viewModel)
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
