using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Works;

public sealed class WorkStructure
{
    private readonly WorkStorage _storage;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkMemory _memory;

    private readonly WorkIssues _issues;

    private readonly WorkReciprocity _reciprocity;

    private readonly WorkWatermarks _watermarks;

    private readonly ILogger<WorkStructure> _logger;

    public WorkStructure(
        WorkStorage storage,
        WorkLedgerStore ledger,
        WorkMemory memory,
        WorkIssues issues,
        WorkReciprocity reciprocity,
        WorkWatermarks watermarks,
        WorkPositions positions,
        ILogger<WorkStructure> logger)
    {
        _storage = storage;
        _ledger = ledger;
        _memory = memory;
        _issues = issues;
        _reciprocity = reciprocity;
        _watermarks = watermarks;
        Positions = positions;
        _logger = logger;
    }

    public WorkPositions Positions { get; }

    public void Forget()
    {
        _storage.Forget();
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>>> SnapshotAsync(
        string workId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Snapshot(workId, token), token);
    }

    public async Task<WorkIndexEntry?> CreateAsync(
        string workId,
        string domainKey,
        string? parentId = null,
        string? categoryKey = null,
        CancellationToken token = default)
    {
        return await Task.Run(() => Create(workId, domainKey, parentId, categoryKey), token);
    }

    public WorkIndexEntry? Declare(string workId, string domainKey, string title)
    {
        if (Create(workId, domainKey, null, null) is not { } created)
        {
            return null;
        }

        if (!Rename(workId, domainKey, created.Id, title))
        {
            return created;
        }

        return _storage
            .Entries(workId, domainKey)
            .FirstOrDefault(entry => entry.Id == created.Id)
            ?? created;
    }

    public async Task<IReadOnlyList<WorkIndexEntry>> CreateManyAsync(
        string workId,
        string domainKey,
        string? parentId,
        IReadOnlyList<string?> categoryKeys,
        CancellationToken token = default)
    {
        return await Task.Run(() => CreateMany(workId, domainKey, parentId, categoryKeys), token);
    }

    public async Task<IReadOnlyDictionary<int, WorkIndexEntry>> CreateChaptersAsync(
        string workId,
        string volumeId,
        IReadOnlyList<int> numbers,
        CancellationToken token = default)
    {
        return await Task.Run(() => CreateChapters(workId, volumeId, numbers), token);
    }

    public async Task<bool> RenameAsync(
        string workId,
        string domainKey,
        string entryId,
        string title,
        CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return false;
        }

