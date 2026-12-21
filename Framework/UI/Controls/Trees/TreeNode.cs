using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TY.Framework.UI.Trees;

public interface ITreeNode
{
    IReadOnlyList<ITreeNode> Children { get; }

    bool HasChildren { get; }

    bool IsExpanded { get; set; }

    Task EnsureChildrenAsync(CancellationToken token);
}

public abstract class TreeNode : ObservableObject, ITreeNode
{
    private readonly List<ITreeNode> _children = [];

    public IReadOnlyList<ITreeNode> Children => _children;

    public virtual bool HasChildren => _children.Count > 0;

    public virtual bool IsExpanded { get; set; }

    public virtual Task EnsureChildrenAsync(CancellationToken token)
    {
        return Task.CompletedTask;
    }

    protected void SetChildren(IEnumerable<ITreeNode> children)
    {
        _children.Clear();
        _children.AddRange(children);
    }
}
