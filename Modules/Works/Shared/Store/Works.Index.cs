using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WorkIndex))]
[JsonSerializable(typeof(WorkRecord))]
internal sealed partial class WorksStorageJson : JsonSerializerContext
{
}

public enum WorkLedgerStanding
{
    None,
    Booked,
    Pending,
    Failed,
    Stale
}

public enum WorkPolishState
{
    None,
    Running,
    Rejected,
    Polished
}

public sealed class WorkPolishIssue
{
    public string RuleKey { get; set; } = string.Empty;

    public List<string> Arguments { get; set; } = [];
}

public sealed class WorkPolishMark
{
    public WorkPolishState State { get; set; }

    public DateTimeOffset At { get; set; }

    public int Before { get; set; }

    public int After { get; set; }

    public List<WorkPolishIssue> Issues { get; set; } = [];

    public WorkPolishMark Copy()
    {
        return new WorkPolishMark
        {
            State = State,
            At = At,
            Before = Before,
            After = After,
            Issues =
            [
                .. Issues.Select(issue => new WorkPolishIssue
                {
                    RuleKey = issue.RuleKey,
                    Arguments = [.. issue.Arguments]
                })
            ]
        };
    }
}

public sealed class WorkIndexEntry
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public int Order { get; set; }

    public string? ParentId { get; set; }

    public string? CategoryKey { get; set; }

    public int Words { get; set; }

    public int Number { get; set; }

    public string ChapterId { get; set; } = string.Empty;

    public string IdentityStamp { get; set; } = string.Empty;

    public WorkLedgerStanding Standing { get; set; }

    public bool Shaky { get; set; }

    public bool Background { get; set; }

    public string Digest { get; set; } = string.Empty;

    public int Revision { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WorkPolishMark? Polish { get; set; }
}

public sealed class WorkIndex
{
    public int NextNumber { get; set; } = 1;

    public int NextRevision { get; set; } = 1;

    public List<WorkIndexEntry> Entries { get; set; } = [];
}

public sealed class WorkRecord
{
    public string Title { get; set; } = string.Empty;

    public int Order { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ModifiedAt { get; set; }
}

public sealed class WorkNumbering
{
    private readonly WorkIndex _index;

    internal WorkNumbering(WorkIndex index)
    {
        _index = index;
    }

    public string Next(string domainKey)
    {
        string id = WorkIdentity.Compose(domainKey, _index.NextNumber);

        _index.NextNumber++;

        return id;
    }

    public void Reserve(string domainKey, string entryId)
    {
        if (WorkIdentity.TryParse(entryId, domainKey, out int number) && number >= _index.NextNumber)
        {
            _index.NextNumber = number + 1;
        }
    }

    public int Revise()
    {
        int revision = _index.NextRevision;

        _index.NextRevision++;

        return revision;
    }
}

public sealed class WorkStorage
{
    private static readonly JsonTypeInfo<WorkIndex> IndexTypeInfo =
        JsonTypeInfoFactory.Readable<WorkIndex>(WorksStorageJson.Default);

    private static readonly JsonTypeInfo<WorkRecord> RecordTypeInfo =
        JsonTypeInfoFactory.Readable<WorkRecord>(WorksStorageJson.Default);

    private readonly IJsonStore _store;

    private readonly ConcurrentDictionary<string, WorkIndex> _indexes = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, WorkRecord> _records = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, object> _gates = new(StringComparer.OrdinalIgnoreCase);

    private readonly List<Action> _forgets = [];

    private readonly List<Action<string>> _workForgets = [];

    private readonly ConcurrentDictionary<string, byte> _retired = new(StringComparer.Ordinal);

    public WorkStorage(WorkLayout layout, IJsonStore store)
    {
        Layout = layout;
        _store = store;
    }

    public WorkLayout Layout { get; }

    public void Retire(string workId)
    {
        lock (Gate(workId))
        {
            _retired[workId] = 0;
        }
    }

    public void Reinstate(string workId)
    {
        lock (Gate(workId))
        {
            _retired.TryRemove(workId, out _);
        }
    }

    public bool IsRetired(string workId)
    {
        lock (Gate(workId))
        {
            return _retired.ContainsKey(workId);
        }
    }

