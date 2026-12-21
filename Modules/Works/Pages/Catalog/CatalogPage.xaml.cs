using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public partial class CatalogPage : UserControl
{
    private readonly CatalogViewModel _viewModel;

    public CatalogPage(CatalogViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.Reveals += OnReveals;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;

        Loaded += OnLoaded;
    }

    private void OnReveals(ITreeNode node)
    {
        _ = WorkTree.RevealAsync(node);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_viewModel.LoadCommand.CanExecute(null))
        {
            _viewModel.LoadCommand.Execute(null);
        }
    }

    private void OnTreeClicked(object sender, MouseButtonEventArgs args)
    {
        if (_viewModel.OpenEntryCommand.CanExecute(null))
        {
            _viewModel.OpenEntryCommand.Execute(null);
        }
    }

    private void OnModeClicked(object sender, MouseButtonEventArgs args)
    {
        ModeToggle.IsChecked = false;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CatalogViewModel.IsSearching) && _viewModel.IsSearching)
        {
            Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Input,
                new Action(() => SearchBox.Focus()));
        }
    }
}
