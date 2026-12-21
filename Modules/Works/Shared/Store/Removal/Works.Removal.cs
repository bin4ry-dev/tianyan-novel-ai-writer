using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Json;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed record WorkRemoval(int Volumes, int Chapters, int Entries, int Words)
{
    public static WorkRemoval None { get; } = new(0, 0, 0, 0);

    public int Records { get; init; }

    public int Total => Volumes + Chapters + Entries;

    public bool IsEmpty => Total == 0;
}

public sealed record WorkReferrer(
    string DomainKey,
    string EntryId,
    string Title,
    IReadOnlyList<string> Fields);

public sealed class WorkDoomed
{
    private static readonly HashSet<string> Nothing = new(StringComparer.Ordinal);

    private readonly Dictionary<string, HashSet<string>> _byDomain = new(StringComparer.Ordinal);

    public bool IsEmpty => _byDomain.Count == 0;

    public void Add(string domainKey, string entryId)
    {
        if (entryId.Length > 0)
        {
            Bucket(domainKey).Add(entryId);
        }
    }

    public void Add(string domainKey, IEnumerable<string> entryIds)
    {
        foreach (string entryId in entryIds)
        {
            Add(domainKey, entryId);
        }
    }

    public IReadOnlySet<string> For(string domainKey)
    {
        return _byDomain.TryGetValue(domainKey, out HashSet<string>? gone) ? gone : Nothing;
    }

    public bool Touches(string domainKey)
    {
        return _byDomain.ContainsKey(domainKey);
    }

    public bool Contains(string domainKey, string entryId)
    {
        return For(domainKey).Contains(entryId);
    }

    private HashSet<string> Bucket(string domainKey)
    {
        if (!_byDomain.TryGetValue(domainKey, out HashSet<string>? gone))
        {
            gone = new HashSet<string>(StringComparer.Ordinal);

            _byDomain[domainKey] = gone;
        }

        return gone;
    }
}

public sealed record WorkDetach(bool Removed, int Patched)
{
    public static WorkDetach Refused { get; } = new(false, 0);

    public WorkDoomed Dropped { get; init; } = new();
}

public sealed class WorkRemovals
{
    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkManuscript _manuscript;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkVectors _vectors;

    private readonly WorkEntityVectors _entityVectors;

    private readonly WorkErasures _erasures;

    private readonly WorkMemory _memory;

    private readonly WorkIssues _issues;

    private readonly IJsonStore _store;

    private readonly ILogger<WorkRemovals> _logger;

    public WorkRemovals(
        WorkStorage storage,
        WorkEntries entries,
        WorkManuscript manuscript,
        WorkLedgerStore ledger,
        WorkVectors vectors,
        WorkEntityVectors entityVectors,
        WorkErasures erasures,
        WorkMemory memory,
        WorkIssues issues,
        IJsonStore store,
        ILogger<WorkRemovals> logger)
    {
        _storage = storage;
        _entries = entries;
        _manuscript = manuscript;
        _ledger = ledger;
        _vectors = vectors;
        _entityVectors = entityVectors;
        _erasures = erasures;
        _memory = memory;
        _issues = issues;
        _store = store;
        _logger = logger;
    }

