using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TY.Modules.Works;

public sealed record WorkReferenceItem(string Id, string Title, string? Category);

public sealed record WorkReferenceGroup(string DomainKey, IReadOnlyList<WorkReferenceItem> Items, int Remaining)
{
    public IReadOnlyList<string> Owed { get; init; } = [];
}

public sealed partial class WorkReferences
{
    private readonly WorkStorage _storage;

    private readonly WorkEntityVectors _vectors;

    private readonly WorkEntries _entries;

    public WorkReferences(WorkStorage storage, WorkEntityVectors vectors, WorkEntries entries)
    {
        _storage = storage;
        _vectors = vectors;
        _entries = entries;
    }

    public IReadOnlyList<WorkReferenceGroup> Upstream(
        string workId,
        string domainKey,
        string query,
        float[] queryVector)
    {
        List<WorkReferenceGroup> groups = [];

        foreach (string key in WorkAgentDomains.Requires(domainKey))
        {
            if (WorkDomains.Find(key) is { HasIndex: true })
            {
                groups.Add(For(workId, key, query, queryVector));
            }
        }

        return groups;
    }

    public IReadOnlyList<WorkReferenceGroup> Upto(
        string workId,
        string domainKey,
        string chapterId,
        IReadOnlyList<WorkPackageRow> blueprints,
        string query,
        float[] queryVector)
    {
        IReadOnlyDictionary<string, (int Volume, int Order)> reading = Reading(workId);

        if (!reading.TryGetValue(chapterId, out (int Volume, int Order) now))
        {
            return Upstream(workId, domainKey, query, queryVector);
        }

        List<WorkIndexEntry> behind = Behind(workId, reading, now);
        WorkRoster roster = Roster(workId, chapterId);
        List<WorkReferenceGroup> groups = [];

        foreach (string key in WorkAgentDomains.Requires(domainKey))
        {
            if (WorkDomains.Find(key) is not { HasIndex: true })
            {
                continue;
            }

            groups.Add(key switch
            {
                WorkDomains.ChapterKey => Nearest(key, behind),
                WorkDomains.BlueprintKey => Nearest(key, Planned(workId, behind, blueprints)),
                _ when roster.Covers(key) => Staged(workId, key, roster, query, queryVector),
                _ => For(workId, key, query, queryVector)
            });
        }

        return groups;
    }

    public static JsonElement Json(IReadOnlyList<WorkReferenceGroup> groups)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach (WorkReferenceGroup group in groups)
            {
                writer.WriteStartArray(group.DomainKey);

                foreach (WorkReferenceItem item in group.Items)
                {
                    writer.WriteStartObject();
                    writer.WriteString("id", item.Id);
                    writer.WriteString("title", item.Title);

                    if (item.Category is { Length: > 0 } category)
                    {
                        writer.WriteString("category", category);
                    }

                    if (group.Owed.Contains(item.Id, StringComparer.Ordinal))
                    {
                        writer.WriteBoolean("owed", true);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private IReadOnlyDictionary<string, (int Volume, int Order)> Reading(string workId)
    {
        Dictionary<string, int> volumes = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            volumes[volume.Id] = WorkFrame.Volume(volume.Id);
        }

        Dictionary<string, (int Volume, int Order)> reading = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapter.ParentId is { Length: > 0 } parent && volumes.TryGetValue(parent, out int volume))
            {
                reading[chapter.Id] = (volume, WorkChapterNumbers.Of(chapter));
            }
        }

        return reading;
    }

    private List<WorkIndexEntry> Behind(
        string workId,
        IReadOnlyDictionary<string, (int Volume, int Order)> reading,
        (int Volume, int Order) now)
    {
        return
        [
            .. _storage.Entries(workId, WorkDomains.ChapterKey)
                .Where(chapter => reading.TryGetValue(chapter.Id, out (int Volume, int Order) at) && at.CompareTo(now) <= 0)
                .OrderBy(chapter => reading[chapter.Id])
        ];
    }

    private List<WorkIndexEntry> Planned(
        string workId,
        IReadOnlyList<WorkIndexEntry> behind,
        IReadOnlyList<WorkPackageRow> blueprints)
    {
        Dictionary<string, int> position = new(StringComparer.Ordinal);

        for (int index = 0; index < behind.Count; index++)
        {
            position[behind[index].Id] = index;
        }

        Dictionary<string, int> owners = new(StringComparer.Ordinal);

        foreach (WorkPackageRow row in blueprints)
        {
            if (row.Fields.TryGetValue(WorkEntries.BlueprintChapterField, out string? chapterId)
                && position.TryGetValue(chapterId, out int at))
            {
                owners[row.Id] = at;
            }
        }

        return
        [
            .. _storage.Entries(workId, WorkDomains.BlueprintKey)
                .Where(blueprint => owners.ContainsKey(blueprint.Id))
                .OrderBy(blueprint => owners[blueprint.Id])
        ];
    }

