using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TY.Framework.UI.Trees;

public partial class TreeRow : ObservableObject
{
    public const double IndentStep = 14;

    public TreeRow(ITreeNode node, int level)
    {
        Node = node;
        Level = level;
    }

    public ITreeNode Node { get; }

    public int Level { get; }

    public Thickness Indent => new(Level * IndentStep, 0, 0, 0);

    public bool HasChildren => Node.HasChildren;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isLoading;
}

public sealed class TreeRowCollection : ObservableCollection<TreeRow>
{
    public const int BulkThreshold = 16;

    public void InsertRange(int index, IReadOnlyList<TreeRow> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        if (rows.Count <= BulkThreshold)
        {
            for (int offset = 0; offset < rows.Count; offset++)
            {
                Insert(index + offset, rows[offset]);
            }

            return;
        }

        CheckReentrancy();

        for (int offset = 0; offset < rows.Count; offset++)
        {
            Items.Insert(index + offset, rows[offset]);
        }

        RaiseReset();
    }

    public void RemoveRange(int index, int count)
    {
        if (count <= 0)
        {
            return;
        }

        if (count <= BulkThreshold)
        {
            for (int removed = 0; removed < count; removed++)
            {
                RemoveAt(index);
            }

            return;
        }

        CheckReentrancy();

        for (int removed = 0; removed < count; removed++)
        {
            Items.RemoveAt(index);
        }

        RaiseReset();
    }

    public void Reset(IReadOnlyList<TreeRow> rows)
    {
        CheckReentrancy();

        Items.Clear();

        foreach (TreeRow row in rows)
        {
            Items.Add(row);
        }

        RaiseReset();
    }

    private void RaiseReset()
    {
        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
