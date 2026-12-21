using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace TY.Modules.Works;

public partial class ProsePage : UserControl
{
    public const int TickSeconds = 1;

    private readonly ProseViewModel _viewModel;

    private readonly DispatcherTimer _timer;

    public ProsePage(ProseViewModel viewModel)
    {
        InitializeComponent();

        _viewModel = viewModel;
        DataContext = viewModel;

        Body.UndoLimit = ProseViewModel.UndoDepth;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(TickSeconds)
        };

        _timer.Tick += OnTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _timer.Start();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _timer.Stop();

        _viewModel.Flush();
    }

    private void OnTick(object? sender, EventArgs args)
    {
        if (_viewModel.IdleCommand.CanExecute(null))
        {
            _viewModel.IdleCommand.Execute(null);
        }
    }

    private void OnBodyDoubleClicked(object sender, MouseButtonEventArgs args)
    {
        if (Body.Text.Length == 0)
        {
            return;
        }

        Body.SelectAll();

        args.Handled = true;
    }
}
