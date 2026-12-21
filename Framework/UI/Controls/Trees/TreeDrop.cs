using System.Collections.Generic;

namespace TY.Framework.UI.Trees;

public enum TreeDropPosition
{
    Before,
    After,
    Into
}

public sealed record TreeDropRequest(ITreeNode Dragged, ITreeNode Target, TreeDropPosition Position);

public interface ITreeDropTarget
{
    bool CanDrop(TreeDropRequest request);

    void Drop(TreeDropRequest request);
}

public static class TreeDrop
{
    public static TreeDropRequest? Translate(object? dragged, object? target, TreeDropPosition position)
    {
        ITreeNode? from = Unwrap(dragged);
        ITreeNode? to = Unwrap(target);

        if (from is null || to is null || ReferenceEquals(from, to))
        {
            return null;
        }

        if (Contains(from, to))
        {
            return null;
        }

        return new TreeDropRequest(from, to, position);
    }

    private static ITreeNode? Unwrap(object? item)
    {
        return item switch
        {
            TreeRow row => row.Node,
            ITreeNode node => node,
            _ => null
        };
    }

    private static bool Contains(ITreeNode ancestor, ITreeNode candidate)
    {
        IReadOnlyList<ITreeNode> children = ancestor.Children;

        for (int index = 0; index < children.Count; index++)
        {
            ITreeNode child = children[index];

            if (ReferenceEquals(child, candidate) || Contains(child, candidate))
            {
                return true;
            }
        }

        return false;
    }
}

public sealed class TreeDropResolver
{
    private object? _dragged;

    private object? _target;

    private TreeDropPosition _position;

    private TreeDropRequest? _request;

    private bool _resolved;

    public TreeDropRequest? Resolve(object? dragged, object? target, TreeDropPosition position)
    {
        if (_resolved
            && ReferenceEquals(dragged, _dragged)
            && ReferenceEquals(target, _target)
            && position == _position)
        {
            return _request;
        }

        _dragged = dragged;
        _target = target;
        _position = position;
        _request = TreeDrop.Translate(dragged, target, position);
        _resolved = true;

        return _request;
    }

    public void Forget()
    {
        _dragged = null;
        _target = null;
        _request = null;
        _resolved = false;
    }
}
