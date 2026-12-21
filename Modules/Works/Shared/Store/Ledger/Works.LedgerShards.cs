using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed class WorkLedgerShards
{
    private static readonly JsonTypeInfo<WorkLedgerShard> ShardTypeInfo =
        JsonTypeInfoFactory.Readable<WorkLedgerShard>(WorkLedgerStoreJson.Default);

    private readonly WorkStorage _storage;

    private readonly WorkEntities _entities;

    private readonly IJsonStore _store;

    private readonly Func<string, object> _gate;

    private readonly Action<string> _bust;

    private readonly Func<string, IReadOnlyDictionary<string, WorkLedgerState>> _read;

    public WorkLedgerShards(
        WorkStorage storage,
        WorkEntities entities,
        IJsonStore store,
        Func<string, object> gate,
        Action<string> bust,
        Func<string, IReadOnlyDictionary<string, WorkLedgerState>> read)
    {
        _storage = storage;
        _entities = entities;
        _store = store;
        _gate = gate;
        _bust = bust;
        _read = read;
    }

    private IReadOnlyList<WorkLedgerEntry> Shard(string workId, string partitionKey, string volumeId)
    {
        return _store.Read(_storage.Layout.ShardFile(workId, partitionKey, volumeId), ShardTypeInfo)?.Entries ?? [];
    }

    public bool Erase(string workId, string volumeId, IReadOnlyCollection<string> chapterIds)
    {
        if (volumeId.Length == 0 || chapterIds.Count == 0)
        {
            return false;
        }

        HashSet<string> gone = new(chapterIds, StringComparer.Ordinal);

        lock (_gate(workId))
        {
            bool touched = false;

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                string path = _storage.Layout.ShardFile(workId, row.Key, volumeId);
                WorkLedgerShard? shard = _store.Read(path, ShardTypeInfo);

                if (shard is null || shard.Entries.RemoveAll(entry => gone.Contains(entry.Chapter)) == 0)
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

            _bust(workId);

            Reseat(workId, gone);

            return touched;
        }
    }

    public bool Discard(string workId, string volumeId, IReadOnlyCollection<string> chapterIds)
    {
        if (volumeId.Length == 0)
        {
            return false;
        }

        lock (_gate(workId))
        {
            bool touched = false;

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                string path = _storage.Layout.ShardFile(workId, row.Key, volumeId);

                if (_store.Read(path, ShardTypeInfo) is null)
                {
                    continue;
                }

                _storage.TryWrite(workId, () => _store.Delete(path));

                touched = true;
            }

            _bust(workId);

            Reseat(workId, new HashSet<string>(chapterIds, StringComparer.Ordinal));

            return touched;
        }
    }

    public int Trim(string workId)
    {
        lock (_gate(workId))
        {
            IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
            int dropped = 0;

            foreach (WorkLedgerRow partition in WorkLedger.All.Where(WorkLedgerTrim.Trims))
            {
                Dictionary<string, List<WorkLedgerEntry>> byVolume = new(StringComparer.Ordinal);
                List<WorkLedgerEntry> all = [];

                foreach (WorkIndexEntry volume in volumes)
                {
                    List<WorkLedgerEntry> rows = [.. Shard(workId, partition.Key, volume.Id)];

                    byVolume[volume.Id] = rows;
                    all.AddRange(rows);
                }

                if (all.Count == 0)
                {
                    continue;
                }

                HashSet<WorkLedgerEntry> kept = [.. WorkLedgerTrim.Keep(partition, all)];

                if (kept.Count == all.Count)
                {
                    continue;
                }

                dropped += all.Count - kept.Count;

                foreach ((string volumeId, List<WorkLedgerEntry> rows) in byVolume)
                {
                    if (rows.Count == 0 || rows.All(kept.Contains))
                    {
                        continue;
                    }

                    string path = _storage.Layout.ShardFile(workId, partition.Key, volumeId);
                    WorkLedgerShard shard = new() { Entries = [.. rows.Where(kept.Contains)] };

                    if (shard.Entries.Count == 0)
                    {
                        _storage.TryWrite(workId, () => _store.Delete(path));
                    }
                    else
                    {
                        _storage.TryWrite(workId, () => _store.Write(path, shard, ShardTypeInfo));
                    }
                }
            }

            if (dropped > 0)
            {
                _bust(workId);
            }

            return dropped;
        }
    }

    public async Task<int> TrimAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => Trim(workId), token);
    }

    public bool Relocate(string workId, string chapterId, string sourceVolumeId, string targetVolumeId)
    {
        if (chapterId.Length == 0
            || sourceVolumeId.Length == 0
            || targetVolumeId.Length == 0
            || string.Equals(sourceVolumeId, targetVolumeId, StringComparison.Ordinal))
        {
            return false;
        }

        lock (_gate(workId))
        {
            bool moved = false;

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                string source = _storage.Layout.ShardFile(workId, row.Key, sourceVolumeId);
                WorkLedgerShard? shard = _store.Read(source, ShardTypeInfo);

                if (shard is null)
                {
                    continue;
                }

                List<WorkLedgerEntry> taken =
                [
                    .. shard.Entries.Where(entry =>
                        string.Equals(entry.Chapter, chapterId, StringComparison.Ordinal))
                ];

                if (taken.Count == 0)
                {
                    continue;
                }

                shard.Entries.RemoveAll(entry =>
                    string.Equals(entry.Chapter, chapterId, StringComparison.Ordinal));

                if (shard.Entries.Count == 0)
                {
                    _storage.TryWrite(workId, () => _store.Delete(source));
                }
                else
                {
                    _storage.TryWrite(workId, () => _store.Write(source, shard, ShardTypeInfo));
                }

                string target = _storage.Layout.ShardFile(workId, row.Key, targetVolumeId);
                WorkLedgerShard landed = _store.Read(target, ShardTypeInfo) ?? new WorkLedgerShard();

                landed.Entries.AddRange(taken);

                _storage.TryWrite(workId, () => _store.Write(target, landed, ShardTypeInfo));

                moved = true;
            }

            if (moved)
            {
                _bust(workId);
            }

            return moved;
        }
    }

    public void Settle(string workId, string chapterId)
    {
        if (chapterId.Length == 0)
        {
            return;
        }

        lock (_gate(workId))
        {
            Reseat(workId, new HashSet<string>(StringComparer.Ordinal) { chapterId });
        }
    }

    private void Reseat(string workId, IReadOnlySet<string> chapterIds)
    {
        if (chapterIds.Count == 0)
        {
            return;
        }

        List<WorkEntityRow> orphans =
        [
            .. _entities.All(workId).Where(entity => chapterIds.Contains(entity.FirstChapter))
        ];

        if (orphans.Count == 0)
        {
            return;
        }

        Dictionary<string, string> earliest = Earliest(workId, orphans);

        foreach (WorkEntityRow row in orphans)
        {
            if (earliest.TryGetValue(row.Id, out string? next) && next.Length > 0)
            {
                _entities.Retarget(workId, row.Id, next);
            }
            else
            {
                _entities.Remove(workId, row.Id);
            }
        }
    }

    private Dictionary<string, string> Earliest(string workId, IReadOnlyList<WorkEntityRow> wanted)
    {
        Dictionary<string, string> earliest = new(StringComparer.Ordinal);

        foreach ((string partitionKey, WorkLedgerState state) in _read(workId))
        {
            IReadOnlyList<WorkLedgerField> fields = WorkLedger.References(partitionKey);

            if (fields.Count == 0)
            {
                continue;
            }

            foreach (WorkLedgerEntry entry in state.History)
            {
                if (entry.Chapter.Length == 0)
                {
                    continue;
                }

                foreach (WorkEntityRow row in wanted)
                {
                    if (!WorkLedgerLinks.Mentions(entry, fields, row.Id))
                    {
                        continue;
                    }

                    if (!earliest.TryGetValue(row.Id, out string? kept)
                        || string.CompareOrdinal(entry.Chapter, kept) < 0)
                    {
                        earliest[row.Id] = entry.Chapter;
                    }
                }
            }
        }

        return earliest;
    }
}
