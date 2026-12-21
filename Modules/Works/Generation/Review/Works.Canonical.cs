using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkCanonicalNote(string PartitionKey, string FieldKey, string Wanted, string Resolved)
{
    public bool Fabricated { get; init; }

    public string Target { get; init; } = string.Empty;
}

public sealed record WorkCanonicalResult
{
    public IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Changes { get; init; } =
        new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal);

    public IReadOnlyList<WorkCanonicalNote> Notes { get; init; } = [];

    public IReadOnlyList<WorkCanonicalNote> Dropped { get; init; } = [];

    public IReadOnlyList<AgentIssue> Issues { get; init; } = [];

    public IReadOnlyList<WorkEntityRow> Appended { get; init; } = [];
}

public sealed class WorkCanonical
{
    private readonly WorkStorage _storage;

    private readonly WorkEntities _entities;

    private readonly WorkLedgerStore _ledger;

    public WorkCanonical(WorkStorage storage, WorkEntities entities, WorkLedgerStore ledger)
    {
        _storage = storage;
        _entities = entities;
        _ledger = ledger;
    }

    public WorkCanonicalResult Run(string workId, string chapterId, JsonElement changes)
    {
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> kept = new(StringComparer.Ordinal);
        List<WorkCanonicalNote> notes = [];
        List<WorkCanonicalNote> dropped = [];
        List<AgentIssue> issues = [];

        WorkNameIndex names = new(_storage, _entities, workId);

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (!changes.TryGetProperty(partition.Key, out JsonElement value))
            {
                continue;
            }

            List<WorkLedgerEntry> rows = [];

            foreach (JsonElement item in partition.Single ? Single(value) : Many(value))
            {
                if (Row(workId, chapterId, partition, item, names, notes, dropped, issues) is { } row)
                {
                    rows.Add(row);
                }
            }

            if (rows.Count > 0)
            {
                Chain(partition, rows, workId);

                kept[partition.Key] = rows;
            }
        }

