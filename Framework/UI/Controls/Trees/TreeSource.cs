using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.UI.Trees;

public sealed class TreeSource
{
    private readonly TreeRowCollection _rows = [];

    private readonly Dictionary<TreeRow, CancellationTokenSource> _loading = [];

    private IReadOnlyList<ITreeNode> _roots = [];

    private Func<ITreeNode, bool>? _filter;

    private HashSet<ITreeNode>? _visible;

    private HashSet<ITreeNode>? _expandedBeforeFilter;

    public TreeSource()
    {
        Rows = new ReadOnlyObservableCollection<TreeRow>(_rows);
    }

    public ReadOnlyObservableCollection<TreeRow> Rows { get; }

    public bool IsFiltered => _filter is not null;

    public void SetRoots(IEnumerable<ITreeNode> roots)
    {
        CancelLoads();

        _roots = roots as IReadOnlyList<ITreeNode> ?? roots.ToList();

        Rebuild();
    }

    public void ApplyFilter(Func<ITreeNode, bool>? filter)
    {
        if (filter is not null && _filter is null)
        {
            _expandedBeforeFilter = CollectExpanded();
        }

        _filter = filter;

        if (filter is null && _expandedBeforeFilter is not null)
        {
            RestoreExpanded(_expandedBeforeFilter);
            _expandedBeforeFilter = null;
        }

        Rebuild();
    }

    public Task ToggleAsync(TreeRow row, CancellationToken token = default)
    {
        if (row.IsExpanded)
        {
            Collapse(row);

            return Task.CompletedTask;
        }

        return ExpandAsync(row, token);
    }

    public async Task ExpandAsync(TreeRow row, CancellationToken token = default)
    {
        if (row.IsExpanded || !row.HasChildren)
        {
            return;
        }

        if (row.Node.Children.Count == 0 && !await LoadAsync(row, token))
        {
            return;
        }

        if (_rows.IndexOf(row) < 0)
        {
            return;
        }

        if (_filter is null)
        {
            row.Node.IsExpanded = true;

            if (!row.Node.IsExpanded)
            {
                return;
            }
        }

        int index = _rows.IndexOf(row);

        if (index < 0)
        {
            return;
        }

        row.IsExpanded = true;

        List<TreeRow> children = [];

        IReadOnlyList<ITreeNode> nodes = row.Node.Children;

        for (int child = 0; child < nodes.Count; child++)
        {
            Build(nodes[child], row.Level + 1, children, _visible);
        }

        _rows.InsertRange(index + 1, children);
    }

    public void Collapse(TreeRow row)
    {
        if (_loading.TryGetValue(row, out CancellationTokenSource? pending))
        {
            pending.Cancel();
        }

        if (!row.IsExpanded)
        {
            return;
        }

        int index = _rows.IndexOf(row);

        if (index < 0)
        {
            return;
        }

        row.IsExpanded = false;

        if (_filter is null)
        {
            row.Node.IsExpanded = false;
        }

        int count = 0;

        while (index + 1 + count < _rows.Count && _rows[index + 1 + count].Level > row.Level)
        {
            count++;
        }

        _rows.RemoveRange(index + 1, count);
    }

    public async Task<TreeRow?> MoveRightAsync(TreeRow row, CancellationToken token = default)
    {
        if (row.HasChildren && !row.IsExpanded)
        {
            await ExpandAsync(row, token);

            return null;
        }

        int index = _rows.IndexOf(row);

        return index >= 0 && index + 1 < _rows.Count && _rows[index + 1].Level > row.Level
            ? _rows[index + 1]
            : null;
    }

    public TreeRow? MoveLeft(TreeRow row)
    {
        if (row.IsExpanded)
        {
            Collapse(row);

            return null;
        }

        int index = _rows.IndexOf(row);

        for (int above = index - 1; above >= 0; above--)
        {
            if (_rows[above].Level < row.Level)
            {
                return _rows[above];
            }
        }

        return null;
    }

    public async Task<TreeRow?> RevealAsync(ITreeNode node, CancellationToken token = default)
    {
        List<ITreeNode> path = [];

        if (!TryFindPath(_roots, node, path))
        {
            return null;
        }

        for (int depth = 0; depth < path.Count - 1; depth++)
        {
            TreeRow? ancestor = FindRow(path[depth]);

            if (ancestor is null)
            {
                return null;
            }

            await ExpandAsync(ancestor, token);
        }

        return FindRow(node);
    }

