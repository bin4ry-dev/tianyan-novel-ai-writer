using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TY.Framework.UI.Chat;

public sealed class MessageScroller
{
    public const double LeaveDistance = 50;

    public const double ReturnDistance = 20;

    private ItemsControl? _list;

    private ScrollViewer? _viewer;

    private bool _following = true;

    private bool _queued;

    private double? _selectionOffset;

    private Control? _pressedBody;

    private bool _pressedFollowing;

    public bool IsFollowing => _following;

    public ScrollViewer? Viewer => _viewer;

    public int Flushes { get; private set; }

    public bool Attach(ItemsControl list)
    {
        Detach();

        _list = list;
        list.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnTextPressed), true);
        list.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnTextReleased), true);
        list.AddHandler(UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnThinkingWheel), true);

        list.ApplyTemplate();
        list.UpdateLayout();

        _viewer = Find(list);

        if (_viewer is null)
        {
            list.Loaded += OnListLoaded;

            return false;
        }

        _viewer.ScrollChanged += OnScrollChanged;

        Queue();

        return true;
    }

    public void Detach()
    {
        if (_viewer is not null)
        {
            _viewer.ScrollChanged -= OnScrollChanged;
            _viewer = null;
        }

        if (_list is not null)
        {
            _list.Loaded -= OnListLoaded;
            _list.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(OnTextPressed));
            _list.RemoveHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler(OnTextReleased));
            _list.RemoveHandler(UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnThinkingWheel));
            _list = null;
        }

        _following = true;
        _queued = false;
        _selectionOffset = null;
        _pressedBody = null;
    }

    public void Queue()
    {
        if (_queued || !_following || _viewer is null)
        {
            return;
        }

        _queued = true;

        _viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Flush));
    }

    public void Flush()
    {
        _queued = false;

        if (!_following || _viewer is null)
        {
            return;
        }

        Flushes++;

        _viewer.UpdateLayout();

        _viewer.ScrollToEnd();
    }

    private void OnListLoaded(object sender, RoutedEventArgs args)
    {
        if (sender is ItemsControl list)
        {
            Attach(list);
        }
    }

    private void OnTextPressed(object sender, MouseButtonEventArgs args)
    {
        DependencyObject? source = args.OriginalSource as DependencyObject;

        while (source is not null && !ReferenceEquals(source, _list))
        {
            if (source is ChatMessageBody or ChatThinkingText)
            {
                _pressedBody = (Control)source;
                _pressedFollowing = _following;
                _following = false;
                _selectionOffset = _viewer?.VerticalOffset;

                return;
            }

            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }
    }

    private void OnTextReleased(object sender, MouseButtonEventArgs args)
    {
        if (_pressedBody is not { } body)
        {
            return;
        }

        _pressedBody = null;

        string selected = body is ChatMessageBody message
            ? message.SelectionText(args.OriginalSource as DependencyObject)
            : ((ChatThinkingText)body).SelectedText;

        if (selected.Length == 0)
        {
            _selectionOffset = null;
            _following = _pressedFollowing;
            Queue();
        }
    }

    private void OnThinkingWheel(object sender, MouseWheelEventArgs args)
    {
        if (args.Handled || args.Delta == 0)
        {
            return;
        }

        bool thinking = false;
        ScrollViewer? target = null;
        DependencyObject? source = args.OriginalSource as DependencyObject;

        while (source is not null)
        {
            thinking |= source is ChatThinkingText
                || source is ListBox { DataContext: ChatBubble { Kind: ChatBubbleKind.Reasoning } };

            if (target is null && source is ScrollViewer viewer)
            {
                bool movable = args.Delta > 0
                    ? viewer.VerticalOffset > 0.5
                    : viewer.VerticalOffset < viewer.ScrollableHeight - 0.5;

                if (movable)
                {
                    target = viewer;
                }
            }

            if (ReferenceEquals(source, _list))
            {
                break;
            }

            source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        }

        if (thinking && target is not null)
        {
            args.Handled = true;
            target.RaiseEvent(new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = target
            });
        }
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (!ReferenceEquals(args.OriginalSource, _viewer))
        {
            return;
        }

        if (_selectionOffset is null
            && args.ViewportHeightChange == 0
            && (args.VerticalChange < 0 || (!_following && args.VerticalChange > 0)))
        {
            Judge();
        }

        if (args.ExtentHeightChange != 0 || args.ViewportHeightChange != 0)
        {
            if (_selectionOffset is { } parked)
            {
                _viewer?.ScrollToVerticalOffset(parked);
            }
            else
            {
                Queue();
            }

            return;
        }

        if (args.VerticalChange != 0)
        {
            if (_selectionOffset is { } parked && _viewer is not null && Math.Abs(_viewer.VerticalOffset - parked) < 0.5)
            {
                return;
            }

            _selectionOffset = null;
            Judge();
        }
    }

    private void Judge()
    {
        if (_viewer is null)
        {
            return;
        }

        double remaining = _viewer.ScrollableHeight - _viewer.VerticalOffset;

        if (_following && remaining > LeaveDistance)
        {
            _following = false;

            return;
        }

        if (!_following && remaining <= ReturnDistance)
        {
            _following = true;
        }
    }

    private static ScrollViewer? Find(DependencyObject root)
    {
        if (root is ScrollViewer found)
        {
            return found;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            if (Find(VisualTreeHelper.GetChild(root, index)) is { } viewer)
            {
                return viewer;
            }
        }

        return null;
    }
}
