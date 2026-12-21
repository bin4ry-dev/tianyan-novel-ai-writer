using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkLedgerShard))]
[JsonSerializable(typeof(WorkLedgerPending))]
internal sealed partial class WorkLedgerStoreJson : JsonSerializerContext
{
}

public sealed class WorkLedgerEntry
{
    public string Chapter { get; set; } = string.Empty;

    public Dictionary<string, JsonElement> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed class WorkLedgerShard
{
    public List<WorkLedgerEntry> Entries { get; set; } = [];
}

public sealed class WorkLedgerPending
{
    public string Volume { get; set; } = string.Empty;

    public string SourceId { get; set; } = string.Empty;

    public string TargetId { get; set; } = string.Empty;

    public Dictionary<string, List<WorkLedgerEntry>> Partitions { get; set; } = new(StringComparer.Ordinal);
}

public sealed record WorkLedgerState
{
    public IReadOnlyList<WorkLedgerEntry> History { get; init; } = [];

    public IReadOnlyDictionary<string, WorkLedgerEntry> Current { get; init; } =
        new Dictionary<string, WorkLedgerEntry>(StringComparer.Ordinal);
}

public sealed class WorkLedgerStore
{
    private static readonly JsonTypeInfo<WorkLedgerShard> ShardTypeInfo =
        JsonTypeInfoFactory.Readable<WorkLedgerShard>(WorkLedgerStoreJson.Default);

    private static readonly JsonTypeInfo<WorkLedgerPending> PendingTypeInfo =
        JsonTypeInfoFactory.Readable<WorkLedgerPending>(WorkLedgerStoreJson.Default);

    private readonly WorkStorage _storage;

    private readonly WorkEntities _entities;

    private readonly IJsonStore _store;

    private readonly ConcurrentDictionary<string, Snapshot> _snapshots =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly WorkLedgerShards _shards;

    public WorkLedgerStore(WorkStorage storage, WorkEntities entities, IJsonStore store)
    {
        _storage = storage;
        _entities = entities;
        _store = store;
        _shards = new WorkLedgerShards(storage, entities, store, Gate, Bust, Read);

        storage.OnForget((Action)Forget);
        storage.OnForget((Action<string>)Forget);
    }

    public IReadOnlyDictionary<string, WorkLedgerState> Read(string workId)
    {
        return Cached(workId).States.Value;
    }

    public async Task<IReadOnlyDictionary<string, WorkLedgerState>> ReadAsync(
        string workId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Read(workId), token);
    }

    public WorkLedgerState State(string workId, string partitionKey)
    {
        return Read(workId).TryGetValue(partitionKey, out WorkLedgerState? state) ? state : new WorkLedgerState();
    }

    public IReadOnlyList<WorkLedgerEntry> Shard(string workId, string partitionKey, string volumeId)
    {
        return _store.Read(_storage.Layout.ShardFile(workId, partitionKey, volumeId), ShardTypeInfo)?.Entries ?? [];
    }

    public IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Trail(string workId)
    {
        return Cached(workId).Trail;
    }

