using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Trees;

namespace TY.Tests.Framework.UI.Trees;

public abstract class TitledNode : TreeNode
{
    protected TitledNode(string title)
    {
        Title = title;
    }

    public string Title { get; }
}

public sealed class Node : TitledNode
{
    public Node(string title, params ITreeNode[] children)
        : base(title)
    {
        SetChildren(children);
    }
}

public sealed class LazyNode : TitledNode
{
    private readonly Func<CancellationToken, Task<IReadOnlyList<ITreeNode>>> _load;

    public LazyNode(string title, Func<CancellationToken, Task<IReadOnlyList<ITreeNode>>> load)
        : base(title)
    {
        _load = load;
    }

    public int Loads { get; private set; }

    public override bool HasChildren => true;

    public override async Task EnsureChildrenAsync(CancellationToken token)
    {
        Loads++;

        SetChildren(await _load(token));
    }
}

public sealed class CountingNode : ITreeNode
{
    private readonly List<ITreeNode> _children;

    public CountingNode(string title, params ITreeNode[] children)
    {
        Title = title;
        _children = [.. children];
    }

    public string Title { get; }

    public int ChildrenReads { get; private set; }

    public IReadOnlyList<ITreeNode> Children
    {
        get
        {
            ChildrenReads++;

            return _children;
        }
    }

    public bool HasChildren => _children.Count > 0;

    public bool IsExpanded { get; set; }

    public Task EnsureChildrenAsync(CancellationToken token)
    {
        return Task.CompletedTask;
    }
}