    public bool TryWrite(string workId, Action write)
    {
        lock (Gate(workId))
        {
            if (_retired.ContainsKey(workId))
            {
                return false;
            }

            write();

            return true;
        }
    }

    public bool TryWrite<T>(string workId, Func<T> write, out T result)
    {
        T? value = default;
        bool admitted = TryWrite(workId, () => value = write());
        result = value!;

        return admitted;
    }

    public bool CreateRecord(string workId, WorkRecord record)
    {
        lock (Gate(workId))
        {
            if (Directory.Exists(Layout.WorkDirectory(workId)))
            {
                return false;
            }

            _store.Write(Layout.WorkFile(workId), record, RecordTypeInfo);
            _retired.TryRemove(workId, out _);
            _records[workId] = record;

            return true;
        }
    }

    public IReadOnlyList<string> WorkIds()
    {
        if (!Directory.Exists(Layout.ProjectsRoot))
        {
            return [];
        }

        List<string> found = [];

        foreach (string directory in Directory.EnumerateDirectories(Layout.ProjectsRoot))
        {
            string name = Path.GetFileName(directory);

            if (WorkIdentity.IsValid(name, WorkIdentity.WorkPrefix))
            {
                found.Add(name);
            }
        }

        found.Sort(StringComparer.Ordinal);

        return found;
    }

    public WorkRecord? ReadRecord(string workId)
    {
        if (_records.TryGetValue(workId, out WorkRecord? cached))
        {
            return cached;
        }

        lock (Gate(workId))
        {
            return LoadRecord(workId);
        }
    }

    public bool WriteRecord(string workId, WorkRecord record)
    {
        lock (Gate(workId))
        {
            if (!TryWrite(workId, () => _store.Write(Layout.WorkFile(workId), record, RecordTypeInfo)))
            {
                return false;
            }

            _records[workId] = record;

            return true;
        }
    }

    public IReadOnlyList<WorkIndexEntry> Entries(string workId, string domainKey)
    {
        string key = CacheKey(workId, domainKey);

        if (_indexes.TryGetValue(key, out WorkIndex? cached))
        {
            return cached.Entries;
        }

        lock (Gate(workId))
        {
            return LoadIndex(key, workId, domainKey).Entries;
        }
    }

    public T Mutate<T>(string workId, string domainKey, Func<List<WorkIndexEntry>, T> change)
    {
        return Mutate(workId, domainKey, (entries, _) => change(entries));
    }

    public T Mutate<T>(string workId, string domainKey, Func<List<WorkIndexEntry>, WorkNumbering, T> change)
    {
        return Commit(workId, domainKey, (entries, numbering) => (change(entries, numbering), true));
    }

    public bool Update(string workId, string domainKey, Func<List<WorkIndexEntry>, bool> change)
    {
        lock (Gate(workId))
        {
            if (_retired.ContainsKey(workId))
            {
                return false;
            }

            return Commit(workId, domainKey, (entries, _) =>
            {
                bool changed = change(entries);

                return (changed, changed);
            });
        }
    }

    private T Commit<T>(
        string workId,
        string domainKey,
        Func<List<WorkIndexEntry>, WorkNumbering, (T Result, bool Changed)> change)
    {
        string key = CacheKey(workId, domainKey);

        lock (Gate(workId))
        {
            WorkIndex index = LoadIndex(key, workId, domainKey);

            WorkIndex draft = new()
            {
                NextNumber = index.NextNumber,
                NextRevision = Math.Max(1, index.NextRevision),
                Entries = new List<WorkIndexEntry>(index.Entries.Count + 1)
            };

            foreach (WorkIndexEntry entry in index.Entries)
            {
                draft.Entries.Add(Copy(entry));
            }

            WorkNumbering numbering = new(draft);

            (T result, bool changed) = change(draft.Entries, numbering);

            if (!changed)
            {
                return result;
            }

            draft.Entries.Sort(Compare);

            if (!TryWrite(workId, () => _store.Write(Layout.DomainIndexFile(workId, domainKey), draft, IndexTypeInfo)))
            {
                return result;
            }

            _indexes[key] = draft;

            return result;
        }
    }

