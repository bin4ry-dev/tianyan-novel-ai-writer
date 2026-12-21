using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkEntityRegistry))]
internal sealed partial class WorkEntityJson : JsonSerializerContext
{
}

public enum WorkEntityOrigin
{
    Declared,
    Authored
}

public sealed class WorkEntityRow
{
    public string Id { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string FirstChapter { get; set; } = string.Empty;

    public WorkEntityOrigin Origin { get; set; }
}

public sealed class WorkEntityRegistry
{
    public Dictionary<string, int> NextNumbers { get; set; } = new(StringComparer.Ordinal);

    public List<WorkEntityRow> Entities { get; set; } = [];
}

public sealed class WorkEntities
{
    private static readonly JsonTypeInfo<WorkEntityRegistry> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkEntityRegistry>(WorkEntityJson.Default);

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly ConcurrentDictionary<string, WorkEntityRegistry> _registries =
        new(StringComparer.OrdinalIgnoreCase);

    public WorkEntities(WorkStorage storage, IJsonStore store)
    {
        _storage = storage;
        _store = store;

        storage.OnForget((Action)Forget);
        storage.OnForget((Action<string>)Forget);
    }

    public IReadOnlyList<WorkEntityRow> All(string workId)
    {
        return Registry(workId).Entities;
    }

    public async Task<IReadOnlyList<WorkEntityRow>> AllAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => All(workId), token);
    }

    public WorkEntityRow? Find(string workId, string? id)
    {
        return id is null
            ? null
            : All(workId).FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.Ordinal));
    }

    public WorkEntityRow? Named(string workId, string kind, string name)
    {
        return All(workId).FirstOrDefault(row =>
            string.Equals(row.Kind, kind, StringComparison.Ordinal)
            && string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public WorkEntityRow Append(
        string workId,
        string kind,
        string name,
        string firstChapter,
        WorkEntityOrigin origin)
    {
        GuardKind(kind);

        lock (Gate(workId))
        {
            WorkEntityRegistry registry = Registry(workId);

            WorkEntityRow row = new()
            {
                Id = NextId(registry, kind),
                Kind = kind,
                Name = name,
                FirstChapter = firstChapter,
                Origin = origin
            };

            registry.Entities.Add(row);

            Save(workId, registry);

            return row;
        }
    }

    public int Upcoming(string workId, string kind)
    {
        GuardKind(kind);

        lock (Gate(workId))
        {
            return Number(Registry(workId), kind);
        }
    }

    public IReadOnlyDictionary<string, string> Admit(string workId, IReadOnlyList<WorkEntityRow> wanted)
    {
        Dictionary<string, string> moved = new(StringComparer.Ordinal);

        if (wanted.Count == 0)
        {
            return moved;
        }

        foreach (WorkEntityRow row in wanted)
        {
            GuardKind(row.Kind);
        }

        lock (Gate(workId))
        {
            WorkEntityRegistry registry = Registry(workId);
            bool grew = false;

            foreach (WorkEntityRow row in wanted)
            {
                WorkEntityRow? kept = registry.Entities.FirstOrDefault(entity =>
                    string.Equals(entity.Kind, row.Kind, StringComparison.Ordinal)
                    && string.Equals(entity.Name, row.Name, StringComparison.OrdinalIgnoreCase));

                if (kept is null)
                {
                    kept = new WorkEntityRow
                    {
                        Id = NextId(registry, row.Kind),
                        Kind = row.Kind,
                        Name = row.Name,
                        FirstChapter = row.FirstChapter,
                        Origin = row.Origin
                    };

                    registry.Entities.Add(kept);
                    grew = true;
                }

                if (!string.Equals(kept.Id, row.Id, StringComparison.Ordinal))
                {
                    moved[row.Id] = kept.Id;
                }
            }

            if (grew)
            {
                Save(workId, registry);
            }

            return moved;
        }
    }

    public bool Rename(string workId, string id, string name)
    {
        lock (Gate(workId))
        {
            WorkEntityRegistry registry = Registry(workId);
            WorkEntityRow? row = registry.Entities
                .FirstOrDefault(entity => string.Equals(entity.Id, id, StringComparison.Ordinal));

            if (row is null || name.Length == 0 || string.Equals(row.Name, name, StringComparison.Ordinal))
            {
                return false;
            }

            row.Name = name;

            Save(workId, registry);

            return true;
        }
    }

    public bool Retarget(string workId, string id, string firstChapter)
    {
        lock (Gate(workId))
        {
            WorkEntityRegistry registry = Registry(workId);
            WorkEntityRow? row = registry.Entities
                .FirstOrDefault(entity => string.Equals(entity.Id, id, StringComparison.Ordinal));

            if (row is null || string.Equals(row.FirstChapter, firstChapter, StringComparison.Ordinal))
            {
                return false;
            }

            row.FirstChapter = firstChapter;

            Save(workId, registry);

            return true;
        }
    }

    public bool Remove(string workId, string id)
    {
        lock (Gate(workId))
        {
            WorkEntityRegistry registry = Registry(workId);

            if (registry.Entities.RemoveAll(row => string.Equals(row.Id, id, StringComparison.Ordinal)) == 0)
            {
                return false;
            }

            Save(workId, registry);

            return true;
        }
    }

    public void Forget()
    {
        _registries.Clear();
    }

    public void Forget(string workId)
    {
        lock (Gate(workId))
        {
            _registries.TryRemove(workId, out _);
        }
    }

    private static void GuardKind(string kind)
    {
        if (!WorkLedger.IsRegistry(kind))
        {
            throw new ArgumentException($"不是账本实体类别：{kind}", nameof(kind));
        }
    }

    private static string NextId(WorkEntityRegistry registry, string kind)
    {
        int number = Number(registry, kind);

        registry.NextNumbers[kind] = number + 1;

        return WorkIdentity.Compose(kind, number);
    }

    private static int Number(WorkEntityRegistry registry, string kind)
    {
        int stored = registry.NextNumbers.TryGetValue(kind, out int kept) ? kept : 1;

        return Math.Max(
            stored,
            WorkIdentity.NextNumber(
                registry.Entities
                    .Where(row => string.Equals(row.Kind, kind, StringComparison.Ordinal))
                    .Select(row => row.Id),
                kind));
    }

    private WorkEntityRegistry Registry(string workId)
    {
        if (_registries.TryGetValue(workId, out WorkEntityRegistry? cached))
        {
            return cached;
        }

        lock (Gate(workId))
        {
            if (_registries.TryGetValue(workId, out WorkEntityRegistry? loaded))
            {
                return loaded;
            }

            WorkEntityRegistry read = _store.Read(_storage.Layout.EntitiesFile(workId), TypeInfo)
                ?? new WorkEntityRegistry();

            read.Entities.RemoveAll(row => row.Id.Length == 0 || !WorkLedger.IsRegistry(row.Kind));

            _registries[workId] = read;

            return read;
        }
    }

    private void Save(string workId, WorkEntityRegistry registry)
    {
        _storage.TryWrite(workId, () =>
        {
            _store.Write(_storage.Layout.EntitiesFile(workId), registry, TypeInfo);
            _registries[workId] = registry;
        });
    }

    private object Gate(string workId)
    {
        return _storage.Gate(workId);
    }
}