    private static WorkReferenceGroup Nearest(string domainKey, IReadOnlyList<WorkIndexEntry> rows)
    {
        int skipped = Math.Max(0, rows.Count - WorkLedgerThresholds.ReferenceCeiling);

        return new WorkReferenceGroup(domainKey, [.. rows.Skip(skipped).Select(Item)], skipped);
    }

    public WorkReferenceGroup Siblings(
        string workId,
        string domainKey,
        string query,
        float[] queryVector,
        string? excludeId)
    {
        return For(workId, domainKey, query, queryVector, excludeId);
    }

    public WorkReferenceGroup For(
        string workId,
        string domainKey,
        string query,
        float[] queryVector,
        string? excludeId = null)
    {
        IEnumerable<WorkIndexEntry> rows = _storage.Entries(workId, domainKey);

        if (excludeId is { Length: > 0 } self)
        {
            rows = rows.Where(entry => !string.Equals(entry.Id, self, StringComparison.Ordinal));
        }

        return Group(workId, domainKey, [.. rows], query, queryVector, excludeId);
    }

    private WorkReferenceGroup Group(
        string workId,
        string domainKey,
        IReadOnlyList<WorkIndexEntry> rows,
        string query,
        float[] queryVector,
        string? excludeId)
    {
        if (rows.Count <= WorkLedgerThresholds.ReferenceCeiling)
        {
            return new WorkReferenceGroup(domainKey, [.. rows.Select(Item)], 0);
        }

        IReadOnlyList<WorkReferenceItem> ranked = Ranked(workId, domainKey, rows, query, queryVector, excludeId);

        return new WorkReferenceGroup(domainKey, ranked, rows.Count - ranked.Count);
    }

    private IReadOnlyList<WorkReferenceItem> Ranked(
        string workId,
        string domainKey,
        IReadOnlyList<WorkIndexEntry> rows,
        string query,
        float[] queryVector,
        string? excludeId)
    {
        int ceiling = WorkLedgerThresholds.ReferenceCeiling;

        if (queryVector.Length == 0 || !WorkEntityProjection.Covers(domainKey))
        {
            return [.. Lexical(rows, query).Take(ceiling).Select(Item)];
        }

        IReadOnlyList<WorkEntityHit> hits = _vectors.Search(workId, domainKey, queryVector, ceiling, excludeId);

        if (hits.Count == 0)
        {
            return [.. Lexical(rows, query).Take(ceiling).Select(Item)];
        }

        Dictionary<string, WorkIndexEntry> byId = new(rows.Count, StringComparer.Ordinal);

        foreach (WorkIndexEntry row in rows)
        {
            byId[row.Id] = row;
        }

        List<WorkReferenceItem> picked = [];
        HashSet<string> taken = new(StringComparer.Ordinal);

        foreach (WorkEntityHit hit in hits)
        {
            if (byId.TryGetValue(hit.Entry, out WorkIndexEntry? row) && taken.Add(hit.Entry))
            {
                picked.Add(Item(row));
            }
        }

        if (picked.Count < ceiling)
        {
            foreach (WorkIndexEntry row in Lexical(rows, query))
            {
                if (picked.Count >= ceiling)
                {
                    break;
                }

                if (taken.Add(row.Id))
                {
                    picked.Add(Item(row));
                }
            }
        }

        return picked;
    }

    private static IEnumerable<WorkIndexEntry> Lexical(IReadOnlyList<WorkIndexEntry> rows, string query)
    {
        return rows
            .Select((entry, order) => (entry, order, score: Score(query, entry.Title)))
            .OrderByDescending(row => row.score)
            .ThenByDescending(row => row.order)
            .Select(row => row.entry);
    }

    private static WorkReferenceItem Item(WorkIndexEntry entry)
    {
        return new WorkReferenceItem(entry.Id, entry.Title, entry.CategoryKey);
    }

    private static int Score(string query, string title)
    {
        if (query.Length < 2 || title.Length < 2)
        {
            return 0;
        }

        HashSet<int> grams = Grams(query);
        int shared = 0;

        foreach (int gram in Grams(title))
        {
            if (grams.Contains(gram))
            {
                shared++;
            }
        }

        return shared;
    }

    private static HashSet<int> Grams(string text)
    {
        HashSet<int> grams = new(Math.Max(0, text.Length - 1));

        for (int index = 0; index + 1 < text.Length; index++)
        {
            grams.Add((text[index] << 16) | text[index + 1]);
        }

        return grams;
    }
}
