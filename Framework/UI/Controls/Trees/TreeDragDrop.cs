using System;
using System.Collections;
using System.Windows;
using GongSolutions.Wpf.DragDrop;
using Gong = GongSolutions.Wpf.DragDrop;

namespace TY.Framework.UI.Trees;

internal static class TreeDragDrop
{
    public static void Configure(DependencyObject host, bool canDrag, Func<ITreeDropTarget?> dropTarget)
    {
        host.SetValue(Gong.DragDrop.IsDragSourceProperty, canDrag);
        host.SetValue(Gong.DragDrop.IsDropTargetProperty, dropTarget() is not null);
        host.SetValue(Gong.DragDrop.DropHandlerProperty, new TreeDropAdapter(dropTarget));
        host.SetValue(Gong.DragDrop.UseDefaultDragAdornerProperty, true);
    }
}

internal sealed class TreeDropAdapter : IDropTarget
{
    private readonly Func<ITreeDropTarget?> _target;

    private readonly TreeDropResolver _resolver = new();

    public TreeDropAdapter(Func<ITreeDropTarget?> target)
    {
        _target = target;
    }

    public void DragOver(IDropInfo info)
    {
        bool allowed = Resolve(info) is not null;

        info.Effects = allowed ? DragDropEffects.Move : DragDropEffects.None;
        info.DropTargetAdorner = Position(info.InsertPosition) == TreeDropPosition.Into
            ? DropTargetAdorners.Highlight
            : DropTargetAdorners.Insert;
    }

    public void Drop(IDropInfo info)
    {
        TreeDropRequest? request = Resolve(info);

        _resolver.Forget();

        if (request is null)
        {
            return;
        }

        _target()?.Drop(request);
    }

    private TreeDropRequest? Resolve(IDropInfo info)
    {
        ITreeDropTarget? target = _target();

        if (target is null)
        {
            return null;
        }

        TreeDropRequest? request = _resolver.Resolve(Single(info.Data), info.TargetItem, Position(info.InsertPosition));

        return request is not null && target.CanDrop(request) ? request : null;
    }

    private static object? Single(object? data)
    {
        if (data is not IEnumerable sequence || data is string)
        {
            return data;
        }

        object? single = null;

        foreach (object item in sequence)
        {
            if (single is not null)
            {
                return null;
            }

            single = item;
        }

        return single;
    }

    private static TreeDropPosition Position(RelativeInsertPosition position)
    {
        if (position.HasFlag(RelativeInsertPosition.TargetItemCenter))
        {
            return TreeDropPosition.Into;
        }

        return position.HasFlag(RelativeInsertPosition.AfterTargetItem)
            ? TreeDropPosition.After
            : TreeDropPosition.Before;
    }
}
