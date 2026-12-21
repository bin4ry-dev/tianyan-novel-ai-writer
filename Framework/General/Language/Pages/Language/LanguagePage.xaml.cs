using System.Windows;
using System.Windows.Controls;

namespace TY.Framework.General.Language;

public partial class LanguagePage : UserControl
{
    private readonly LanguageViewModel _viewModel;

    public LanguagePage(LanguageViewModel viewModel)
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
