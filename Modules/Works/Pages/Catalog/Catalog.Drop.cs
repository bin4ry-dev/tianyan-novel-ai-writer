using System;
using System.Collections.Generic;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record WorkPlacement(string WorkId, string DomainKey, string EntryId, string? ParentId, int Index);

public sealed class CatalogDrop : ITreeDropTarget
{
    private readonly WorkStorage _storage;

    private readonly Action<WorkPlacement> _apply;

    public CatalogDrop(WorkStorage storage, Action<WorkPlacement> apply)
    {
        _storage = storage;
        _apply = apply;
    }

    public bool CanDrop(TreeDropRequest request)
    {
        return Placement(request) is not null;
    }

    public void Drop(TreeDropRequest request)
    {
        if (Placement(request) is { } placement)
        {
            _apply(placement);
        }
    }

    public WorkPlacement? Placement(TreeDropRequest request)
    {
        if (request.Dragged is not WorkEntryNode dragged || request.Target is not WorkEntryNode target)
        {
            return null;
        }

        if (WorkFrame.Structural(dragged.DomainKey)
            || dragged.WorkId != target.WorkId
            || WorkDomains.Find(dragged.DomainKey) is not { } domain)
        {
            return null;
        }

        return request.Position == TreeDropPosition.Into
            ? Inside(dragged, target, domain)
            : Beside(dragged, target, domain, request.Position);
    }

    private WorkPlacement? Inside(WorkEntryNode dragged, WorkEntryNode target, WorkDomainRow domain)
    {
        if (domain.ParentKey is null || domain.ParentKey != target.DomainKey)
        {
            return null;
        }

        return new WorkPlacement(
            dragged.WorkId,
            dragged.DomainKey,
            dragged.Id,
            target.Id,
            Count(dragged, target.Id));
    }

    private WorkPlacement? Beside(
        WorkEntryNode dragged,
        WorkEntryNode target,
        WorkDomainRow domain,
        TreeDropPosition position)
    {
        if (dragged.DomainKey != target.DomainKey)
        {
            return null;
        }

        string? parent = domain.ParentKey is null ? null : target.ParentId;

        if (domain.ParentKey is not null && parent is null)
        {
            return null;
        }

        int spot = Spot(dragged, parent, target.Id);

        if (spot < 0)
        {
            return null;
        }

        return new WorkPlacement(
            dragged.WorkId,
            dragged.DomainKey,
            dragged.Id,
            parent,
            position == TreeDropPosition.After ? spot + 1 : spot);
    }

    private int Count(WorkEntryNode dragged, string? parentId)
    {
        IReadOnlyList<WorkIndexEntry> rows = _storage.Entries(dragged.WorkId, dragged.DomainKey);
        int count = 0;

        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].ParentId == parentId && rows[index].Id != dragged.Id)
            {
                count++;
            }
        }

        return count;
    }

    private int Spot(WorkEntryNode dragged, string? parentId, string targetId)
    {
        if (targetId == dragged.Id)
        {
            return -1;
        }

        IReadOnlyList<WorkIndexEntry> rows = _storage.Entries(dragged.WorkId, dragged.DomainKey);
        WorkIndexEntry? target = null;

        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].Id == targetId)
            {
                target = rows[index];

                break;
            }
        }

        if (target is null || target.ParentId != parentId)
        {
            return -1;
        }

        int spot = 0;

        for (int index = 0; index < rows.Count; index++)
        {
            WorkIndexEntry row = rows[index];

            if (row.ParentId != parentId || row.Id == dragged.Id || ReferenceEquals(row, target))
            {
                continue;
            }

            if (WorkStorage.Compare(row, target) < 0)
            {
                spot++;
            }
        }

        return spot;
    }
}
