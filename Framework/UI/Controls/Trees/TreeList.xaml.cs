using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TY.Framework.UI.Trees;

public partial class TreeList : UserControl
{
    public static readonly DependencyProperty RootsProperty = DependencyProperty.Register(
        nameof(Roots),
        typeof(IEnumerable),
        typeof(TreeList),
        new PropertyMetadata(null, OnRootsChanged));

    public static readonly DependencyProperty NodeTemplateProperty = DependencyProperty.Register(
        nameof(NodeTemplate),
        typeof(DataTemplate),
        typeof(TreeList),
        new PropertyMetadata(null));

    public static readonly DependencyProperty SelectedNodeProperty = DependencyProperty.Register(
        nameof(SelectedNode),
        typeof(ITreeNode),
        typeof(TreeList),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedNodeChanged));

    public static readonly DependencyProperty FilterProperty = DependencyProperty.Register(
        nameof(Filter),
        typeof(Func<ITreeNode, bool>),
        typeof(TreeList),
        new PropertyMetadata(null, OnFilterChanged));

    public static readonly DependencyProperty DropTargetProperty = DependencyProperty.Register(
        nameof(DropTarget),
        typeof(ITreeDropTarget),
        typeof(TreeList),
        new PropertyMetadata(null, OnDragDropChanged));

    public static readonly DependencyProperty IsDragEnabledProperty = DependencyProperty.Register(
        nameof(IsDragEnabled),
        typeof(bool),
        typeof(TreeList),
        new PropertyMetadata(false, OnDragDropChanged));

    public static readonly DependencyProperty SelectionModeProperty = DependencyProperty.Register(
        nameof(SelectionMode),
        typeof(SelectionMode),
        typeof(TreeList),
        new PropertyMetadata(SelectionMode.Single, OnSelectionModeChanged));

    public static readonly DependencyProperty ActivateCommandProperty = DependencyProperty.Register(
        nameof(ActivateCommand),
        typeof(ICommand),
        typeof(TreeList),
        new PropertyMetadata(null));

    private readonly TreeSource _source = new();

    private bool _syncingSelection;

    public TreeList()
    {
        InitializeComponent();

        Rows.ItemsSource = _source.Rows;
    }

    public IEnumerable? Roots
    {
        get => (IEnumerable?)GetValue(RootsProperty);
        set => SetValue(RootsProperty, value);
    }

    public DataTemplate? NodeTemplate
    {
        get => (DataTemplate?)GetValue(NodeTemplateProperty);
        set => SetValue(NodeTemplateProperty, value);
    }

    public ITreeNode? SelectedNode
    {
        get => (ITreeNode?)GetValue(SelectedNodeProperty);
        set => SetValue(SelectedNodeProperty, value);
    }

    public Func<ITreeNode, bool>? Filter
    {
        get => (Func<ITreeNode, bool>?)GetValue(FilterProperty);
        set => SetValue(FilterProperty, value);
    }

    public ITreeDropTarget? DropTarget
    {
        get => (ITreeDropTarget?)GetValue(DropTargetProperty);
        set => SetValue(DropTargetProperty, value);
    }

    public bool IsDragEnabled
    {
        get => (bool)GetValue(IsDragEnabledProperty);
        set => SetValue(IsDragEnabledProperty, value);
    }

    public SelectionMode SelectionMode
    {
        get => (SelectionMode)GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    public ICommand? ActivateCommand
    {
        get => (ICommand?)GetValue(ActivateCommandProperty);
        set => SetValue(ActivateCommandProperty, value);
    }

    public TreeSource Source => _source;

    public IReadOnlyList<ITreeNode> SelectedNodes =>
        Rows.SelectedItems.OfType<TreeRow>().Select(row => row.Node).ToList();

    public async Task<bool> RevealAsync(ITreeNode node, CancellationToken token = default)
    {
        TreeRow? row = await _source.RevealAsync(node, token);

        if (row is null)
        {
            return false;
        }

        Rows.SelectedItem = row;
        Rows.ScrollIntoView(row);

        return true;
    }

    private static void OnRootsChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TreeList list = (TreeList)sender;

        if (args.OldValue is INotifyCollectionChanged detached)
        {
            detached.CollectionChanged -= list.OnRootsCollectionChanged;
        }

        if (args.NewValue is INotifyCollectionChanged attached)
        {
            attached.CollectionChanged += list.OnRootsCollectionChanged;
        }

        list.ApplyRoots(args.NewValue as IEnumerable);
    }

    private void OnRootsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        ApplyRoots(Roots);
    }

    private void ApplyRoots(IEnumerable? roots)
    {
        _source.SetRoots(roots is null ? [] : roots.OfType<ITreeNode>().ToList());
    }

    private static void OnFilterChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((TreeList)sender)._source.ApplyFilter(args.NewValue as Func<ITreeNode, bool>);
    }

    private static void OnDragDropChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TreeList list = (TreeList)sender;

        TreeDragDrop.Configure(list.Rows, list.IsDragEnabled, () => list.DropTarget);
    }

    private static void OnSelectionModeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        ((TreeList)sender).Rows.SelectionMode = (SelectionMode)args.NewValue;
    }

    private static void OnSelectedNodeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        TreeList list = (TreeList)sender;

        if (list._syncingSelection)
        {
            return;
        }

        if (args.NewValue is not ITreeNode node)
        {
            list.Rows.SelectedItem = null;

            return;
        }

        TreeRow? row = list._source.FindRow(node);

        if (row is not null)
        {
            list.Rows.SelectedItem = row;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        _syncingSelection = true;

        try
        {
            SelectedNode = (Rows.SelectedItem as TreeRow)?.Node;
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private async void OnRowClicked(object sender, MouseButtonEventArgs args)
    {
        if (sender is not FrameworkElement { DataContext: TreeRow row })
        {
            return;
        }

        if (ActivateCommand is { } command && command.CanExecute(row.Node))
        {
            command.Execute(row.Node);
        }

        if (!row.HasChildren)
        {
            return;
        }

        try
        {
            await _source.ToggleAsync(row);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (Rows.SelectedItem is not TreeRow row)
        {
            return;
        }

        if (args.Key == Key.Right)
        {
            args.Handled = true;

            try
            {
                TreeRow? descend = await _source.MoveRightAsync(row);

                if (descend is not null)
                {
                    Rows.SelectedItem = descend;
                }
            }
            catch (OperationCanceledException)
            {
            }

            return;
        }

        if (args.Key == Key.Left)
        {
            args.Handled = true;

            TreeRow? ascend = _source.MoveLeft(row);

            if (ascend is not null)
            {
                Rows.SelectedItem = ascend;
            }
        }
    }
}