    public static int Compare(WorkIndexEntry left, WorkIndexEntry right)
    {
        int leftNumber = StructuralNumber(left);
        int rightNumber = StructuralNumber(right);
        int byOrder = leftNumber > 0 && rightNumber > 0
            ? leftNumber.CompareTo(rightNumber)
            : left.Order.CompareTo(right.Order);

        return byOrder != 0 ? byOrder : string.CompareOrdinal(left.Id, right.Id);
    }

    private static int StructuralNumber(WorkIndexEntry entry)
    {
        if (WorkIdentity.TryParse(entry.Id, WorkDomains.VolumeKey, out int volume))
        {
            return volume;
        }

        if (WorkIdentity.TryParse(entry.Id, WorkDomains.ChapterKey, out int chapter))
        {
            return entry.Number > 0 ? entry.Number : chapter;
        }

        return WorkIdentity.IsValid(entry.Id, WorkDomains.BlueprintKey) ? WorkIdentity.ChapterNumber(entry.ChapterId) : 0;
    }

    public void Forget()
    {
        _indexes.Clear();
        _records.Clear();

        lock (_forgets)
        {
            foreach (Action forget in _forgets)
            {
                forget();
            }
        }
    }

    public void Forget(string workId)
    {
        lock (Gate(workId))
        {
            _records.TryRemove(workId, out _);
            string prefix = workId + "|";

            foreach (string key in _indexes.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    _indexes.TryRemove(key, out _);
                }
            }
        }

        Action<string>[] listeners;

        lock (_workForgets)
        {
            listeners = [.. _workForgets];
        }

        foreach (Action<string> listener in listeners)
        {
            listener(workId);
        }
    }

    public void OnForget(Action<string> forget)
    {
        lock (_workForgets)
        {
            _workForgets.Add(forget);
        }
    }

    public void OnForget(Action forget)
    {
        lock (_forgets)
        {
            _forgets.Add(forget);
        }
    }

    internal object Gate(string workId)
    {
        return _gates.GetOrAdd(workId, _ => new object());
    }

    private WorkRecord? LoadRecord(string workId)
    {
        if (_records.TryGetValue(workId, out WorkRecord? cached))
        {
            return cached;
        }

        WorkRecord? read = _store.Read(Layout.WorkFile(workId), RecordTypeInfo);

        if (read is not null)
        {
            _records[workId] = read;
        }

        return read;
    }

    private WorkIndex LoadIndex(string key, string workId, string domainKey)
    {
        if (_indexes.TryGetValue(key, out WorkIndex? cached))
        {
            return cached;
        }

        WorkIndex loaded = Normalize(_store.Read(Layout.DomainIndexFile(workId, domainKey), IndexTypeInfo));

        _indexes[key] = loaded;

        return loaded;
    }

    private static WorkIndex Normalize(WorkIndex? index)
    {
        if (index is null)
        {
            return new WorkIndex();
        }

        index.Entries.RemoveAll(entry => string.IsNullOrWhiteSpace(entry.Id));
        index.Entries.Sort(Compare);

        int highest = 0;

        foreach (WorkIndexEntry entry in index.Entries)
        {
            string prefix = entry.Id.Split('-')[0];

            if (WorkIdentity.TryParse(entry.Id, prefix, out int number) && number > highest)
            {
                highest = number;
            }
        }

        if (index.NextNumber <= highest)
        {
            index.NextNumber = highest + 1;
        }

        return index;
    }

    private static WorkIndexEntry Copy(WorkIndexEntry entry)
    {
        return new WorkIndexEntry
        {
            Id = entry.Id,
            Title = entry.Title,
            Order = entry.Order,
            ParentId = entry.ParentId,
            CategoryKey = entry.CategoryKey,
            Words = entry.Words,
            Number = entry.Number,
            ChapterId = entry.ChapterId,
            IdentityStamp = entry.IdentityStamp,
            Standing = entry.Standing,
            Shaky = entry.Shaky,
            Background = entry.Background,
            Digest = entry.Digest,
            Revision = entry.Revision,
            Polish = entry.Polish?.Copy()
        };
    }

    private static string CacheKey(string workId, string domainKey)
    {
        return string.Concat(workId, "|", domainKey);
    }
}