        return await Task.Run(() => Rename(workId, domainKey, entryId, title.Trim()), token);
    }

    public async Task<bool> MoveAsync(
        string workId,
        string domainKey,
        string entryId,
        string? parentId,
        int index,
        CancellationToken token = default)
    {
        return await Task.Run(() => Move(workId, domainKey, entryId, parentId, index), token);
    }

    public async Task<bool> ShiftAsync(
        string workId,
        string domainKey,
        string entryId,
        int step,
        CancellationToken token = default)
    {
        return await ShiftAsync(workId, domainKey, entryId, step, null, token);
    }

    public async Task<bool> ShiftAsync(
        string workId,
        string domainKey,
        string entryId,
        int step,
        Func<WorkIndexEntry, bool>? counts,
        CancellationToken token = default)
    {
        return await Task.Run(() => Shift(workId, domainKey, entryId, step, counts), token);
    }

    public async Task<bool> SortAsync(
        string workId,
        string domainKey,
        string entryId,
        string categoryKey,
        CancellationToken token = default)
    {
        return await Task.Run(() => Sort(workId, domainKey, entryId, categoryKey), token);
    }

    private bool Sort(string workId, string domainKey, string entryId, string categoryKey)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true, CategorySource: WorkCategorySource.Fixed })
        {
            _logger.LogWarning("域 {DomainKey} 的分类不是手工定的，改不动", domainKey);

            return false;
        }

        if (WorkCategories.Match(domainKey, categoryKey) is not { } landed)
        {
            _logger.LogWarning("域 {DomainKey} 下没有 {CategoryKey} 这一类", domainKey, categoryKey);

            return false;
        }

        return _storage.Mutate(workId, domainKey, entries =>
        {
            WorkIndexEntry? target = entries.FirstOrDefault(entry => entry.Id == entryId);

            if (target is null)
            {
                _logger.LogWarning("要归类的条目不在：{DomainKey} {EntryId}", domainKey, entryId);

                return false;
            }

            target.CategoryKey = landed.Key;

            return true;
        });
    }

    private bool Move(string workId, string domainKey, string entryId, string? parentId, int index)
    {
        if (WorkFrame.Structural(domainKey))
        {
            _logger.LogWarning("卷、章和蓝图按正式编号排序，不接受拖动改序或跨卷移动：{DomainKey} {EntryId}", domainKey, entryId);

            return false;
        }

        WorkDomainRow? domain = WorkDomains.Find(domainKey);

        if (domain is not { HasIndex: true })
        {
            _logger.LogWarning("域 {DomainKey} 不接受改序", domainKey);

            return false;
        }

        if (domain.ParentKey is not null && !WorkIdentity.IsValid(parentId, domain.ParentKey))
        {
            _logger.LogWarning("域 {DomainKey} 的条目要一个合法的父项才移得动：{ParentId}", domainKey, parentId);

            return false;
        }

        string? parent = domain.ParentKey is null ? null : parentId;
        string leaving = string.Empty;

        bool reordered = _storage.Mutate(workId, domainKey, entries =>
        {
            WorkIndexEntry? moved = entries.FirstOrDefault(entry => entry.Id == entryId);

            if (moved is null)
            {
                _logger.LogWarning("要移动的条目不在：{DomainKey} {EntryId}", domainKey, entryId);

                return false;
            }

            List<WorkIndexEntry> siblings =
            [
                .. entries
                    .Where(entry => entry.ParentId == parent && entry.Id != entryId)
                    .OrderBy(entry => entry.Order)
                    .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            ];

            leaving = moved.ParentId ?? string.Empty;
            moved.ParentId = parent;
            siblings.Insert(Math.Clamp(index, 0, siblings.Count), moved);

            for (int spot = 0; spot < siblings.Count; spot++)
            {
                siblings[spot].Order = spot;
            }

            return true;
        });

        if (reordered
            && domainKey == WorkDomains.ChapterKey
            && parent is { Length: > 0 } landed
            && leaving.Length > 0
            && !string.Equals(leaving, landed, StringComparison.Ordinal))
        {
            _ledger.Relocate(workId, entryId, leaving, landed);
            _memory.Relocate(workId, entryId, leaving, landed);
            _issues.Relocate(workId, entryId, landed);
        }

        return reordered;
    }

    private bool Shift(
        string workId,
        string domainKey,
        string entryId,
        int step,
        Func<WorkIndexEntry, bool>? counts)
    {
        if (WorkFrame.Structural(domainKey))
        {
            _logger.LogWarning("卷、章和蓝图不接受手工改序：{DomainKey} {EntryId}", domainKey, entryId);

            return false;
        }

        if (step == 0 || WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return false;
        }

        return _storage.Mutate(workId, domainKey, entries =>
        {
            WorkIndexEntry? moved = entries.FirstOrDefault(entry => entry.Id == entryId);

            if (moved is null)
            {
                return false;
            }

            List<WorkIndexEntry> siblings =
            [
                .. entries
                    .Where(entry => entry.ParentId == moved.ParentId)
                    .OrderBy(entry => entry.Order)
                    .ThenBy(entry => entry.Id, StringComparer.Ordinal)
            ];

            int spot = siblings.IndexOf(moved);
            int wanted = spot < 0 ? -1 : Landing(siblings, spot, step, counts);

            if (wanted < 0)
            {
                return false;
            }

            siblings.RemoveAt(spot);
            siblings.Insert(wanted, moved);

            for (int index = 0; index < siblings.Count; index++)
            {
                siblings[index].Order = index;
            }

            return true;
        });
    }

    private static int Landing(
        IReadOnlyList<WorkIndexEntry> siblings,
        int spot,
        int step,
        Func<WorkIndexEntry, bool>? counts)
    {
        int direction = Math.Sign(step);
        int remaining = Math.Abs(step);
        int cursor = spot;

        while (remaining > 0)
        {
            cursor += direction;

            if (cursor < 0 || cursor >= siblings.Count)
            {
                return -1;
            }

            if (counts is null || counts(siblings[cursor]))
            {
                remaining--;
            }
        }

        return cursor;
    }

    private IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> Snapshot(string workId, CancellationToken token)
    {
        Dictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot = new(StringComparer.Ordinal);

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            token.ThrowIfCancellationRequested();

            snapshot[domain.Key] = _storage.Entries(workId, domain.Key);
        }

        return snapshot;
    }

    private WorkIndexEntry? Create(string workId, string domainKey, string? parentId, string? categoryKey)
    {
        if (WorkFrame.Structural(domainKey))
        {
            return Positions.Create(workId, domainKey, parentId, 1).FirstOrDefault();
        }

        if (Accepts(workId, domainKey, parentId) is not { } domain)
        {
            return null;
        }

        bool first = _storage.Entries(workId, domainKey).Count == 0;

        WorkIndexEntry created = _storage.Mutate(
            workId,
            domainKey,
            (entries, numbering) => Add(entries, numbering, domain, parentId, categoryKey));

        if (first)
        {
            _watermarks.Begin(workId, domainKey);
        }

        _logger.LogInformation(
            "作品 {WorkId} 的 {DomainKey} 下新建条目 {EntryId}",
            workId,
            domainKey,
            created.Id);

        return created;
    }

    public IReadOnlyList<WorkIndexEntry> CreateMany(
        string workId,
        string domainKey,
        string? parentId,
        IReadOnlyList<string?> categoryKeys)
    {
        if (WorkFrame.Structural(domainKey))
        {
            return Positions.Create(workId, domainKey, parentId, categoryKeys.Count);
        }

        if (categoryKeys.Count == 0 || Accepts(workId, domainKey, parentId) is not { } domain)
        {
            return [];
        }

        bool first = _storage.Entries(workId, domainKey).Count == 0;

        IReadOnlyList<WorkIndexEntry> created = _storage.Mutate(
            workId,
            domainKey,
            (entries, numbering) =>
            {
                List<WorkIndexEntry> batch = new(categoryKeys.Count);

                for (int index = 0; index < categoryKeys.Count; index++)
                {
                    batch.Add(Add(entries, numbering, domain, parentId, categoryKeys[index]));
                }

                return (IReadOnlyList<WorkIndexEntry>)batch;
            });

        if (first && created.Count > 0)
        {
            _watermarks.Begin(workId, domainKey);
        }

        _logger.LogInformation(
            "作品 {WorkId} 的 {DomainKey} 下一次新建 {Count} 条条目",
            workId,
            domainKey,
            created.Count);

        return created;
    }

    private IReadOnlyDictionary<int, WorkIndexEntry> CreateChapters(
        string workId,
        string volumeId,
        IReadOnlyList<int> numbers)
    {
        if (numbers.Count == 0 || Accepts(workId, WorkDomains.ChapterKey, volumeId) is null)
        {
            return new Dictionary<int, WorkIndexEntry>();
        }

        bool first = _storage.Entries(workId, WorkDomains.ChapterKey).Count == 0;

        IReadOnlyDictionary<int, WorkIndexEntry> created = Positions.Create(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            numbers.Count,
            numbers)
            .ToDictionary(WorkChapterNumbers.Of);

        if (first && created.Count > 0)
        {
            _watermarks.Begin(workId, WorkDomains.ChapterKey);
        }

        if (created.Count < numbers.Count)
        {
            _logger.LogWarning(
                "作品 {WorkId} 有 {Count} 个章号已经被别的章节占着，这几章没有建：{Numbers}",
                workId,
                numbers.Count - created.Count,
                string.Join("、", numbers.Where(number => !created.ContainsKey(number))));
        }

        _logger.LogInformation(
            "作品 {WorkId} 的 {VolumeId} 下按章号新建 {Count} 章：{Numbers}",
            workId,
            volumeId,
            created.Count,
            string.Join("、", created.Keys.Order()));

        return created;
    }

    private WorkDomainRow? Accepts(string workId, string domainKey, string? parentId)
    {
        WorkDomainRow? domain = WorkDomains.Find(domainKey);

        if (domain is null || !domain.HasIndex)
        {
            _logger.LogWarning("域 {DomainKey} 不接受新建条目", domainKey);

            return null;
        }

        if (domain.ParentKey is not null && !WorkIdentity.IsValid(parentId, domain.ParentKey))
        {
            _logger.LogWarning("域 {DomainKey} 的新建条目缺少合法的父项 {ParentId}", domainKey, parentId);

            return null;
        }

        return domain;
    }

    private static WorkIndexEntry Add(
        List<WorkIndexEntry> entries,
        WorkNumbering numbering,
        WorkDomainRow domain,
        string? parentId,
        string? categoryKey)
    {
        string? parent = domain.ParentKey is null ? null : parentId;

        string id = numbering.Next(domain.Key);

        WorkIndexEntry created = new()
        {
            Id = id,
            Title = DefaultTitle(domain, id, entries.Count + 1),
            Order = NextOrder(entries, parent),
            ParentId = parent,
            CategoryKey = domain.CategorySource == WorkCategorySource.Fixed
                ? WorkCategories.Assign(domain.Key, categoryKey)
                : null
        };

        entries.Add(created);

        return created;
    }

    private bool Rename(string workId, string domainKey, string entryId, string title)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return false;
        }

        bool renamed = _storage.Mutate(workId, domainKey, entries =>
        {
            WorkIndexEntry? target = entries.FirstOrDefault(entry => entry.Id == entryId);

            if (target is null)
            {
                _logger.LogWarning("作品 {WorkId} 的 {DomainKey} 里没有条目 {EntryId}", workId, domainKey, entryId);

                return false;
            }

            target.Title = title;

            return true;
        });

        if (renamed)
        {
            _reciprocity.Close(workId, domainKey, entryId);
        }

        return renamed;
    }

    private static string DefaultTitle(WorkDomainRow domain, string id, int position)
    {
        if (domain.Key == WorkDomains.VolumeKey)
        {
            return WorksText.DefaultVolumeName(position);
        }

        if (domain.Key != WorkDomains.ChapterKey)
        {
            return WorksText.DefaultEntryName(domain.Name, position);
        }

        int own = WorkIdentity.ChapterNumber(id);

        return WorksText.DefaultChapterName(own > 0 ? own : position);
    }

    private static int NextOrder(IReadOnlyList<WorkIndexEntry> entries, string? parentId)
    {
        int highest = -1;

        for (int index = 0; index < entries.Count; index++)
        {
            WorkIndexEntry entry = entries[index];

            if (entry.ParentId != parentId)
            {
                continue;
            }

            if (entry.Order > highest)
            {
                highest = entry.Order;
            }
        }

        return highest + 1;
    }
}