    private Snapshot Cached(string workId)
    {
        if (_snapshots.TryGetValue(workId, out Snapshot? cached))
        {
            return cached;
        }

        lock (Gate(workId))
        {
            if (_snapshots.TryGetValue(workId, out cached))
            {
                return cached;
            }

            IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
            Dictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = new(StringComparer.Ordinal);

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                List<WorkLedgerEntry> collected = [];

                foreach (WorkIndexEntry volume in volumes)
                {
                    collected.AddRange(Shard(workId, row.Key, volume.Id));
                }

                Order(collected);

                trail[row.Key] = collected.AsReadOnly();
            }

            Snapshot snapshot = new(trail);
            _snapshots[workId] = snapshot;

            return snapshot;
        }
    }

    public static IReadOnlyDictionary<string, WorkLedgerState> Upto(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
        string chapterId)
    {
        Dictionary<string, WorkLedgerState> states = new(StringComparer.Ordinal);

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            List<WorkLedgerEntry> earlier = [];

            if (trail.TryGetValue(row.Key, out IReadOnlyList<WorkLedgerEntry>? entries))
            {
                foreach (WorkLedgerEntry entry in entries)
                {
                    if (string.CompareOrdinal(entry.Chapter, chapterId) < 0)
                    {
                        earlier.Add(entry);
                    }
                }
            }

            states[row.Key] = Fold(row, earlier);
        }

        return states;
    }

    public static Func<string, IReadOnlyDictionary<string, WorkLedgerState>> Scan(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail)
    {
        Dictionary<string, WorkLedgerEntry[]> rows = new(StringComparer.Ordinal);
        Dictionary<string, int> offsets = new(StringComparer.Ordinal);
        Dictionary<string, WorkLedgerState> states = new(StringComparer.Ordinal);
        string? previous = null;

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            rows[partition.Key] = trail.TryGetValue(partition.Key, out var entries)
                ? [.. entries.OrderBy(entry => entry.Chapter, StringComparer.Ordinal)]
                : [];
            offsets[partition.Key] = 0;
            states[partition.Key] = new WorkLedgerState();
        }

        return chapterId =>
        {
            bool reset = previous is not null && string.CompareOrdinal(chapterId, previous) < 0;
            Dictionary<string, WorkLedgerState> next = new(StringComparer.Ordinal);

            foreach (WorkLedgerRow partition in WorkLedger.All)
            {
                WorkLedgerEntry[] source = rows[partition.Key];
                int start = reset ? 0 : offsets[partition.Key];
                int end = start;

                while (end < source.Length && string.CompareOrdinal(source[end].Chapter, chapterId) < 0)
                {
                    end++;
                }

                WorkLedgerState before = reset ? new WorkLedgerState() : states[partition.Key];
                WorkLedgerState after = before;

                if (end > start)
                {
                    Dictionary<string, WorkLedgerEntry> current = new(before.Current, StringComparer.Ordinal);
                    string? anchor = WorkLedger.Anchor(partition.Key);

                    if (anchor is not null)
                    {
                        for (int index = start; index < end; index++)
                        {
                            WorkLedgerEntry entry = source[index];

                            if (Text(entry, anchor) is { Length: > 0 } id)
                            {
                                current[id] = entry;
                            }
                        }
                    }

                    IReadOnlyList<WorkLedgerEntry> history;

                    if (partition.Merge == WorkLedgerMerge.Replace && anchor is not null)
                    {
                        HashSet<WorkLedgerEntry> latest = [.. current.Values];
                        history = [.. source.Take(end).Where(latest.Contains)];
                    }
                    else
                    {
                        history = Array.AsReadOnly(source[..end]);
                    }

                    after = new WorkLedgerState
                    {
                        History = history,
                        Current = new ReadOnlyDictionary<string, WorkLedgerEntry>(current)
                    };
                }

                next[partition.Key] = after;
                offsets[partition.Key] = end;
            }

            previous = chapterId;
            states = next;

            return new ReadOnlyDictionary<string, WorkLedgerState>(next);
        };
    }

    public static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Declared(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
        string chapterId)
    {
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> declared = new(StringComparer.Ordinal);

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> entries) in trail)
        {
            List<WorkLedgerEntry> rows = [];

            foreach (WorkLedgerEntry entry in entries)
            {
                if (string.Equals(entry.Chapter, chapterId, StringComparison.Ordinal))
                {
                    rows.Add(entry);
                }
            }

            if (rows.Count > 0)
            {
                declared[partitionKey] = rows;
            }
        }

        return declared;
    }

    public void Commit(
        string workId,
        string volumeId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes)
    {
        Commit(workId, volumeId, changes, null);
    }

    public void ReplaceChapter(
        string workId,
        string volumeId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes)
    {
        lock (Gate(workId))
        {
            Dictionary<string, WorkLedgerShard> read = new(StringComparer.Ordinal);
            Forget(workId, volumeId, chapterId, read);

            if (changes.Values.Any(rows => rows.Count > 0))
            {
                Commit(workId, volumeId, changes, read);
            }
        }
    }

    private void Commit(
        string workId,
        string volumeId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        Dictionary<string, WorkLedgerShard>? read)
    {
        lock (Gate(workId))
        {
            WorkLedgerPending pending = new() { Volume = volumeId };

            foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> added) in changes)
            {
                if (!WorkLedger.Declares(partitionKey))
                {
                    throw new ArgumentException($"不是账本分区键：{partitionKey}", nameof(changes));
                }

                if (added.Count > 0)
                {
                    pending.Partitions[partitionKey] = [.. added];
                }
            }

            if (pending.Partitions.Count == 0)
            {
                return;
            }

            _storage.TryWrite(workId, () =>
                _store.Write(_storage.Layout.WalFile(workId), pending, PendingTypeInfo));

            WorkLedgerPending applied = Apply(workId, pending, read);

            _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.WalFile(workId)));

            Refresh(workId, applied);
        }
    }

    public async Task CommitAsync(
        string workId,
        string volumeId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        CancellationToken token = default)
    {
        await Task.Run(() => Commit(workId, volumeId, changes), token);
    }

    public void Forget(string workId, string volumeId, string chapterId)
    {
        Forget(workId, volumeId, chapterId, null);
    }

    private void Forget(string workId, string volumeId, string chapterId, Dictionary<string, WorkLedgerShard>? read)
    {
        if (volumeId.Length == 0 || chapterId.Length == 0)
        {
            return;
        }

        lock (Gate(workId))
        {
            bool touched = false;

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                string path = _storage.Layout.ShardFile(workId, row.Key, volumeId);
                WorkLedgerShard? shard = _store.Read(path, ShardTypeInfo);

                if (read is not null)
                {
                    read[row.Key] = shard ?? new WorkLedgerShard();
                }

                if (shard is null
                    || shard.Entries.RemoveAll(entry =>
                        string.Equals(entry.Chapter, chapterId, StringComparison.Ordinal)) == 0)
                {
                    continue;
                }

                if (shard.Entries.Count == 0)
                {
                    _storage.TryWrite(workId, () => _store.Delete(path));
                }
                else
                {
                    _storage.TryWrite(workId, () => _store.Write(path, shard, ShardTypeInfo));
                }

                touched = true;
            }

            if (touched)
            {
                Bust(workId);
            }
        }
    }

    public bool Recover(string workId)
    {
        lock (Gate(workId))
        {
            WorkLedgerPending? pending = _store.Read(_storage.Layout.WalFile(workId), PendingTypeInfo);

            if (pending is null)
            {
                return false;
            }

            if (pending.SourceId.Length > 0 && pending.TargetId.Length > 0)
            {
                Sweep(workId, pending.SourceId, pending.TargetId);

                _entities.Remove(workId, pending.SourceId);
            }
            else
            {
                Apply(workId, pending);
            }

            _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.WalFile(workId)));
            Bust(workId);

            return true;
        }
    }

    public async Task<bool> RecoverAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => Recover(workId), token);
    }

    public bool Promote(string workId, string draftId, string targetId)
    {
        lock (Gate(workId))
        {
            if (_entities.Find(workId, draftId) is not { } draft || !Designs(workId, draft, targetId))
            {
                return false;
            }

            Fold(workId, draftId, targetId);

            return true;
        }
    }

    public bool Merge(string workId, string sourceId, string targetId)
    {
        lock (Gate(workId))
        {
            if (_entities.Find(workId, sourceId) is not { } source
                || string.Equals(sourceId, targetId, StringComparison.Ordinal))
            {
                return false;
            }

            bool same = _entities.Find(workId, targetId) is { } target
                && string.Equals(source.Kind, target.Kind, StringComparison.Ordinal);

            if (!same && !Designs(workId, source, targetId))
            {
                return false;
            }

            Fold(workId, sourceId, targetId);

            return true;
        }
    }

    public void Settle(string workId, string chapterId)
    {
        _shards.Settle(workId, chapterId);
    }

    private bool Designs(string workId, WorkEntityRow draft, string targetId)
    {
        return WorkLedger.Designed(draft.Kind) is { Length: > 0 } domainKey
            && WorkIdentity.IsValid(targetId, domainKey)
            && _storage.Entries(workId, domainKey).Any(entry => entry.Id == targetId);
    }

    private void Fold(string workId, string sourceId, string targetId)
    {
        WorkLedgerPending pending = new() { SourceId = sourceId, TargetId = targetId };

        _storage.TryWrite(workId, () =>
            _store.Write(_storage.Layout.WalFile(workId), pending, PendingTypeInfo));

        Sweep(workId, sourceId, targetId);

        _entities.Remove(workId, sourceId);

        _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.WalFile(workId)));
        Bust(workId);
    }

    public IReadOnlyDictionary<string, string> Naming(string workId)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domain.Key))
            {
                names[entry.Id] = entry.Title;
            }
        }

        foreach (WorkEntityRow row in _entities.All(workId))
        {
            names[row.Id] = row.Name;
        }

        return names;
    }

    public string Display(string workId, string id)
    {
        return Naming(workId).TryGetValue(id, out string? name) && name.Length > 0 ? name : id;
    }

    public IReadOnlyList<AgentIssue> Unknown(string workId, IEnumerable<string> ids)
    {
        IReadOnlyDictionary<string, string> names = Naming(workId);
        List<AgentIssue> issues = [];

        foreach (string id in ids.Distinct(StringComparer.Ordinal))
        {
            if (id.Length > 0 && !names.ContainsKey(id))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, id));
            }
        }

        return issues;
    }

    public bool Holds(string workId, string entityId)
    {
        return Records(workId, entityId) > 0;
    }

    public int Records(string workId, string entityId)
    {
        if (entityId.Length == 0)
        {
            return 0;
        }

        int counted = 0;

        foreach ((string partitionKey, WorkLedgerState state) in Read(workId))
        {
            IReadOnlyList<WorkLedgerField> fields = WorkLedger.References(partitionKey);

            if (fields.Count == 0)
            {
                continue;
            }

            foreach (WorkLedgerEntry entry in state.History)
            {
                if (WorkLedgerLinks.Mentions(entry, fields, entityId))
                {
                    counted++;
                }
            }
        }

        return counted;
    }

    public bool Erase(string workId, string volumeId, IReadOnlyCollection<string> chapterIds)
    {
        return _shards.Erase(workId, volumeId, chapterIds);
    }

    public bool Discard(string workId, string volumeId, IReadOnlyCollection<string> chapterIds)
    {
        return _shards.Discard(workId, volumeId, chapterIds);
    }

    public int Trim(string workId)
    {
        return _shards.Trim(workId);
    }

    public Task<int> TrimAsync(string workId, CancellationToken token = default)
    {
        return _shards.TrimAsync(workId, token);
    }

    public bool Relocate(string workId, string chapterId, string sourceVolumeId, string targetVolumeId)
    {
        return _shards.Relocate(workId, chapterId, sourceVolumeId, targetVolumeId);
    }

    public void Forget()
    {
        _snapshots.Clear();
    }

    public void Forget(string workId)
    {
        lock (Gate(workId))
        {
            Bust(workId);
        }
    }

    private void Bust(string workId)
    {
        _snapshots.TryRemove(workId, out _);
    }

    public static string Text(WorkLedgerEntry entry, string fieldKey)
    {
        return entry.Fields.TryGetValue(fieldKey, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private WorkLedgerPending Apply(string workId, WorkLedgerPending pending, Dictionary<string, WorkLedgerShard>? read = null)
    {
        WorkLedgerPending applied = new() { Volume = pending.Volume };

        foreach ((string partitionKey, List<WorkLedgerEntry> added) in pending.Partitions)
        {
            string path = _storage.Layout.ShardFile(workId, partitionKey, pending.Volume);
            WorkLedgerShard shard = read is not null && read.TryGetValue(partitionKey, out WorkLedgerShard? keptShard)
                ? keptShard
                : _store.Read(path, ShardTypeInfo) ?? new WorkLedgerShard();
            string? anchor = WorkLedger.Anchor(partitionKey);
            HashSet<string> carried = new(shard.Entries.Count, StringComparer.Ordinal);

            foreach (WorkLedgerEntry kept in shard.Entries)
            {
                carried.Add(Seat(kept, anchor));
            }

            List<WorkLedgerEntry> accepted = [];

            foreach (WorkLedgerEntry entry in added)
            {
                if (!carried.Contains(Seat(entry, anchor)))
                {
                    shard.Entries.Add(entry);
                    accepted.Add(entry);
                }
            }

            _storage.TryWrite(workId, () => _store.Write(path, shard, ShardTypeInfo));

            if (accepted.Count > 0)
            {
                applied.Partitions[partitionKey] = accepted;
            }
        }

        return applied;
    }

    private static string Seat(WorkLedgerEntry entry, string? anchor)
    {
        return anchor is null ? entry.Chapter : string.Concat(entry.Chapter, "|", Text(entry, anchor));
    }

    private void Sweep(string workId, string sourceId, string targetId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        Dictionary<string, string> moved = new(StringComparer.Ordinal) { [sourceId] = targetId };

        foreach (WorkLedgerRow row in WorkLedger.All)
        {
            IReadOnlyList<WorkLedgerField> fields = WorkLedger.References(row.Key);

            if (fields.Count == 0)
            {
                continue;
            }

            foreach (WorkIndexEntry volume in volumes)
            {
                string path = _storage.Layout.ShardFile(workId, row.Key, volume.Id);
                WorkLedgerShard? shard = _store.Read(path, ShardTypeInfo);

                if (shard is null || !WorkLedgerLinks.Rewire(shard.Entries, fields, moved))
                {
                    continue;
                }

                _storage.TryWrite(workId, () => _store.Write(path, shard, ShardTypeInfo));
            }
        }
    }

    private void Refresh(string workId, WorkLedgerPending pending)
    {
        if (!_snapshots.TryGetValue(workId, out Snapshot? snapshot))
        {
            return;
        }

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = snapshot.Trail;
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> next = new(trail, StringComparer.Ordinal);
        Dictionary<string, WorkLedgerState>? states = snapshot.States.IsValueCreated
            ? new Dictionary<string, WorkLedgerState>(snapshot.States.Value, StringComparer.Ordinal)
            : null;

        foreach ((string partitionKey, List<WorkLedgerEntry> added) in pending.Partitions)
        {
            List<WorkLedgerEntry> grown =
            [
                .. trail.TryGetValue(partitionKey, out IReadOnlyList<WorkLedgerEntry>? kept) ? kept : [],
                .. added.Select(Copy)
            ];

            Order(grown);
            next[partitionKey] = grown.AsReadOnly();

            if (states is not null && WorkLedger.Find(partitionKey) is { } row)
            {
                states[partitionKey] = Fold(row, grown);
            }
        }

        _snapshots[workId] = new Snapshot(next, states);
    }

    private static WorkLedgerEntry Copy(WorkLedgerEntry entry)
    {
        return new WorkLedgerEntry
        {
            Chapter = entry.Chapter,
            Fields = entry.Fields.ToDictionary(field => field.Key, field => field.Value.Clone(), StringComparer.Ordinal)
        };
    }

    private static WorkLedgerState Fold(WorkLedgerRow row, List<WorkLedgerEntry> collected)
    {
        Order(collected);

        string? anchor = WorkLedger.Anchor(row.Key);
        Dictionary<string, WorkLedgerEntry> current = new(StringComparer.Ordinal);

        if (anchor is not null)
        {
            foreach (WorkLedgerEntry entry in collected)
            {
                if (Text(entry, anchor) is { Length: > 0 } id)
                {
                    current[id] = entry;
                }
            }
        }

        IReadOnlyList<WorkLedgerEntry> history = collected.AsReadOnly();

        if (row.Merge == WorkLedgerMerge.Replace && anchor is not null)
        {
            HashSet<WorkLedgerEntry> latest = [.. current.Values];

            history = [.. collected.Where(latest.Contains)];
        }

        return new WorkLedgerState { History = history, Current = new ReadOnlyDictionary<string, WorkLedgerEntry>(current) };
    }

    private static void Order(List<WorkLedgerEntry> collected)
    {
        for (int index = 1; index < collected.Count; index++)
        {
            if (string.CompareOrdinal(collected[index - 1].Chapter, collected[index].Chapter) <= 0)
            {
                continue;
            }

            List<WorkLedgerEntry> ordered = [.. collected.OrderBy(entry => entry.Chapter, StringComparer.Ordinal)];

            collected.Clear();
            collected.AddRange(ordered);

            return;
        }
    }

    private sealed class Snapshot
    {
        public Snapshot(
            Dictionary<string, IReadOnlyList<WorkLedgerEntry>> trail,
            Dictionary<string, WorkLedgerState>? states = null)
        {
            Trail = new ReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>>(trail);
            States = new Lazy<IReadOnlyDictionary<string, WorkLedgerState>>(() =>
            {
                if (states is null)
                {
                    states = new Dictionary<string, WorkLedgerState>(StringComparer.Ordinal);

                    foreach (WorkLedgerRow row in WorkLedger.All)
                    {
                        states[row.Key] = Fold(row, [.. trail[row.Key]]);
                    }
                }

                return new ReadOnlyDictionary<string, WorkLedgerState>(states);
            });
        }

        public IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Trail { get; }

        public Lazy<IReadOnlyDictionary<string, WorkLedgerState>> States { get; }
    }

    private object Gate(string workId)
    {
        return _storage.Gate(workId);
    }
}
