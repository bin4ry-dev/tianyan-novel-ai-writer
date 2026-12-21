using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public enum WorkTreeMode
{
    Manuscript,
    Concept,
    Ledger
}

public sealed record WorkModeRow(WorkTreeMode Mode, string Title, int Order);

public static class WorkModes
{
    public const WorkTreeMode Default = WorkTreeMode.Manuscript;

    public static IReadOnlyList<WorkModeRow> Table { get; } =
    [
        new WorkModeRow(WorkTreeMode.Manuscript, WorksText.ModeManuscript, 100),
        new WorkModeRow(WorkTreeMode.Concept, WorksText.ModeConcept, 200),
        new WorkModeRow(WorkTreeMode.Ledger, WorksText.ModeLedger, 300)
    ];

    public static WorkModeRow Find(WorkTreeMode mode)
    {
        return Table.FirstOrDefault(row => row.Mode == mode) ?? Table[0];
    }
}

public sealed class WorkTreeBuilder
{
    private readonly WorkStructure _structure;

    private readonly WorkEntries _entries;

    public WorkTreeBuilder(WorkStructure structure, WorkEntries entries)
    {
        _structure = structure;
        _entries = entries;
    }

    public IReadOnlyList<WorkNode> Manuscript(IReadOnlyList<WorkItem> works, Func<WorkNode, bool>? activate = null)
    {
        return [.. works.Select(item => new WorkNode(item, VolumesAsync, activate))];
    }

    public async Task<IReadOnlyList<ITreeNode>> ConceptAsync(string workId, CancellationToken token = default)
    {
        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await _structure.SnapshotAsync(workId, token);

        IReadOnlyList<WorkIndexEntry> volumes = Rows(snapshot, WorkDomains.VolumeKey);

        return
        [
            .. WorkDomains.Branches
                .OrderBy(branch => branch.Order)
                .Select(branch => new WorkBranchNode(
                    branch,
                    WorkDomains
                        .InBranch(branch.Key)
                        .Select(domain => new WorkDomainNode(
                            workId,
                            domain,
                            Categories(workId, domain, Rows(snapshot, domain.Key), volumes),
                            true))))
        ];
    }

    public async Task<IReadOnlyList<ITreeNode>> ReferenceTreeAsync(
        string workId,
        CancellationToken token = default)
    {
        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await _structure.SnapshotAsync(workId, token);

        IReadOnlyList<WorkIndexEntry> volumes = Rows(snapshot, WorkDomains.VolumeKey);

        return
        [
            .. WorkDomains.Branches
                .OrderBy(branch => branch.Order)
                .Select(branch => new WorkBranchNode(
                    branch,
                    WorkDomains
                        .InBranch(branch.Key)
                        .Where(domain => domain.HasIndex)
                        .Select(domain => new WorkDomainNode(
                            workId,
                            domain,
                            Categories(workId, domain, Rows(snapshot, domain.Key), volumes),
                            true))))
        ];
    }

    public static GenerationReference? Reference(ITreeNode? node)
    {
        return node is WorkEntryNode entry
            ? new GenerationReference(entry.DomainKey, entry.Id, entry.Label)
            : null;
    }

    public Task<IReadOnlyList<ITreeNode>> LedgerAsync(string workId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();

        IReadOnlyList<ITreeNode> roots =
        [
            new WorkLedgerNode(
                workId,
                WorkLedgerLeaves.Keys.Select(leaf => new WorkLedgerLeafNode(workId, leaf)))
        ];

        return Task.FromResult(roots);
    }

    public IReadOnlyList<WorkNode> Conversations(
        IReadOnlyList<WorkItem> works,
        Func<string, CancellationToken, Task<IReadOnlyList<ConversationRow>>>? sessions = null)
    {
        return [.. works.Select(item => new WorkNode(item, (node, token) => BranchesAsync(node, sessions, token)))];
    }

    private static async Task<IReadOnlyList<ITreeNode>> BranchesAsync(
        WorkNode node,
        Func<string, CancellationToken, Task<IReadOnlyList<ConversationRow>>>? sessions,
        CancellationToken token)
    {
        if (sessions is null)
        {
            return Sessions(node.Id);
        }

        IReadOnlyList<ConversationRow> rows = await sessions(node.Id, token);

        return
        [
            .. rows
                .OrderByDescending(row => row.SpokeAt)
                .Select(row => new WorkSessionNode(node.Id, row)),
            .. Sessions(node.Id)
        ];
    }

    public static void CollapseOthers(IEnumerable<ITreeNode> roots, WorkNode kept)
    {
        foreach (ITreeNode node in roots)
        {
            if (node is WorkNode work && !ReferenceEquals(work, kept))
            {
                work.Reset();
                work.IsExpanded = false;
            }
        }
    }

