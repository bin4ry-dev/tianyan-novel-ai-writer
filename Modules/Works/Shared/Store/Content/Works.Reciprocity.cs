using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Json;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed record WorkReciprocalChange(string EntryId)
{
    public IReadOnlyDictionary<string, IReadOnlySet<string>> Removed { get; init; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);

    public string Digest { get; init; } = string.Empty;

    public bool Drops(string fieldKey, string targetId)
    {
        return Removed.TryGetValue(fieldKey, out IReadOnlySet<string>? gone) && gone.Contains(targetId);
    }
}

public sealed record WorkReciprocityResult(int Linked, int Unlinked, int Claimed)
{
    public static WorkReciprocityResult None { get; } = new(0, 0, 0);

    public int Total => Linked + Unlinked + Claimed;

    public bool IsEmpty => Total == 0;
}

public sealed class WorkReciprocity
{
    public const int TitleChars = 2;

    private static readonly char[] Stops = ['，', ',', '。', '；', ';', '：', ':', '\n', '\r'];

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly ILogger<WorkReciprocity> _logger;

    public WorkReciprocity(WorkStorage storage, IJsonStore store, ILogger<WorkReciprocity> logger)
    {
        _storage = storage;
        _store = store;
        _logger = logger;
    }

    public WorkReciprocityResult Close(string workId, string domainKey, string entryId)
    {
        return Close(workId, domainKey, [new WorkReciprocalChange(entryId)]);
    }

    public WorkReciprocityResult Close(
        string workId,
        string domainKey,
        IReadOnlyList<WorkReciprocalChange> changes)
    {
        if (changes.Count == 0 || !WorkFields.Pairs(domainKey))
        {
            return WorkReciprocityResult.None;
        }

        return _storage.TryWrite(workId, () => Closed(workId, domainKey, changes), out WorkReciprocityResult result)
            ? result
            : WorkReciprocityResult.None;
    }

    private WorkReciprocityResult Closed(
        string workId,
        string domainKey,
        IReadOnlyList<WorkReciprocalChange> changes)
    {
        IReadOnlyList<WorkReciprocalField> paired = WorkFields.Reciprocals(domainKey);
        IReadOnlyList<WorkIndexEntry> entries = _storage.Entries(workId, domainKey);
        HashSet<string> known = new(entries.Select(entry => entry.Id), StringComparer.Ordinal);
        IReadOnlyDictionary<string, string> titles = Titles(entries);
        Dictionary<string, WorkReciprocalChange> written = new(StringComparer.Ordinal);

        foreach (WorkReciprocalChange change in changes)
        {
            if (known.Contains(change.EntryId))
            {
                written[change.EntryId] = change;
            }
        }

        if (written.Count == 0)
        {
            return WorkReciprocityResult.None;
        }

        bool named = titles.Values.Any(written.ContainsKey);
        Dictionary<string, WorkEntryRecord?> read = new(StringComparer.Ordinal);
        List<(string Holder, string FieldKey, string Target)> links = [];
        int claimed = 0;

        foreach (WorkIndexEntry entry in entries)
        {
            bool mine = written.TryGetValue(entry.Id, out WorkReciprocalChange? change);

            if (Load(workId, domainKey, entry.Id, read) is not { } record)
            {
                continue;
            }

            if (mine)
            {
                claimed += Claim(
                    workId,
                    domainKey,
                    entry,
                    record,
                    paired,
                    titles,
                    read,
                    (fieldKey, id) => !change!.Drops(fieldKey, id));
            }
            else if (named)
            {
                claimed += Claim(
                    workId,
                    domainKey,
                    entry,
                    record,
                    paired,
                    titles,
                    read,
                    (fieldKey, id) => written.TryGetValue(id, out WorkReciprocalChange? owner)
                        && !owner.Drops(fieldKey, entry.Id));
            }

            foreach (WorkReciprocalField field in paired)
            {
                if (!record.Fields.TryGetValue(field.Key, out JsonElement value))
                {
                    continue;
                }

                foreach (string target in WorkMerge.Targets(field, value).Distinct(StringComparer.Ordinal))
                {
                    if (string.Equals(target, entry.Id, StringComparison.Ordinal) || !known.Contains(target))
                    {
                        continue;
                    }

                    if (mine
                        || (written.TryGetValue(target, out WorkReciprocalChange? counterpart)
                            && !counterpart.Drops(field.Key, entry.Id)))
                    {
                        links.Add((target, field.Key, entry.Id));
                    }
                }
            }
        }

        int unlinked = 0;

        foreach (WorkReciprocalChange change in written.Values)
        {
            foreach ((string fieldKey, IReadOnlySet<string> gone) in change.Removed)
            {
                if (paired.FirstOrDefault(field => field.Key == fieldKey) is not { } field)
                {
                    continue;
                }

                foreach (string target in gone)
                {
                    if (string.Equals(target, change.EntryId, StringComparison.Ordinal)
                        || !known.Contains(target)
                        || (written.ContainsKey(target) && Asserts(workId, domainKey, target, field, change.EntryId, read)))
                    {
                        continue;
                    }

                    if (Unlink(workId, domainKey, target, field, change.EntryId, read))
                    {
                        unlinked++;
                    }
                }
            }
        }

        int linked = 0;
        HashSet<(string, string, string)> done = [];

        foreach ((string holder, string fieldKey, string target) in links)
        {
            if (!done.Add((holder, fieldKey, target))
                || paired.FirstOrDefault(field => field.Key == fieldKey) is not { } field)
            {
                continue;
            }

            if (Link(workId, domainKey, holder, field, target, read))
            {
                linked++;
            }
        }

        return new WorkReciprocityResult(linked, unlinked, claimed);
    }

