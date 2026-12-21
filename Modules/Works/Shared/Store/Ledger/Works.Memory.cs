using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkDigestFile))]
[JsonSerializable(typeof(WorkMilestoneFile))]
[JsonSerializable(typeof(WorkArchiveFile))]
internal sealed partial class WorkMemoryJson : JsonSerializerContext
{
}

public sealed class WorkDigestRow
{
    public string Chapter { get; set; } = string.Empty;

    public string Opening { get; set; } = string.Empty;

    public List<string> Events { get; set; } = [];
}

public sealed class WorkDigestFile
{
    public List<WorkDigestRow> Chapters { get; set; } = [];
}

public sealed class WorkMilestoneFile
{
    public List<string> Notes { get; set; } = [];

    public List<string> Highlights { get; set; } = [];
}

public sealed class WorkArchiveFile
{
    public string Chapter { get; set; } = string.Empty;

    public List<string> Lines { get; set; } = [];
}

public sealed record WorkMemorySource
{
    public string Chapter { get; init; } = string.Empty;

    public string Volume { get; init; } = string.Empty;

    public string Prose { get; init; } = string.Empty;

    public IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Changes { get; init; } =
        new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Names { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

public sealed class WorkMemory
{
    private static readonly JsonTypeInfo<WorkDigestFile> DigestTypeInfo =
        JsonTypeInfoFactory.Readable<WorkDigestFile>(WorkMemoryJson.Default);

    private static readonly JsonTypeInfo<WorkMilestoneFile> MilestoneTypeInfo =
        JsonTypeInfoFactory.Readable<WorkMilestoneFile>(WorkMemoryJson.Default);

    private static readonly JsonTypeInfo<WorkArchiveFile> ArchiveTypeInfo =
        JsonTypeInfoFactory.Readable<WorkArchiveFile>(WorkMemoryJson.Default);

    private readonly WorkStorage _storage;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkManuscript _manuscript;

    private readonly IJsonStore _store;

    public WorkMemory(
        WorkStorage storage,
        WorkLedgerStore ledger,
        WorkManuscript manuscript,
        IJsonStore store)
    {
        _storage = storage;
        _ledger = ledger;
        _manuscript = manuscript;
        _store = store;
    }

    public IReadOnlyList<WorkDigestRow> Digests(string workId, string volumeId)
    {
        return _store.Read(_storage.Layout.SummaryFile(workId, volumeId), DigestTypeInfo)?.Chapters ?? [];
    }

    public WorkMilestoneFile Milestones(string workId, string volumeId)
    {
        return _store.Read(_storage.Layout.MilestoneFile(workId, volumeId), MilestoneTypeInfo)
            ?? new WorkMilestoneFile();
    }

    public WorkArchiveFile? Archived(string workId, string volumeId)
    {
        return _store.Read(_storage.Layout.ArchiveFile(workId, volumeId), ArchiveTypeInfo);
    }

    public bool Holds(string workId, string volumeId)
    {
        return Archived(workId, volumeId) is not null;
    }

    public IReadOnlyList<string> Missing(string workId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        int last = 0;

        for (int number = volumes.Count; number >= 1; number--)
        {
            if (Digests(workId, volumes[number - 1].Id).Count > 0)
            {
                last = number;

                break;
            }
        }

        List<string> missing = [];

        for (int number = 1; number < last; number++)
        {
            string volumeId = volumes[number - 1].Id;

            if (Digests(workId, volumeId).Count > 0 && !Holds(workId, volumeId))
            {
                missing.Add(volumeId);
            }
        }

        return missing;
    }

    public bool Fill(string workId, string volumeId)
    {
        return Archive(workId, volumeId, Sealing(workId, volumeId));
    }

    public IReadOnlyList<string> Absent(string workId)
    {
        List<string> absent = [];

        foreach (IGrouping<string, WorkIndexEntry> volume in _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .Where(chapter => chapter.Standing == WorkLedgerStanding.Booked)
            .Where(chapter => chapter.ParentId is { Length: > 0 })
            .GroupBy(chapter => chapter.ParentId!, StringComparer.Ordinal))
        {
            HashSet<string> told = new(
                Digests(workId, volume.Key).Select(row => row.Chapter),
                StringComparer.Ordinal);

            absent.AddRange(volume
                .Where(chapter => !told.Contains(chapter.Id))
                .Where(chapter => _manuscript.Has(workId, chapter.Id))
                .Select(chapter => chapter.Id));
        }

        absent.Sort(StringComparer.Ordinal);

        return absent;
    }

    public IReadOnlyList<string> Stray(string workId)
    {
        List<string> stray = [.. Strays(workId, Homes(workId)).Values.SelectMany(chapters => chapters)];

        stray.Sort(StringComparer.Ordinal);

        return stray;
    }

    public int Align(string workId)
    {
        Dictionary<string, string> homes = Homes(workId);
        int aligned = 0;
        int floor = int.MaxValue;

        foreach ((string volumeId, HashSet<string> chapters) in Strays(workId, homes))
        {
            int dropped = Drop(workId, volumeId, chapters);

            if (dropped == 0)
            {
                continue;
            }

            aligned += dropped;
            floor = Math.Min(floor, Ordinal(workId, volumeId));

            foreach (string chapterId in chapters)
            {
                if (homes.TryGetValue(chapterId, out string? home))
                {
                    floor = Math.Min(floor, Ordinal(workId, home));
                }
            }
        }

        aligned += Rebuild(workId, Absent(workId));

        if (floor != int.MaxValue)
        {
            Reseal(workId, floor);
        }

        return aligned;
    }

    public int Forget(string workId, int position, IReadOnlySet<string> chapterIds)
    {
        if (chapterIds.Count == 0)
        {
            return 0;
        }

        (int dropped, int floor) = Purge(workId, chapterIds);

        Reseal(workId, position > 0 ? Math.Min(position, floor) : 1);

        return dropped;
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

        (int dropped, int floor) = Purge(workId, new HashSet<string>(StringComparer.Ordinal) { chapterId });

        if (dropped > 0)
        {
            Rebuild(workId, [chapterId]);
        }

        int start = Math.Min(floor, Math.Min(Ordinal(workId, sourceVolumeId), Ordinal(workId, targetVolumeId)));

        Reseal(workId, start > 0 ? start : 1);

        return dropped > 0;
    }

    public bool Discard(string workId, string volumeId)
    {
        if (volumeId.Length == 0)
        {
            return false;
        }

        WorkMilestoneFile milestones = Milestones(workId, volumeId);
        bool held = Digests(workId, volumeId).Count > 0
            || Archived(workId, volumeId) is not null
            || milestones.Notes.Count > 0
            || milestones.Highlights.Count > 0;

        _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.SummaryFile(workId, volumeId)));
        _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.MilestoneFile(workId, volumeId)));
        _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.ArchiveFile(workId, volumeId)));

        return held;
    }

    private (int Dropped, int Floor) Purge(string workId, IReadOnlySet<string> chapterIds)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        int dropped = 0;
        int floor = int.MaxValue;

        for (int index = 0; index < volumes.Count; index++)
        {
            int removed = Drop(workId, volumes[index].Id, chapterIds);

            if (removed > 0)
            {
                dropped += removed;
                floor = Math.Min(floor, WorkFrame.Volume(volumes[index].Id));
            }
        }

        return (dropped, floor);
    }

    private void Reseal(string workId, int position)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        HashSet<string> known = new(
            _storage.Entries(workId, WorkDomains.ChapterKey).Select(entry => entry.Id),
            StringComparer.Ordinal);

        for (int index = 0; index < volumes.Count; index++)
        {
            string volumeId = volumes[index].Id;

            if (WorkFrame.Volume(volumeId) < position)
            {
                continue;
            }

            if (Archived(workId, volumeId) is not { } archive)
            {
                continue;
            }

            string chapterId = known.Contains(archive.Chapter) ? archive.Chapter : Sealing(workId, volumeId);

            if (Compose(workId, volumeId, chapterId) is not { } rebuilt)
            {
                _storage.TryWrite(workId, () => _store.Delete(_storage.Layout.ArchiveFile(workId, volumeId)));

                continue;
            }

            if (string.Equals(rebuilt.Chapter, archive.Chapter, StringComparison.Ordinal)
                && rebuilt.Lines.SequenceEqual(archive.Lines, StringComparer.Ordinal))
            {
                continue;
            }

            _storage.TryWrite(workId, () =>
                _store.Write(_storage.Layout.ArchiveFile(workId, volumeId), rebuilt, ArchiveTypeInfo));
        }
    }

    private int Rebuild(string workId, IReadOnlyList<string> chapterIds)
    {
        if (chapterIds.Count == 0)
        {
            return 0;
        }

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = _ledger.Trail(workId);
        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);
        Dictionary<string, string> homes = Homes(workId);
        int rebuilt = 0;

        foreach (string chapterId in chapterIds)
        {
            if (!homes.TryGetValue(chapterId, out string? volumeId))
            {
                continue;
            }

            Record(workId, new WorkMemorySource
            {
                Chapter = chapterId,
                Volume = volumeId,
                Prose = _manuscript.Read(workId, chapterId),
                Changes = WorkLedgerStore.Declared(trail, chapterId),
                Names = names
            });

            rebuilt++;
        }

        return rebuilt;
    }

    private Dictionary<string, HashSet<string>> Strays(string workId, IReadOnlyDictionary<string, string> homes)
    {
        Dictionary<string, HashSet<string>> stray = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry volume in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            HashSet<string> misplaced = new(
                Digests(workId, volume.Id)
                    .Select(row => row.Chapter)
                    .Where(chapter => chapter.Length > 0
                        && !(homes.TryGetValue(chapter, out string? home)
                            && string.Equals(home, volume.Id, StringComparison.Ordinal))),
                StringComparer.Ordinal);

            if (misplaced.Count > 0)
            {
                stray[volume.Id] = misplaced;
            }
        }

        return stray;
    }

    private Dictionary<string, string> Homes(string workId)
    {
        Dictionary<string, string> homes = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapter.ParentId is { Length: > 0 } parent)
            {
                homes[chapter.Id] = parent;
            }
        }

        return homes;
    }

    private string Sealing(string workId, string volumeId)
    {
        IReadOnlyList<WorkDigestRow> digests = Digests(workId, volumeId);

        return digests.Count == 0 ? string.Empty : digests[^1].Chapter;
    }

    private int Drop(string workId, string volumeId, IReadOnlySet<string> chapterIds)
    {
        string summaries = _storage.Layout.SummaryFile(workId, volumeId);
        WorkDigestFile? digests = _store.Read(summaries, DigestTypeInfo);

        if (digests is null)
        {
            return 0;
        }

        int dropped = digests.Chapters.RemoveAll(row => chapterIds.Contains(row.Chapter));

        if (dropped == 0)
        {
            return 0;
        }

        _storage.TryWrite(workId, () => _store.Write(summaries, digests, DigestTypeInfo));

        string milestones = _storage.Layout.MilestoneFile(workId, volumeId);

        if (_store.Read(milestones, MilestoneTypeInfo) is { } file)
        {
            int cleared = file.Notes.RemoveAll(note => Names(note, chapterIds));

            cleared += file.Highlights.RemoveAll(note => Names(note, chapterIds));

            if (cleared > 0)
            {
                _storage.TryWrite(workId, () => _store.Write(milestones, file, MilestoneTypeInfo));
            }
        }

        return dropped;
    }

    private static bool Names(string note, IReadOnlySet<string> chapterIds)
    {
        foreach (string chapterId in chapterIds)
        {
            if (note.StartsWith(chapterId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public void Record(string workId, WorkMemorySource source)
    {
        if (source.Volume.Length == 0 || source.Chapter.Length == 0)
        {
            return;
        }

        WorkDigestRow row = Digest(source);

        Keep(workId, source.Volume, row);
        Mark(workId, source.Volume, row, source);
    }

    public bool Archive(string workId, string volumeId, string chapterId)
    {
        if (Compose(workId, volumeId, chapterId) is not { } archive)
        {
            return false;
        }

        return _storage.TryWrite(workId, () =>
            _store.Write(_storage.Layout.ArchiveFile(workId, volumeId), archive, ArchiveTypeInfo));
    }

    private WorkArchiveFile? Compose(string workId, string volumeId, string chapterId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        int position = -1;

        for (int index = 0; index < volumes.Count; index++)
        {
            if (volumes[index].Id == volumeId)
            {
                position = index;
            }
        }

        if (volumeId.Length == 0 || position < 0)
        {
            return null;
        }

        HashSet<string> reached = new(volumes.Take(position + 1).Select(volume => volume.Id), StringComparer.Ordinal);
        HashSet<string> inside = new(StringComparer.Ordinal);
        HashSet<string> upto = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            if (chapter.ParentId is not { Length: > 0 } parent || !reached.Contains(parent))
            {
                continue;
            }

            upto.Add(chapter.Id);

            if (parent == volumeId)
            {
                inside.Add(chapter.Id);
            }
        }

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = _ledger.Trail(workId);
        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);
        WorkArchiveFile archive = new() { Chapter = chapterId };

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (!trail.TryGetValue(partition.Key, out IReadOnlyList<WorkLedgerEntry>? rows))
            {
                continue;
            }

            foreach (string line in Standing(partition, [.. rows.Where(row => upto.Contains(row.Chapter))], inside, names))
            {
                archive.Lines.Add(string.Concat("[", partition.Name, "]", line));
            }
        }

        return archive.Lines.Count == 0 ? null : archive;
    }

    private static IEnumerable<string> Standing(
        WorkLedgerRow partition,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlySet<string> inside,
        IReadOnlyDictionary<string, string> names)
    {
        if (WorkLedger.Anchor(partition.Key) is null)
        {
            if (partition.Single
                && WorkLedgerFold.Last(partition, rows) is { } last
                && inside.Contains(last.Chapter))
            {
                yield return WorkLedgerLines.Line(last, partition, names, WorkLedgerThresholds.FieldCeiling);
            }

            yield break;
        }

        foreach (WorkLedgerFolded entity in WorkLedgerFold.Of(partition, rows))
        {
            if (entity.Rows.Any(row => inside.Contains(row.Chapter)))
            {
                yield return WorkLedgerLines.Line(
                    entity.Entry,
                    partition,
                    names,
                    WorkLedgerThresholds.FieldCeiling,
                    WorkLedgerFold.Closed(partition, entity.Entry));
            }
        }
    }

    private static WorkDigestRow Digest(WorkMemorySource source)
    {
        WorkDigestRow row = new()
        {
            Chapter = source.Chapter,
            Opening = Opening(source.Prose)
        };

        int letters = row.Opening.Length;

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (!source.Changes.TryGetValue(partition.Key, out IReadOnlyList<WorkLedgerEntry>? rows)
                || rows.Count == 0)
            {
                continue;
            }

            string body = string.Join(
                "；",
                rows.Select(entry => Told(entry, partition, source.Names)).Where(text => text.Length > 0));

            if (body.Length == 0)
            {
                continue;
            }

            string moment = string.Concat("[", partition.Name, "]", body);

            if (letters + moment.Length > WorkLedgerThresholds.SummaryCeiling)
            {
                break;
            }

            row.Events.Add(moment);
            letters += moment.Length;
        }

        return row;
    }

    private void Keep(string workId, string volumeId, WorkDigestRow row)
    {
        string path = _storage.Layout.SummaryFile(workId, volumeId);
        WorkDigestFile file = _store.Read(path, DigestTypeInfo) ?? new WorkDigestFile();

        file.Chapters.RemoveAll(kept => string.Equals(kept.Chapter, row.Chapter, StringComparison.Ordinal));
        file.Chapters.Add(row);
        file.Chapters.Sort((left, right) => string.CompareOrdinal(left.Chapter, right.Chapter));

        _storage.TryWrite(workId, () => _store.Write(path, file, DigestTypeInfo));
    }

    private void Mark(string workId, string volumeId, WorkDigestRow row, WorkMemorySource source)
    {
        string path = _storage.Layout.MilestoneFile(workId, volumeId);
        WorkMilestoneFile file = _store.Read(path, MilestoneTypeInfo) ?? new WorkMilestoneFile();
        string note = Cut(Flatten(row), WorkLedgerThresholds.MilestoneNote);

        file.Notes.RemoveAll(kept => kept.StartsWith(row.Chapter, StringComparison.Ordinal));

        if (note.Length > 0)
        {
            file.Notes.Add(string.Concat(row.Chapter, " ", note));
        }

        file.Highlights.RemoveAll(kept => kept.StartsWith(row.Chapter, StringComparison.Ordinal));

        foreach (string highlight in Highlights(source))
        {
            file.Highlights.Add(string.Concat(row.Chapter, " ", highlight));
        }

        int letters = 0;

        foreach (string kept in file.Notes)
        {
            letters += kept.Length;
        }

        int dropped = 0;

        while (letters > WorkLedgerThresholds.MilestoneCeiling && file.Notes.Count - dropped > 1)
        {
            letters -= file.Notes[dropped].Length;
            dropped++;
        }

        if (dropped > 0)
        {
            file.Notes.RemoveRange(0, dropped);
        }

        _storage.TryWrite(workId, () => _store.Write(path, file, MilestoneTypeInfo));
    }

    private static IEnumerable<string> Highlights(WorkMemorySource source)
    {
        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (!source.Changes.TryGetValue(partition.Key, out IReadOnlyList<WorkLedgerEntry>? rows))
            {
                continue;
            }

            foreach (WorkLedgerEntry entry in rows)
            {
                if (WorkLedgerStore.Text(entry, WorkLedger.ImportanceField)
                    != nameof(WorkLedgerImportance.Critical))
                {
                    continue;
                }

                if (Told(entry, partition, source.Names) is { Length: > 0 } text)
                {
                    yield return string.Concat("[", partition.Name, "]", text);
                }
            }
        }
    }

    private static string Told(
        WorkLedgerEntry entry,
        WorkLedgerRow partition,
        IReadOnlyDictionary<string, string> names)
    {
        string? anchor = WorkLedger.Anchor(partition.Key);
        string entity = anchor is null ? string.Empty : WorkLedgerStore.Text(entry, anchor);
        string shown = entity.Length == 0
            ? string.Empty
            : names.TryGetValue(entity, out string? name) ? name : entity;

        string said = Say(entry, partition);

        return shown.Length == 0 ? said : string.Concat(shown, ": ", said);
    }

    private static string Say(WorkLedgerEntry entry, WorkLedgerRow partition)
    {
        string? anchor = WorkLedger.Anchor(partition.Key);

        if (WorkLedgerStore.Text(entry, WorkLedger.KeyEventField) is { Length: > 0 } told)
        {
            return told;
        }

        List<string> parts = [];

        foreach (WorkLedgerField field in partition.Fields)
        {
            if (field.Key == anchor
                || field.Key == WorkLedger.ImportanceField
                || field.Key == WorkLedger.CausedByField)
            {
                continue;
            }

            if (WorkLedgerStore.Text(entry, field.Key) is { Length: > 0 } text)
            {
                parts.Add(string.Concat(field.Key, "=", text));
            }
        }

        return string.Join(" ", parts);
    }

    private static string Flatten(WorkDigestRow row)
    {
        StringBuilder body = new();

        body.Append(row.Opening);

        foreach (string moment in row.Events)
        {
            body.Append(' ');
            body.Append(moment);
        }

        return body.ToString();
    }

    private static string Opening(string prose)
    {
        string trimmed = prose.Trim();

        if (trimmed.Length <= WorkLedgerThresholds.SummaryOpening)
        {
            return trimmed;
        }

        string head = trimmed[..WorkLedgerThresholds.SummaryOpening];
        int stop = head.LastIndexOfAny(['。', '！', '？', '”', '…', '.', '!', '?']);

        return stop > 0 ? head[..(stop + 1)] : head;
    }

    public static string Cut(string body, int ceiling)
    {
        return body.Length <= ceiling ? body : body[..ceiling];
    }

    public string Volume(string workId, int number)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);

        return volumes.FirstOrDefault(volume => WorkFrame.Volume(volume.Id) == number)?.Id ?? string.Empty;
    }

    public int Ordinal(string workId, string volumeId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);

        return volumes.Any(volume => volume.Id == volumeId) ? WorkFrame.Volume(volumeId) : 0;
    }
}