    public async Task<WorkRemoval> MeasureAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Measure(workId, domainKey, entryId), token);
    }

    public async Task<WorkRemoval> MeasureWorkAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => MeasureWork(workId), token);
    }

    public WorkRemoval Measure(string workId, string domainKey, string entryId)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return WorkRemoval.None;
        }

        if (domainKey != WorkDomains.VolumeKey)
        {
            return domainKey == WorkDomains.ChapterKey
                ? new WorkRemoval(0, 1, Linked(workId, entryId).Count, Words(workId, Single(entryId)))
                : new WorkRemoval(0, 0, 1, 0) { Records = _ledger.Records(workId, entryId) };
        }

        HashSet<string> chapters = Owned(workId, WorkDomains.ChapterKey, entryId);

        return new WorkRemoval(
            1,
            chapters.Count,
            Owned(workId, WorkDomains.BlueprintKey, entryId).Union(chapters.SelectMany(chapter => Linked(workId, chapter))).Count(),
            Words(workId, chapters));
    }

    public WorkRemoval MeasureWork(string workId)
    {
        int volumes = _storage.Entries(workId, WorkDomains.VolumeKey).Count;
        int chapters = _storage.Entries(workId, WorkDomains.ChapterKey).Count;
        int others = 0;

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            if (domain.Key is WorkDomains.VolumeKey or WorkDomains.ChapterKey)
            {
                continue;
            }

            others += _storage.Entries(workId, domain.Key).Count;
        }

        return new WorkRemoval(volumes, chapters, others, Words(workId, null));
    }

    public async Task<IReadOnlyList<WorkReferrer>> ReferrersAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Referrers(workId, Doomed(workId, domainKey, entryId), token), token);
    }

    public IReadOnlyList<WorkReferrer> Referrers(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return Referrers(workId, Doomed(workId, domainKey, entryId), token);
    }

    public WorkDoomed Doomed(string workId, string domainKey, string entryId)
    {
        WorkDoomed doomed = new();

        if (entryId.Length == 0 || WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return doomed;
        }

        doomed.Add(domainKey, entryId);

        if (domainKey == WorkDomains.ChapterKey)
        {
            doomed.Add(WorkDomains.BlueprintKey, Linked(workId, entryId));
        }

        if (domainKey != WorkDomains.VolumeKey)
        {
            return doomed;
        }

        doomed.Add(WorkDomains.ChapterKey, Owned(workId, WorkDomains.ChapterKey, entryId));
        doomed.Add(WorkDomains.BlueprintKey, Owned(workId, WorkDomains.BlueprintKey, entryId));
        doomed.Add(WorkDomains.BlueprintKey, doomed.For(WorkDomains.ChapterKey).SelectMany(chapter => Linked(workId, chapter)));

        return doomed;
    }

    public IReadOnlyList<WorkReferrer> Referrers(
        string workId,
        WorkDoomed doomed,
        CancellationToken token = default)
    {
        return Referrers(workId, doomed, (domain, entry) => _entries.Read(workId, domain, entry), token);
    }

    internal IReadOnlyList<WorkReferrer> Referrers(
        string workId,
        string domainKey,
        string entryId,
        Dictionary<(string Domain, string Entry), IReadOnlyDictionary<string, JsonElement>> readings,
        CancellationToken token)
    {
        return Referrers(workId, Doomed(workId, domainKey, entryId), Read, token);

        IReadOnlyDictionary<string, JsonElement> Read(string domain, string entry)
        {
            if (!readings.TryGetValue((domain, entry), out IReadOnlyDictionary<string, JsonElement>? fields))
            {
                fields = _entries.Read(workId, domain, entry);
                readings[(domain, entry)] = fields;
            }

            return fields;
        }
    }

    private IReadOnlyList<WorkReferrer> Referrers(
        string workId,
        WorkDoomed doomed,
        Func<string, string, IReadOnlyDictionary<string, JsonElement>> read,
        CancellationToken token)
    {
        if (doomed.IsEmpty)
        {
            return [];
        }

        List<WorkReferrer> referrers = [];

        foreach (WorkDomainRow holder in WorkDomains.Indexed)
        {
            if (!Points(holder.Key, doomed))
            {
                continue;
            }

            foreach (WorkIndexEntry row in _storage.Entries(workId, holder.Key))
            {
                token.ThrowIfCancellationRequested();

                if (doomed.Contains(holder.Key, row.Id))
                {
                    continue;
                }

                IReadOnlyList<string> fields = WorkDetachFields.Pointing(
                    read(holder.Key, row.Id),
                    holder.Key,
                    doomed);

                if (fields.Count > 0)
                {
                    referrers.Add(new WorkReferrer(
                        holder.Key,
                        row.Id,
                        row.Title.Length > 0 ? row.Title : row.Id,
                        fields));
                }
            }
        }

        return referrers;
    }

    private int Detach(string workId, WorkDoomed doomed)
    {
        if (doomed.IsEmpty)
        {
            return 0;
        }

        int patched = 0;

        foreach (WorkDomainRow holder in WorkDomains.Indexed)
        {
            if (!Points(holder.Key, doomed))
            {
                continue;
            }

            foreach (WorkIndexEntry row in _storage.Entries(workId, holder.Key))
            {
                Dictionary<string, JsonElement> patch = WorkDetachFields.Stripped(
                    _entries.Read(workId, holder.Key, row.Id),
                    holder.Key,
                    doomed);

                if (patch.Count == 0 || _entries.Write(workId, holder.Key, row.Id, patch) is null)
                {
                    continue;
                }

                patched++;

                _logger.LogInformation(
                    "摘掉 {DomainKey} {EntryId} 上 {Count} 格悬空引用",
                    holder.Key,
                    row.Id,
                    patch.Count);
            }
        }

        return patched;
    }

    private static bool Points(string holderKey, WorkDoomed doomed)
    {
        foreach (string pointed in WorkFields.ReferencedDomains(holderKey))
        {
            if (doomed.Touches(pointed))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<bool> RemoveAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Remove(workId, domainKey, entryId, out _), token);
    }

    public async Task<WorkDetach> RemoveAndDetachAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return await Task.Run(
            () => !Remove(workId, domainKey, entryId, out WorkDoomed gone)
                ? WorkDetach.Refused
                : new WorkDetach(true, Detach(workId, gone)) { Dropped = gone },
            token);
    }

    private bool Remove(string workId, string domainKey, string entryId, out WorkDoomed gone)
    {
        WorkDoomed removed = new();
        bool accepted = _storage.TryWrite(workId, () => RemoveCore(workId, domainKey, entryId, out removed), out bool result) && result;
        gone = removed;

        return accepted;
    }

    private bool RemoveCore(string workId, string domainKey, string entryId, out WorkDoomed gone)
    {
        gone = new WorkDoomed();

        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            _logger.LogWarning("域 {DomainKey} 没有可删的条目", domainKey);

            return false;
        }

        if (domainKey == WorkDomains.VolumeKey)
        {
            HashSet<string> chapters = Owned(workId, WorkDomains.ChapterKey, entryId);
            int position = _memory.Ordinal(workId, entryId);

            List<WorkErasureRow> erased =
            [
                .. Named(workId, WorkDomains.VolumeKey, Single(entryId)),
                .. Named(workId, WorkDomains.ChapterKey, chapters),
                .. Named(workId, WorkDomains.BlueprintKey, Owned(workId, WorkDomains.BlueprintKey, entryId))
            ];

            IReadOnlyList<string> droppedChapters = DropOwned(workId, WorkDomains.ChapterKey, entryId);
            List<string> droppedBlueprints = [.. DropOwned(workId, WorkDomains.BlueprintKey, entryId)];

            foreach (string blueprint in chapters.SelectMany(chapter => Linked(workId, chapter)).Distinct())
            {
                if (Drop(workId, WorkDomains.BlueprintKey, blueprint))
                {
                    droppedBlueprints.Add(blueprint);
                }
            }

            if (!Drop(workId, domainKey, entryId))
            {
                return false;
            }

            gone.Add(WorkDomains.VolumeKey, entryId);
            gone.Add(WorkDomains.ChapterKey, droppedChapters);
            gone.Add(WorkDomains.BlueprintKey, droppedBlueprints);

            _erasures.Note(workId, erased);
            _ledger.Discard(workId, entryId, chapters);
            _memory.Discard(workId, entryId);
            _memory.Forget(workId, position, chapters);
            _issues.Discard(workId, entryId);
            _issues.Forget(workId, chapters);

            foreach (string chapterId in chapters)
            {
                _vectors.Erase(workId, entryId, chapterId);
            }

            _vectors.Discard(workId, entryId);

            foreach (string domain in new[] { WorkDomains.ChapterKey, WorkDomains.BlueprintKey })
            {
                _store.Delete(_storage.Layout.SessionFile(workId, domain, entryId));
                _store.Delete(_storage.Layout.SessionFile(workId, domain, entryId) + WorkSessions.BrokenSuffix);
                _store.Delete(_storage.Layout.TranscriptFile(workId, domain, entryId));
            }

            return true;
        }

        string volumeId = domainKey == WorkDomains.ChapterKey ? Parent(workId, entryId) : string.Empty;
        IReadOnlyList<WorkErasureRow> single = Named(workId, domainKey, Single(entryId));

        if (!Drop(workId, domainKey, entryId))
        {
            return false;
        }

        gone.Add(domainKey, entryId);

        if (domainKey == WorkDomains.ChapterKey)
        {
            foreach (string blueprint in Linked(workId, entryId))
            {
                if (Drop(workId, WorkDomains.BlueprintKey, blueprint))
                {
                    gone.Add(WorkDomains.BlueprintKey, blueprint);
                }
            }
        }

        _erasures.Note(workId, single);
        _entityVectors.Erase(workId, domainKey, entryId);

        if (volumeId.Length > 0)
        {
            HashSet<string> chapter = Single(entryId);

            _ledger.Erase(workId, volumeId, chapter);
            _memory.Forget(workId, _memory.Ordinal(workId, volumeId), chapter);
            _issues.Forget(workId, chapter);
            _vectors.Erase(workId, volumeId, entryId);
        }

        return true;
    }

    private IReadOnlyList<WorkErasureRow> Named(string workId, string domainKey, IReadOnlySet<string> ids)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        List<WorkErasureRow> rows = [];

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
        {
            if (ids.Contains(entry.Id))
            {
                rows.Add(new WorkErasureRow
                {
                    DomainKey = domainKey,
                    EntryId = entry.Id,
                    Title = entry.Title.Length > 0 ? entry.Title : entry.Id
                });
            }
        }

        return rows;
    }

    private string Parent(string workId, string entryId)
    {
        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (entry.Id == entryId)
            {
                return entry.ParentId ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private IReadOnlyList<string> DropOwned(string workId, string domainKey, string parentId)
    {
        List<string> dropped = _storage.Mutate(workId, domainKey, entries =>
        {
            List<string> taken = [];

            for (int index = 0; index < entries.Count; index++)
            {
                if (entries[index].ParentId == parentId)
                {
                    taken.Add(entries[index].Id);
                }
            }

            entries.RemoveAll(entry => entry.ParentId == parentId);

            return taken;
        });

        foreach (string entryId in dropped)
        {
            _storage.TryWrite(workId,
                () => _store.Delete(_storage.Layout.EntryFile(workId, domainKey, entryId)));

            if (domainKey == WorkDomains.ChapterKey)
            {
                _manuscript.Remove(workId, entryId);
            }
        }

        if (dropped.Count > 0)
        {
            _logger.LogInformation("跟着 {ParentId} 删掉 {DomainKey} 下的 {Count} 条", parentId, domainKey, dropped.Count);
        }

        return dropped;
    }

    private bool Drop(string workId, string domainKey, string entryId)
    {
        bool removed = _storage.Mutate(
            workId,
            domainKey,
            entries => entries.RemoveAll(entry => entry.Id == entryId) > 0);

        if (!removed)
        {
            _logger.LogWarning("要删的条目不在索引里：{DomainKey} {EntryId}", domainKey, entryId);

            return false;
        }

        _storage.TryWrite(workId,
            () => _store.Delete(_storage.Layout.EntryFile(workId, domainKey, entryId)));

        if (domainKey == WorkDomains.ChapterKey)
        {
            _manuscript.Remove(workId, entryId);
        }

        _logger.LogInformation("删掉条目 {DomainKey} {EntryId}", domainKey, entryId);

        return true;
    }

    private HashSet<string> Owned(string workId, string domainKey, string parentId)
    {
        HashSet<string> owned = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
        {
            if (entry.ParentId == parentId)
            {
                owned.Add(entry.Id);
            }
        }

        return owned;
    }

    private IReadOnlyList<string> Linked(string workId, string chapterId)
    {
        return [.. _storage.Entries(workId, WorkDomains.BlueprintKey)
            .Where(blueprint => blueprint.ChapterId == chapterId
                || JsonValues.Word(_entries.Read(workId, WorkDomains.BlueprintKey, blueprint.Id), WorkEntries.BlueprintChapterField) == chapterId)
            .Select(blueprint => blueprint.Id)];
    }

    private static HashSet<string> Single(string entryId)
    {
        return new HashSet<string>(StringComparer.Ordinal) { entryId };
    }

    private int Words(string workId, HashSet<string>? chapters)
    {
        int words = 0;

        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapters is null || chapters.Contains(entry.Id))
            {
                words += entry.Words;
            }
        }

        return words;
    }
}