    private int Claim(
        string workId,
        string domainKey,
        WorkIndexEntry entry,
        WorkEntryRecord record,
        IReadOnlyList<WorkReciprocalField> paired,
        IReadOnlyDictionary<string, string> titles,
        Dictionary<string, WorkEntryRecord?> read,
        Func<string, string, bool> accepts)
    {
        int claimed = 0;

        foreach (WorkReciprocalField field in paired)
        {
            if (!field.IsTabled
                || !record.Fields.TryGetValue(field.Key, out JsonElement value)
                || value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            HashSet<string> spoken = new(WorkMerge.Targets(field, value), StringComparer.Ordinal) { entry.Id };

            if (Claimed(field, value, titles, spoken, entry.Title, id => accepts(field.Key, id)) is not { } rebuilt)
            {
                continue;
            }

            record.Fields[field.Key] = rebuilt.Value;

            if (!Save(workId, domainKey, entry.Id, record, read))
            {
                record.Fields[field.Key] = value;

                continue;
            }

            claimed += rebuilt.Count;

            _logger.LogInformation(
                "认回悬空引用：{DomainKey} {EntryId} 的 {FieldKey} 补上 {Count} 处标识",
                domainKey,
                entry.Id,
                field.Key,
                rebuilt.Count);
        }

        return claimed;
    }

    private static (JsonElement Value, int Count)? Claimed(
        WorkReciprocalField field,
        JsonElement value,
        IReadOnlyDictionary<string, string> titles,
        HashSet<string> spoken,
        string own,
        Func<string, bool> accepts)
    {
        List<JsonElement> rows = [.. value.EnumerateArray()];
        Dictionary<int, string> found = [];

        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].ValueKind != JsonValueKind.Object || Filled(rows[index], field.Row.Key))
            {
                continue;
            }

            if (Mentioned(field, rows[index], titles, own) is not { } entryId
                || spoken.Contains(entryId)
                || !accepts(entryId))
            {
                continue;
            }

