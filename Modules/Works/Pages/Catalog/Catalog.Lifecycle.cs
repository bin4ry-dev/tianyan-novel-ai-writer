using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record CatalogTarget(string WorkId, string DomainKey, string? ParentId, string? CategoryKey);

public sealed class CatalogLifecycle
{
    private readonly WorkLibrary _library;

    private readonly WorkStructure _structure;

    private readonly WorkScope _scope;

    private readonly WorkActivation _activation;

    private readonly WorkRemovals _removals;

    private readonly WorkRevisions _revisions;

    private readonly WorkDeletion _deletion;

    private readonly CatalogTree _tree;

    private readonly SheetPages _sheets;

    private readonly ProsePages _prose;

    private readonly WorkSwitch _switch;

    private readonly IInput _input;

    private readonly IConfirm _confirm;

    public CatalogLifecycle(
        WorkLibrary library,
        WorkStructure structure,
        WorkScope scope,
        WorkActivation activation,
        WorkRemovals removals,
        WorkRevisions revisions,
        WorkDeletion deletion,
        CatalogTree tree,
        SheetPages sheets,
        ProsePages prose,
        WorkSwitch workSwitch,
        IInput input,
        IConfirm confirm)
    {
        _library = library;
        _structure = structure;
        _scope = scope;
        _activation = activation;
        _removals = removals;
        _revisions = revisions;
        _deletion = deletion;
        _tree = tree;
        _sheets = sheets;
        _prose = prose;
        _switch = workSwitch;
        _input = input;
        _confirm = confirm;
    }

    public static CatalogTarget? Target(ITreeNode? selected, WorkTreeMode mode)
    {
        switch (selected)
        {
            case WorkNode work when mode == WorkTreeMode.Manuscript:
                return new CatalogTarget(work.Id, WorkDomains.VolumeKey, null, null);

            case WorkCategoryNode category:
                return WorkDomains.Find(category.DomainKey) is { CategorySource: WorkCategorySource.Volumes } volumeSourced
                    ? volumeSourced.ParentKey is null
                        ? null
                        : new CatalogTarget(category.WorkId, category.DomainKey, category.Key, null)
                    : new CatalogTarget(category.WorkId, category.DomainKey, null, category.Key);

            case WorkEntryNode entry:
                return new CatalogTarget(
                    entry.WorkId,
                    entry.DomainKey,
                    entry.ParentId,
                    entry.CategoryKey ?? WorkCategories.Fallback(entry.DomainKey)?.Key);

            default:
                return null;
        }
    }

    public async Task<WorkIndexEntry?> CreateEntryAsync(CatalogTarget target, CancellationToken token)
    {
        return await _structure.CreateAsync(
            target.WorkId,
            target.DomainKey,
            target.ParentId,
            target.CategoryKey,
            token);
    }

    public async Task<bool> RenameAsync(ITreeNode? selected, CancellationToken token)
    {
        if (selected is not WorkTreeNode node)
        {
            return false;
        }

        string? title = _input.Ask(new InputRequest(
            WorksText.MenuRename,
            FormText.Name,
            node.Title,
            FormText.Confirm));

        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        string trimmed = title.Trim();

        bool renamed = node switch
        {
            WorkNode work => await _library.RenameAsync(work.Id, trimmed, token),
            WorkEntryNode entry => await _structure.RenameAsync(entry.WorkId, entry.DomainKey, entry.Id, trimmed, token),
            _ => false
        };

        if (!renamed)
        {
            return false;
        }

        _tree.Retitle(node.NodeKey, trimmed);

        if (node is WorkNode renamedWork)
        {
            _scope.Retitle(renamedWork.Id, trimmed);

            if (_scope.ActiveWorkId == renamedWork.Id)
            {
                _activation.Remember(renamedWork.Id, trimmed);
            }
        }

        if (node is WorkEntryNode renamedEntry)
        {
            _sheets.Retitle(renamedEntry.WorkId, renamedEntry.DomainKey, renamedEntry.Id, trimmed);

            if (ProsePages.Opens(renamedEntry.DomainKey))
            {
                _prose.Retitle(renamedEntry.WorkId, renamedEntry.Id, trimmed);
            }
        }

        return true;
    }

    public async Task<WorkCategoryRow?> RecategorizeAsync(
        WorkEntryNode entry,
        string? categoryKey,
        CancellationToken token)
    {
        if (categoryKey is null || WorkCategories.Find(entry.DomainKey, categoryKey) is not { } wanted)
        {
            return null;
        }

        return await _structure.SortAsync(entry.WorkId, entry.DomainKey, entry.Id, wanted.Key, token)
            ? wanted
            : null;
    }

    public async Task<bool> RemoveWorkAsync(WorkNode work, CancellationToken token)
    {
        if (!_switch.Releasable(work.Id, work.Title))
        {
            return false;
        }

        WorkRemoval scope = await _removals.MeasureWorkAsync(work.Id, token);

        if (!_confirm.Ask(new ConfirmRequest(
            WorksText.MenuDelete,
            WorksText.MessageDeleteWork(work.Title, scope.Volumes, scope.Chapters, scope.Entries, scope.Words),
            WorksText.MenuDelete)))
        {
            return false;
        }

        return _switch.Releasable(work.Id, work.Title) && await _deletion.RemoveAsync(work.Id, token);
    }

    public async Task<bool> RemoveEntryAsync(WorkEntryNode entry, CancellationToken token)
    {
        WorkRemoval scope = await _removals.MeasureAsync(entry.WorkId, entry.DomainKey, entry.Id, token);
        IReadOnlyList<WorkReferrer> referrers = await _removals.ReferrersAsync(
            entry.WorkId,
            entry.DomainKey,
            entry.Id,
            token);

        if (!_confirm.Ask(new ConfirmRequest(
            WorksText.MenuDelete,
            Warning(entry.Title, scope, referrers.Count),
            WorksText.MenuDelete)))
        {
            return false;
        }

        if (referrers.Count > 0)
        {
            await Task.Run(() => _revisions.MarkDownstream(entry.WorkId, entry.DomainKey, entry.Id, token), token);
        }

        WorkDetach detached = await _removals.RemoveAndDetachAsync(
            entry.WorkId,
            entry.DomainKey,
            entry.Id,
            token);

        if (!detached.Removed)
        {
            return false;
        }

        _scope.Drop(entry.WorkId, detached.Dropped);

        return true;
    }

    private static string Warning(string title, WorkRemoval scope, int referrers)
    {
        string message = WorksText.MessageDeleteEntry(title, scope.Total, scope.Words);

        if (scope.Records > 0)
        {
            message = string.Concat(message, Environment.NewLine, WorksText.MessageDeleteLedger(title, scope.Records));
        }

        return referrers == 0
            ? message
            : string.Concat(message, Environment.NewLine, WorksText.MessageDeleteReferrers(referrers));
    }
}
