using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public partial class ConversationPage : UserControl
{
    private readonly MessageScroller _scroller = new();

    private readonly ConversationViewModel _viewModel;

    private Window? _window;

    public ConversationPage(ConversationViewModel viewModel)
    {
        InitializeComponent();

        Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

        _viewModel = viewModel;

        DataContext = viewModel;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        KeyDown += OnPageKeyDown;
    }

    private void OnLocateRequested(ChatBubble bubble)
    {
        MessageList.ScrollIntoView(bubble);
        MessageList.SelectedItem = bubble;
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        _viewModel.PlanBar.LocateRequested -= OnLocateRequested;
        _viewModel.PlanBar.LocateRequested += OnLocateRequested;

        ChatDocuments.Warm(Dispatcher);

        _scroller.Attach(MessageList);

        _window = Window.GetWindow(this);

        if (_window is not null)
        {
            _window.PreviewMouseDown += OnWindowMouseDown;
        }

        if (DataContext is ConversationViewModel viewModel && viewModel.LoadCommand.CanExecute(null))
        {
            viewModel.LoadCommand.Execute(null);
        }

        Composer.FocusInput();
    }

    private void OnPageKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Handled || args.Key != Key.Escape || DataContext is not ConversationViewModel viewModel)
        {
            return;
        }

        if (viewModel.StopCommand.CanExecute(null))
        {
            viewModel.StopCommand.Execute(null);
            args.Handled = true;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        _viewModel.PlanBar.LocateRequested -= OnLocateRequested;

        _scroller.Detach();

        if (_window is not null)
        {
            _window.PreviewMouseDown -= OnWindowMouseDown;
            _window = null;
        }
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs args)
    {
        if (MessageList.SelectedItem is null)
        {
            return;
        }

        if (args.OriginalSource is DependencyObject source
            && MessageList.ContainerFromElement(source) is ListBoxItem)
        {
            return;
        }

        MessageList.SelectedItem = null;
    }

    private void OnMessageClicked(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is DependencyObject source
            && MessageList.ContainerFromElement(source) is ListBoxItem item)
        {
            item.IsSelected = true;
        }
    }

    private void OnTreeClicked(object sender, MouseButtonEventArgs args)
    {
        if (DataContext is ConversationViewModel { Catalog.SelectedNode: WorkDomainNode })
        {
            ConversationsToggle.IsChecked = false;
        }
    }

    private void OnMenuClicked(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { ContextMenu: { } menu } button)
        {
            return;
        }

        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
}