            found[index] = entryId;
            spoken.Add(entryId);
        }

        return found.Count == 0 ? null : (Rewritten(field, rows, found), found.Count);
    }

    private static string? Mentioned(
        WorkReciprocalField field,
        JsonElement row,
        IReadOnlyDictionary<string, string> titles,
        string own)
    {
        List<string> leads = Leads(field, row);

        if (leads.Count == 0)
        {
            return null;
        }

        List<(string Title, string EntryId)> hits = [];

        foreach ((string title, string entryId) in titles)
        {
            if (title.Length >= TitleChars
                && !string.Equals(title, own, StringComparison.Ordinal)
                && leads.Any(lead => lead.Contains(title, StringComparison.Ordinal)))
            {
                hits.Add((title, entryId));
            }
        }

        string[] distinct =
        [
            .. hits
                .Where(hit => !hits.Any(other => other.Title.Length > hit.Title.Length
                    && other.Title.Contains(hit.Title, StringComparison.Ordinal)))
                .Select(hit => hit.EntryId)
                .Distinct(StringComparer.Ordinal)
        ];

        return distinct.Length == 1 ? distinct[0] : null;
    }

    private static List<string> Leads(WorkReciprocalField field, JsonElement row)
    {
        List<string> leads = [];

        foreach (WorkFieldRow child in field.Table!.Children)
        {
            if (child.Kind != WorkFieldKind.Text
                || !row.TryGetProperty(child.Key, out JsonElement value)
                || value.ValueKind != JsonValueKind.String
                || value.GetString()?.Trim() is not { Length: > 0 } text)
            {
                continue;
            }

            int stop = text.IndexOfAny(Stops);

            leads.Add(stop < 0 ? text : text[..stop]);
        }

        return leads;
    }

    private static JsonElement Rewritten(
        WorkReciprocalField field,
        IReadOnlyList<JsonElement> rows,
        IReadOnlyDictionary<int, string> found)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            for (int index = 0; index < rows.Count; index++)
            {
                if (!found.TryGetValue(index, out string? entryId))
                {
                    rows[index].WriteTo(writer);

                    continue;
                }

                writer.WriteStartObject();

                foreach (JsonProperty property in rows[index].EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);

                    if (string.Equals(property.Name, field.Row.Key, StringComparison.Ordinal))
                    {
                        Pointing(writer, field.Row, entryId);

                        continue;
                    }

                    property.Value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private bool Asserts(
        string workId,
        string domainKey,
        string holderId,
        WorkReciprocalField field,
        string targetId,
        Dictionary<string, WorkEntryRecord?> read)
    {
        return Load(workId, domainKey, holderId, read) is { } record
            && record.Fields.TryGetValue(field.Key, out JsonElement held)
            && WorkMerge.Targets(field, held).Contains(targetId, StringComparer.Ordinal);
    }

    private bool Link(
        string workId,
        string domainKey,
        string holderId,
        WorkReciprocalField field,
        string targetId,
        Dictionary<string, WorkEntryRecord?> read)
    {
        WorkEntryRecord record = Load(workId, domainKey, holderId, read) ?? new WorkEntryRecord();

        record.Fields.TryGetValue(field.Key, out JsonElement held);

        if (WorkMerge.Targets(field, held).Contains(targetId, StringComparer.Ordinal))
        {
            return false;
        }

        record.Fields[field.Key] = field.IsTabled
            ? Appended(field, held, targetId)
            : Joined(held, targetId);

        if (!Save(workId, domainKey, holderId, record, read))
        {
            return false;
        }

        _logger.LogInformation(
            "补上反向引用：{DomainKey} {HolderId} 的 {FieldKey} 指回 {TargetId}",
            domainKey,
            holderId,
            field.Key,
            targetId);

        return true;
    }

    private bool Unlink(
        string workId,
        string domainKey,
        string holderId,
        WorkReciprocalField field,
        string targetId,
        Dictionary<string, WorkEntryRecord?> read)
    {
        if (Load(workId, domainKey, holderId, read) is not { } record
            || !record.Fields.TryGetValue(field.Key, out JsonElement held)
            || !WorkMerge.Targets(field, held).Contains(targetId, StringComparer.Ordinal))
        {
            return false;
        }

        record.Fields[field.Key] = field.IsTabled
            ? Dropped(field, held, targetId)
            : Without(held, targetId);

        if (!Save(workId, domainKey, holderId, record, read))
        {
            return false;
        }

        _logger.LogInformation(
            "撤掉反向引用：{DomainKey} {HolderId} 的 {FieldKey} 不再指向 {TargetId}",
            domainKey,
            holderId,
            field.Key,
            targetId);

        return true;
    }

    private static JsonElement Dropped(WorkReciprocalField field, JsonElement held, string targetId)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement row in held.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object
                    && row.TryGetProperty(field.Row.Key, out JsonElement pointed)
                    && WorkMerge.Words(pointed).Contains(targetId, StringComparer.Ordinal))
                {
                    continue;
                }

                row.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static JsonElement Without(JsonElement held, string targetId)
    {
        if (held.ValueKind == JsonValueKind.String)
        {
            return JsonValues.Of(string.Empty);
        }

        return JsonValues.Of(
        [
            .. WorkMerge.Words(held).Where(id => !string.Equals(id, targetId, StringComparison.Ordinal))
        ]);
    }

    private static JsonElement Appended(WorkReciprocalField field, JsonElement held, string targetId)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            if (held.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement row in held.EnumerateArray())
                {
                    row.WriteTo(writer);
                }
            }

            writer.WriteStartObject();

            foreach (WorkFieldRow child in field.Table!.Children)
            {
                writer.WritePropertyName(child.Key);

                if (string.Equals(child.Key, field.Row.Key, StringComparison.Ordinal))
                {
                    Pointing(writer, child, targetId);

                    continue;
                }

                Blank(writer, child);
            }

            writer.WriteEndObject();
            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static JsonElement Joined(JsonElement held, string targetId)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            if (held.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in held.EnumerateArray())
                {
                    item.WriteTo(writer);
                }
            }
            else if (held.ValueKind == JsonValueKind.String && held.GetString() is { Length: > 0 } single)
            {
                writer.WriteStringValue(single);
            }

            writer.WriteStringValue(targetId);
            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static void Pointing(Utf8JsonWriter writer, WorkFieldRow row, string targetId)
    {
        if (!row.Multiple)
        {
            writer.WriteStringValue(targetId);

            return;
        }

        writer.WriteStartArray();
        writer.WriteStringValue(targetId);
        writer.WriteEndArray();
    }

    private static void Blank(Utf8JsonWriter writer, WorkFieldRow child)
    {
        switch (child.Kind)
        {
            case WorkFieldKind.Number:
                writer.WriteNumberValue(0);

                break;

            case WorkFieldKind.Reference when child.Multiple:
            case WorkFieldKind.Table:
                writer.WriteStartArray();
                writer.WriteEndArray();

                break;

            default:
                writer.WriteStringValue(string.Empty);

                break;
        }
    }

    private static bool Filled(JsonElement row, string key)
    {
        return row.TryGetProperty(key, out JsonElement value) && WorkMerge.Words(value).Any();
    }

    private static IReadOnlyDictionary<string, string> Titles(IReadOnlyList<WorkIndexEntry> entries)
    {
        Dictionary<string, string?> named = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in entries)
        {
            if (entry.Title is { Length: > 0 } title)
            {
                named[title] = named.ContainsKey(title) ? null : entry.Id;
            }
        }

        Dictionary<string, string> unique = new(StringComparer.Ordinal);

        foreach ((string title, string? entryId) in named)
        {
            if (entryId is { Length: > 0 })
            {
                unique[title] = entryId;
            }
        }

        return unique;
    }

    private WorkEntryRecord? Load(string workId, string domainKey, string entryId, Dictionary<string, WorkEntryRecord?> read)
    {
        if (!read.TryGetValue(entryId, out WorkEntryRecord? record))
        {
            record = _store.Read(_storage.Layout.EntryFile(workId, domainKey, entryId), WorkEntries.TypeInfo);
            read[entryId] = record;
        }

        return record;
    }

    private bool Save(string workId, string domainKey, string entryId, WorkEntryRecord record, Dictionary<string, WorkEntryRecord?> read)
    {
        read.Remove(entryId);

        try
        {
            _store.Write(_storage.Layout.EntryFile(workId, domainKey, entryId), record, WorkEntries.TypeInfo);

            return true;
        }
        catch (IOException failure)
        {
            _logger.LogWarning(failure, "反向引用没能写进去：{DomainKey} {EntryId}", domainKey, entryId);

            return false;
        }
        catch (UnauthorizedAccessException failure)
        {
            _logger.LogWarning(failure, "反向引用没有写权限：{DomainKey} {EntryId}", domainKey, entryId);

            return false;
        }
    }
}
