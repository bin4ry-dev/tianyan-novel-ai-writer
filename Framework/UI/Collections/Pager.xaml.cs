using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TY.Framework.UI.Collections;

public partial class Pager : UserControl
{
    public const double ListHeight = 360d;

    private static readonly DependencyProperty PagerToggleLayoutProperty = DependencyProperty.RegisterAttached(
        "PagerToggleLayout",
        typeof(bool),
        typeof(Pager),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits, OnPagerToggleLayoutChanged));

    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(
        nameof(View),
        typeof(IPagedView),
        typeof(Pager),
        new PropertyMetadata(null, OnViewChanged));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem),
        typeof(object),
        typeof(Pager),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty ItemTemplateProperty = DependencyProperty.Register(
        nameof(ItemTemplate),
        typeof(DataTemplate),
        typeof(Pager));

    public static readonly DependencyProperty ListNameProperty = DependencyProperty.Register(
        nameof(ListName),
        typeof(string),
        typeof(Pager),
        new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill),
        typeof(bool),
        typeof(Pager),
        new PropertyMetadata(false));

    private INotifyPropertyChanged? _observedView;

    public Pager()
    {
        InitializeComponent();
        HorizontalAlignment = HorizontalAlignment.Stretch;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        Rows.SetValue(PagerToggleLayoutProperty, true);
        ApplyLayout();
    }

    public IPagedView? View
    {
        get => (IPagedView?)GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    public DataTemplate? ItemTemplate
    {
        get => (DataTemplate?)GetValue(ItemTemplateProperty);
        set => SetValue(ItemTemplateProperty, value);
    }

    public string ListName
    {
        get => (string)GetValue(ListNameProperty);
        set => SetValue(ListNameProperty, value);
    }

    public bool Fill
    {
        get => (bool)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    private static void OnViewChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        Pager target = (Pager)sender;

        if (target._observedView is not null)
        {
            target._observedView.PropertyChanged -= target.OnViewPropertyChanged;
        }

        target._observedView = args.NewValue as INotifyPropertyChanged;

        if (target._observedView is not null)
        {
            target._observedView.PropertyChanged += target.OnViewPropertyChanged;
        }

        target.ApplyLayout();
    }

    private void OnViewPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IPagedView.Columns) or nameof(IPagedView.IsTwoColumns))
        {
            ApplyLayout();
        }
    }

    private static void OnPagerToggleLayoutChanged(
        DependencyObject sender,
        DependencyPropertyChangedEventArgs args)
    {
        if (sender is not CheckBox toggle || args.NewValue is not true)
        {
            return;
        }

        toggle.MinWidth = 0;
        toggle.Padding = new Thickness(6, 0, 0, 0);
        toggle.Margin = new Thickness(12, 0, 0, 0);
        toggle.HorizontalAlignment = HorizontalAlignment.Right;
        toggle.VerticalAlignment = VerticalAlignment.Center;
        toggle.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetRowSpan(toggle, 2);
    }

    private void OnRowsPreviewMouseWheel(object sender, MouseWheelEventArgs args)
    {
        ScrollViewer? rowsViewer = Descendant<ScrollViewer>(Rows);

        if (rowsViewer is not null && CanScroll(rowsViewer, args.Delta))
        {
            return;
        }

        ScrollViewer? pageViewer = ScrollableAncestor(Rows, args.Delta);

        if (pageViewer is null)
        {
            return;
        }

        args.Handled = true;

        MouseWheelEventArgs forwarded = new(args.MouseDevice, args.Timestamp, args.Delta)
        {
            RoutedEvent = Mouse.MouseWheelEvent,
            Source = args.OriginalSource
        };

        pageViewer.RaiseEvent(forwarded);
    }

    private static bool CanScroll(ScrollViewer viewer, int delta)
    {
        return delta < 0
            ? viewer.VerticalOffset < viewer.ScrollableHeight
            : delta > 0 && viewer.VerticalOffset > 0;
    }

    private static ScrollViewer? ScrollableAncestor(DependencyObject child, int delta)
    {
        DependencyObject? current = VisualTreeHelper.GetParent(child);

        while (current is not null)
        {
            if (current is ScrollViewer viewer && CanScroll(viewer, delta))
            {
                return viewer;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private static T? Descendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                return match;
            }

            if (Descendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void ApplyLayout()
    {
        if (Rows is null)
        {
            return;
        }

        string key = View?.IsTwoColumns == false
            ? "PagerOneColumnPanel"
            : "PagerTwoColumnsPanel";

        Rows.ItemsPanel = (ItemsPanelTemplate)Resources[key];
    }
}