    public TreeRow? FindRow(ITreeNode node)
    {
        for (int index = 0; index < _rows.Count; index++)
        {
            if (ReferenceEquals(_rows[index].Node, node))
            {
                return _rows[index];
            }
        }

        return null;
    }

    public IReadOnlyList<ITreeNode> ExpandedNodes()
    {
        return CollectExpanded().ToList();
    }

    private async Task<bool> LoadAsync(TreeRow row, CancellationToken token)
    {
        CancellationTokenSource source = CancellationTokenSource.CreateLinkedTokenSource(token);

        _loading[row] = source;
        row.IsLoading = true;

        try
        {
            await row.Node.EnsureChildrenAsync(source.Token);

            return !source.IsCancellationRequested;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            row.IsLoading = false;
            _loading.Remove(row);
            source.Dispose();
        }
    }

    private void CancelLoads()
    {
        foreach (CancellationTokenSource pending in _loading.Values.ToList())
        {
            pending.Cancel();
        }
    }

    private void Rebuild()
    {
        _visible = _filter is null ? null : MarkVisible();

        List<TreeRow> built = [];

        for (int index = 0; index < _roots.Count; index++)
        {
            Build(_roots[index], 0, built, _visible);
        }

        _rows.Reset(built);
    }

    private HashSet<ITreeNode> MarkVisible()
    {
        HashSet<ITreeNode> visible = [];

        for (int index = 0; index < _roots.Count; index++)
        {
            Mark(_roots[index], visible);
        }

        return visible;
    }

    private bool Mark(ITreeNode node, HashSet<ITreeNode> visible)
    {
        bool descendantMatched = false;

        IReadOnlyList<ITreeNode> children = node.Children;

        for (int index = 0; index < children.Count; index++)
        {
            descendantMatched |= Mark(children[index], visible);
        }

        if (!descendantMatched && !_filter!(node))
        {
            return false;
        }

        visible.Add(node);

        return true;
    }

    private void Build(ITreeNode node, int level, List<TreeRow> into, HashSet<ITreeNode>? visible)
    {
        if (visible is not null && !visible.Contains(node))
        {
            return;
        }

        bool expanded = visible is null
            ? node.HasChildren && node.IsExpanded
            : HasVisibleChild(node, visible);

        TreeRow row = new(node, level) { IsExpanded = expanded };
        into.Add(row);

        if (!expanded)
        {
            return;
        }

        IReadOnlyList<ITreeNode> children = node.Children;

        for (int index = 0; index < children.Count; index++)
        {
            Build(children[index], level + 1, into, visible);
        }
    }

    private static bool HasVisibleChild(ITreeNode node, HashSet<ITreeNode> visible)
    {
        IReadOnlyList<ITreeNode> children = node.Children;

        for (int index = 0; index < children.Count; index++)
        {
            if (visible.Contains(children[index]))
            {
                return true;
            }
        }

        return false;
    }

    private HashSet<ITreeNode> CollectExpanded()
    {
        HashSet<ITreeNode> expanded = [];

        void Walk(IReadOnlyList<ITreeNode> nodes)
        {
            for (int index = 0; index < nodes.Count; index++)
            {
                ITreeNode node = nodes[index];

                if (node.IsExpanded)
                {
                    expanded.Add(node);
                }

                Walk(node.Children);
            }
        }

        Walk(_roots);

        return expanded;
    }

    private void RestoreExpanded(HashSet<ITreeNode> expanded)
    {
        void Walk(IReadOnlyList<ITreeNode> nodes)
        {
            for (int index = 0; index < nodes.Count; index++)
            {
                ITreeNode node = nodes[index];

                node.IsExpanded = expanded.Contains(node);

                Walk(node.Children);
            }
        }

        Walk(_roots);
    }

    private static bool TryFindPath(IReadOnlyList<ITreeNode> nodes, ITreeNode target, List<ITreeNode> path)
    {
        for (int index = 0; index < nodes.Count; index++)
        {
            ITreeNode node = nodes[index];

            path.Add(node);

            if (ReferenceEquals(node, target) || TryFindPath(node.Children, target, path))
            {
                return true;
            }

            path.RemoveAt(path.Count - 1);
        }

        return false;
    }
}