        return new WorkCanonicalResult
        {
            Changes = kept,
            Notes = notes,
            Dropped = dropped,
            Issues = issues,
            Appended = names.Appended
        };
    }

    private static IEnumerable<JsonElement> Single(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object && value.EnumerateObject().Any())
        {
            yield return value;
        }
    }

    private static IEnumerable<JsonElement> Many(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                yield return item;
            }
        }
    }

    private WorkLedgerEntry? Row(
        string workId,
        string chapterId,
        WorkLedgerRow partition,
        JsonElement item,
        WorkNameIndex names,
        List<WorkCanonicalNote> notes,
        List<WorkCanonicalNote> dropped,
        List<AgentIssue> issues)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };
        string? anchor = WorkLedger.Anchor(partition.Key);

        foreach (WorkLedgerField field in partition.Fields)
        {
            if (!item.TryGetProperty(field.Key, out JsonElement value))
            {
                continue;
            }

            if (field.Kind != WorkLedgerFieldKind.Reference)
            {
                entry.Fields[field.Key] = value.Clone();

                continue;
            }

            string named = field.NameKey is { Length: > 0 } nameKey
                && item.TryGetProperty(nameKey, out JsonElement carried)
                    ? Text(carried)
                    : string.Empty;

            if (field.Multiple)
            {
                List<string> resolved = [];

                foreach (string wanted in Texts(value))
                {
                    if (Resolve(workId, chapterId, partition, field, wanted, named, names, notes, issues)
                        is { Length: > 0 } id)
                    {
                        resolved.Add(id);

                        continue;
                    }

                    dropped.Add(Dropped(partition, field, wanted, names));
                }

                entry.Fields[field.Key] = WorkPlaceholders.Words(resolved);

                continue;
            }

            string one = Text(value);

            if (one.Length == 0 && named.Length == 0)
            {
                continue;
            }

            string? found = Resolve(
                workId,
                chapterId,
                partition,
                field,
                one,
                named,
                names,
                notes,
                issues);

            if (found is { Length: > 0 })
            {
                entry.Fields[field.Key] = WorkPlaceholders.Word(found);

                continue;
            }

            dropped.Add(Dropped(partition, field, one.Length > 0 ? one : named, names));

            if (field.Key == anchor)
            {
                return null;
            }
        }

        return anchor is null || WorkLedgerStore.Text(entry, anchor).Length > 0 ? entry : null;
    }

    private string? Resolve(
        string workId,
        string chapterId,
        WorkLedgerRow partition,
        WorkLedgerField field,
        string wanted,
        string named,
        WorkNameIndex names,
        List<WorkCanonicalNote> notes,
        List<AgentIssue> issues)
    {
        string target = field.ReferenceKey ?? string.Empty;

        if (wanted.Length > 0 && names.Knows(target, wanted))
        {
            if (Crossed(target, wanted, named, names) is { Length: > 0 } other)
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ChangesMismatched, wanted, named, other));
            }

            return wanted;
        }

        if (wanted.Length > 0 && Remembered(workId, wanted))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, wanted));

            return wanted;
        }

        foreach (string candidate in Candidates(wanted, named))
        {
            if (names.Knows(target, candidate))
            {
                Noted(partition, field, wanted, candidate, notes);

                return candidate;
            }

            if (names.Find(target, candidate) is { Length: > 0 } byName)
            {
                Noted(partition, field, wanted, byName, notes);

                return byName;
            }
        }

        if (!field.Appendable || WorkLedger.Storing(target) is not { Length: > 0 } kind)
        {
            return null;
        }

        string title = Titled(wanted, named, WorkLedger.IsDrafted(kind));

        if (title.Length == 0)
        {
            return null;
        }

        string appended = names.Append(chapterId, kind, title);

        if (appended.Length == 0)
        {
            return null;
        }

        if (wanted.Length > 0 && !string.Equals(wanted, appended, StringComparison.Ordinal))
        {
            Noted(partition, field, wanted, appended, notes);
        }

        issues.Add(WorkLedgerRules.Issue(
            WorkLedgerRules.EntityAppended,
            title,
            Designed(target),
            WorkLedger.Entity(kind)?.Name ?? kind,
            appended));

        return appended;
    }

    private static string Crossed(string target, string wanted, string named, WorkNameIndex names)
    {
        if (named.Length == 0)
        {
            return string.Empty;
        }

        foreach (string candidate in Candidates(string.Empty, named))
        {
            if (names.Find(target, candidate) is { Length: > 0 } other)
            {
                return string.Equals(other, wanted, StringComparison.Ordinal) ? string.Empty : other;
            }
        }

        return string.Empty;
    }

    private static void Noted(
        WorkLedgerRow partition,
        WorkLedgerField field,
        string wanted,
        string resolved,
        List<WorkCanonicalNote> notes)
    {
        if (wanted.Length == 0 || string.Equals(wanted, resolved, StringComparison.Ordinal))
        {
            return;
        }

        notes.Add(new WorkCanonicalNote(partition.Key, field.Key, wanted, resolved));
    }

    private static WorkCanonicalNote Dropped(
        WorkLedgerRow partition,
        WorkLedgerField field,
        string wanted,
        WorkNameIndex names)
    {
        string target = field.ReferenceKey ?? string.Empty;

        return new WorkCanonicalNote(partition.Key, field.Key, wanted, string.Empty)
        {
            Fabricated = WorkIdentity.Looks(wanted) && !names.Knows(target, wanted),
            Target = Designed(target)
        };
    }

    private static IEnumerable<string> Candidates(string wanted, string named)
    {
        if (named.Length > 0)
        {
            yield return named;

            if (Bare(named) is { Length: > 0 } plain)
            {
                yield return plain;
            }
        }

        if (wanted.Length == 0)
        {
            yield break;
        }

        if (Bracketed(wanted) is { Length: > 0 } inside)
        {
            yield return inside;
        }

        yield return wanted;

        if (Bare(wanted) is { Length: > 0 } stripped)
        {
            yield return stripped;
        }
    }

    private static string Titled(string wanted, string named, bool drafted)
    {
        if (named.Length > 0)
        {
            return WorkIdentity.Looks(named)
                ? string.Empty
                : Bare(named) is { Length: > 0 } plain ? plain : named;
        }

        if (drafted || WorkIdentity.Looks(wanted))
        {
            return string.Empty;
        }

        return Bare(wanted) is { Length: > 0 } stripped ? stripped : wanted;
    }

    private static string Designed(string target)
    {
        if (WorkDomains.Find(target) is { } domain)
        {
            return domain.Name;
        }

        return WorkLedger.Entity(target)?.Name ?? target;
    }

    private bool Remembered(string workId, string id)
    {
        foreach (WorkLedgerState state in _ledger.Read(workId).Values)
        {
            if (state.Current.ContainsKey(id))
            {
                return true;
            }
        }

        return false;
    }

    private void Chain(WorkLedgerRow partition, List<WorkLedgerEntry> rows, string workId)
    {
        if (partition.Key != WorkLedger.CharacterPlacesKey)
        {
            return;
        }

        Dictionary<string, string> last = new(StringComparer.Ordinal);
        WorkLedgerState state = _ledger.State(workId, partition.Key);

        foreach ((string character, WorkLedgerEntry entry) in state.Current)
        {
            last[character] = WorkLedgerStore.Text(entry, WorkLedger.ToField);
        }

        foreach (WorkLedgerEntry row in rows)
        {
            string character = WorkLedgerStore.Text(row, WorkLedger.CharacterField);

            if (character.Length == 0)
            {
                continue;
            }

            if (WorkLedgerStore.Text(row, WorkLedger.FromField).Length == 0
                && last.TryGetValue(character, out string? previous)
                && previous.Length > 0)
            {
                row.Fields[WorkLedger.FromField] = WorkPlaceholders.Word(previous);
            }

            if (WorkLedgerStore.Text(row, WorkLedger.ToField) is { Length: > 0 } arrived)
            {
                last[character] = arrived;
            }
        }
    }

    private static string Bracketed(string wanted)
    {
        int open = wanted.IndexOfAny(['（', '(']);
        int close = wanted.LastIndexOfAny(['）', ')']);

        return open >= 0 && close > open ? wanted[(open + 1)..close].Trim() : string.Empty;
    }

    private static string Bare(string wanted)
    {
        int open = wanted.IndexOfAny(['（', '(']);

        return open > 0 ? wanted[..open].Trim() : string.Empty;
    }

    private static IReadOnlyList<string> Texts(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return Text(value) is { Length: > 0 } single ? [single] : [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(text => text.Length > 0)
        ];
    }

    private static string Text(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    private sealed class WorkNameIndex
    {
        private readonly WorkStorage _storage;

        private readonly WorkEntities _entities;

        private readonly string _workId;

        private readonly Dictionary<string, HashSet<string>> _ids = new(StringComparer.Ordinal);

        private readonly Dictionary<string, Dictionary<string, string?>> _named =
            new(StringComparer.Ordinal);

        private readonly List<WorkEntityRow> _appended = [];

        public WorkNameIndex(WorkStorage storage, WorkEntities entities, string workId)
        {
            _storage = storage;
            _entities = entities;
            _workId = workId;
        }

        public IReadOnlyList<WorkEntityRow> Appended => _appended;

        public bool Knows(string target, string id)
        {
            Load(target);

            return _ids[target].Contains(id);
        }

        public string? Find(string target, string name)
        {
            if (name.Length == 0)
            {
                return null;
            }

            Load(target);

            return _named[target].TryGetValue(name, out string? id) ? id : null;
        }

        public string Append(string chapterId, string kind, string name)
        {
            if (name.Length == 0)
            {
                return string.Empty;
            }

            string target = WorkLedger.Designed(kind) ?? kind;

            if (Find(target, name) is { Length: > 0 } existing)
            {
                return existing;
            }

            int number = _entities.Upcoming(_workId, kind)
                + _appended.Count(pending => string.Equals(pending.Kind, kind, StringComparison.Ordinal));

            WorkEntityRow drafted = new()
            {
                Id = WorkIdentity.Compose(kind, number),
                Kind = kind,
                Name = name,
                FirstChapter = chapterId,
                Origin = WorkEntityOrigin.Declared
            };

            _appended.Add(drafted);
            _ids.Remove(target);
            _named.Remove(target);

            return drafted.Id;
        }

        private void Load(string target)
        {
            if (_ids.ContainsKey(target))
            {
                return;
            }

            HashSet<string> ids = new(StringComparer.Ordinal);
            Dictionary<string, string?> named = new(StringComparer.OrdinalIgnoreCase);

            if (!WorkLedger.IsRegistry(target))
            {
                foreach (WorkIndexEntry entry in _storage.Entries(_workId, target))
                {
                    ids.Add(entry.Id);

                    Name(named, entry.Title, entry.Id);
                }
            }

            string kind = WorkLedger.IsRegistry(target)
                ? target
                : WorkLedger.Draft(target) ?? string.Empty;

            if (kind.Length > 0)
            {
                foreach (WorkEntityRow row in _entities.All(_workId).Concat(_appended))
                {
                    if (string.Equals(row.Kind, kind, StringComparison.Ordinal))
                    {
                        ids.Add(row.Id);

                        Name(named, row.Name, row.Id);
                    }
                }
            }

            _ids[target] = ids;
            _named[target] = named;
        }

        private static void Name(Dictionary<string, string?> named, string name, string id)
        {
            if (name.Length > 0)
            {
                named[name] = named.ContainsKey(name) ? null : id;
            }
        }
    }
}