    public static async Task RestoreAsync(
        IEnumerable<ITreeNode> nodes,
        ISet<string> expanded,
        CancellationToken token = default)
    {
        foreach (ITreeNode node in nodes)
        {
            token.ThrowIfCancellationRequested();

            if (node is not WorkTreeNode work || !expanded.Contains(work.NodeKey))
            {
                continue;
            }

            await work.EnsureChildrenAsync(token);

            work.IsExpanded = true;

            await RestoreAsync(work.Children, expanded, token);
        }
    }

    public static void CollectExpanded(IEnumerable<ITreeNode> nodes, ISet<string> into)
    {
        foreach (ITreeNode node in nodes)
        {
            if (node is not WorkTreeNode work)
            {
                continue;
            }

            if (work.IsExpanded)
            {
                into.Add(work.NodeKey);
            }

            CollectExpanded(work.Children, into);
        }
    }

    public static void Retitle(IEnumerable<ITreeNode> nodes, string nodeKey, string title)
    {
        foreach (ITreeNode node in nodes)
        {
            if (node is not WorkTreeNode work)
            {
                continue;
            }

            if (work.NodeKey == nodeKey)
            {
                work.Title = title;
            }

            Retitle(work.Children, nodeKey, title);
        }
    }

    private static IReadOnlyList<ITreeNode> Sessions(string workId)
    {
        return
        [
            .. WorkDomains.SessionBranches
                .OrderBy(branch => branch.Order)
                .Select(branch => new WorkBranchNode(
                    branch with { Name = WorksText.BranchReadOnly(branch.Name) },
                    WorkDomains
                        .InSessionBranch(branch.Key)
                        .Select(domain => new WorkDomainNode(workId, domain, []))))
        ];
    }

    private static IReadOnlyList<ITreeNode> Categories(
        string workId,
        WorkDomainRow domain,
        IReadOnlyList<WorkIndexEntry> entries,
        IReadOnlyList<WorkIndexEntry> volumes)
    {
        IReadOnlyList<WorkCategoryRow> slots = domain.CategorySource switch
        {
            WorkCategorySource.Fixed => WorkCategories.Fixed(domain.Key),
            WorkCategorySource.Volumes when domain.ParentKey is null => WorkCategories.Book(),
            WorkCategorySource.Volumes => WorkCategories.Slots(volumes),
            _ => []
        };

        if (slots.Count == 0)
        {
            return [.. entries.Select(entry => new WorkEntryNode(workId, domain.Key, entry))];
        }

        List<ITreeNode> nodes = new(slots.Count + 1);

        foreach (WorkCategoryRow slot in slots)
        {
            nodes.Add(new WorkCategoryNode(
                workId,
                domain.Key,
                slot,
                entries
                    .Where(entry => WorkCategories.Resolve(domain, entry) == slot.Key)
                    .Select(entry => new WorkEntryNode(workId, domain.Key, entry))));
        }

        List<WorkIndexEntry> orphans =
        [
            .. entries.Where(entry => WorkCategories.Resolve(domain, entry) is not { } key
                || slots.All(slot => slot.Key != key))
        ];

        if (orphans.Count > 0)
        {
            nodes.Add(new WorkCategoryNode(
                workId,
                domain.Key,
                WorkCategories.Unassigned(),
                orphans.Select(entry => new WorkEntryNode(workId, domain.Key, entry))));
        }

        return nodes;
    }

    private async Task<IReadOnlyList<ITreeNode>> VolumesAsync(WorkNode node, CancellationToken token)
    {
        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await _structure.SnapshotAsync(node.Id, token);

        IReadOnlyList<WorkIndexEntry> volumes = Rows(snapshot, WorkDomains.VolumeKey);
        IReadOnlyList<WorkIndexEntry> chapters = Rows(snapshot, WorkDomains.ChapterKey);

        return
        [
            .. volumes.Select(volume => new WorkEntryNode(
                node.Id,
                WorkDomains.VolumeKey,
                volume,
                chapters
                    .Where(chapter => chapter.ParentId == volume.Id && Written(chapter))
                    .Select(chapter => new WorkEntryNode(node.Id, WorkDomains.ChapterKey, chapter))))
        ];
    }

    public static bool Written(WorkIndexEntry chapter)
    {
        return chapter.Words > 0;
    }

    private static IReadOnlyList<WorkIndexEntry> Rows(
        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot,
        string domainKey)
    {
        return snapshot.TryGetValue(domainKey, out IReadOnlyList<WorkIndexEntry>? rows) ? rows : [];
    }
}
