using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.UI.Guides;
using TY.Framework.UI.Trees;

namespace TY.Framework.UI.Navigation;

public abstract class NavigationEntry
{
    private readonly Func<object> _pageFactory;

    private object? _page;

    protected NavigationEntry(string title, string iconKey, int order, Func<object> pageFactory)
    {
        Title = title;
        IconKey = iconKey;
        Order = order;
        _pageFactory = pageFactory;
    }

    public string Title { get; }

    public string IconKey { get; }

    public int Order { get; }

    public object Page => _page ??= _pageFactory();
}

public sealed class NavigationItem : NavigationEntry
{
    public NavigationItem(string title, string iconKey, int order, Func<object> pageFactory)
        : base(title, iconKey, order, pageFactory)
    {
    }
}

public sealed class NavigationLeaf : NavigationEntry, ITreeNode
{
    private static readonly IReadOnlyList<ITreeNode> NoChildren = [];

    private readonly Func<GuideTopic>? _guide;

    public NavigationLeaf(
        string groupKey,
        string title,
        string iconKey,
        int order,
        Func<object> pageFactory,
        Func<GuideTopic>? guide = null)
        : base(title, iconKey, order, pageFactory)
    {
        GroupKey = groupKey;
        _guide = guide;
    }

    public string GroupKey { get; }

    public bool HasGuide => _guide is not null;

    public Func<GuideTopic>? GuideFactory => _guide;

    public GuideTopic? Guide()
    {
        return _guide?.Invoke();
    }

    public IReadOnlyList<ITreeNode> Children => NoChildren;

    public bool HasChildren => false;

    public bool IsExpanded { get; set; }

    public Task EnsureChildrenAsync(CancellationToken token)
    {
        return Task.CompletedTask;
    }
}
