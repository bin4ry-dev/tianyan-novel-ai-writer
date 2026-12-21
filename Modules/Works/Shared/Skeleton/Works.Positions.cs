using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Json;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed class WorkPositions
{
    private readonly WorkStorage _storage;
    private readonly WorkScaleStore _scale;
    private readonly IJsonStore _store;
    private readonly ILogger<WorkPositions> _logger;

    public WorkPositions(WorkStorage storage, WorkScaleStore scale, IJsonStore store, ILogger<WorkPositions> logger)
    {
        _storage = storage;
        _scale = scale;
        _store = store;
        _logger = logger;
    }

    public string ScaleStamp(string workId) => _scale.Read(workId)?.Stamp ?? string.Empty;

    public WorkAllocationPlan Frame(string workId) => _scale.Allocation(workId);

    public string Stamp(string workId)
    {
        StringBuilder value = new(_scale.Read(workId)?.Stamp ?? string.Empty);

        foreach (string domain in new[] { WorkDomains.VolumeKey, WorkDomains.ChapterKey, WorkDomains.BlueprintKey })
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domain).OrderBy(row => row.Id, StringComparer.Ordinal))
            {
                value.Append('|').Append(entry.Id).Append(':').Append(entry.Number).Append(':')
                    .Append(entry.ParentId).Append(':').Append(entry.ChapterId).Append(':').Append(entry.IdentityStamp);
            }
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
    }

    public bool Matches(string workId, string? expected)
    {
        return expected is { Length: > 0 } && string.Equals(expected, Stamp(workId), StringComparison.Ordinal);
    }

    public string Chapter(string workId, WorkIndexEntry blueprint)
    {
        if (blueprint.ChapterId.Length > 0)
        {
            return blueprint.ChapterId;
        }

        WorkEntryRecord? record = _store.Read(
            _storage.Layout.EntryFile(workId, WorkDomains.BlueprintKey, blueprint.Id),
            WorkEntries.TypeInfo);

        return record is null ? string.Empty : JsonValues.Word(record.Fields, WorkEntries.BlueprintChapterField);
    }

    public IReadOnlySet<string> Covered(string workId)
    {
        return new HashSet<string>(_storage.Entries(workId, WorkDomains.BlueprintKey)
            .Select(entry => Chapter(workId, entry)).Where(id => id.Length > 0), StringComparer.Ordinal);
    }

    public bool Valid(string workId, string domainKey, WorkIndexEntry entry)
    {
        WorkAllocationPlan frame = Frame(workId);

        if (domainKey == WorkDomains.VolumeKey)
        {
            return WorkFrame.Row(frame, entry.Id) is not null;
        }

        if (WorkFrame.Row(frame, entry.ParentId) is not { } row
            || !_storage.Entries(workId, WorkDomains.VolumeKey).Any(volume => volume.Id == entry.ParentId))
        {
            return false;
        }

        if (domainKey == WorkDomains.ChapterKey)
        {
            int number = WorkChapterNumbers.Of(entry);
            return number == WorkIdentity.ChapterNumber(entry.Id)
                && WorkFrame.Contains(row, number)
                && !_storage.Entries(workId, domainKey).Any(other => other.Id != entry.Id && WorkChapterNumbers.Of(other) == number);
        }

        string id = Chapter(workId, entry);
        WorkIndexEntry? chapter = _storage.Entries(workId, WorkDomains.ChapterKey).FirstOrDefault(item => item.Id == id);

        return chapter is not null
            && chapter.ParentId == entry.ParentId
            && Valid(workId, WorkDomains.ChapterKey, chapter)
            && !_storage.Entries(workId, WorkDomains.BlueprintKey)
                .Any(other => other.Id != entry.Id && Chapter(workId, other) == id);
    }

    public Dictionary<string, JsonElement> Fields(string workId, string domainKey, WorkIndexEntry entry)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        if (domainKey == WorkDomains.ChapterKey)
        {
            fields[WorkEntries.ChapterNumberField] = JsonValues.Of(WorkChapterNumbers.Of(entry));

            if (WorkFrame.Row(Frame(workId), entry.ParentId) is { } row)
            {
                fields[WorkChapterFields.OwningPlotField] = JsonValues.Of(WorkFrame.Plot(row, WorkChapterNumbers.Of(entry)));
            }
        }
        else if (domainKey == WorkDomains.BlueprintKey)
        {
            fields[WorkEntries.BlueprintChapterField] = JsonValues.Of(Chapter(workId, entry));
        }

        return fields;
    }

    public IReadOnlyList<WorkIndexEntry> Create(
        string workId,
        string domainKey,
        string? volumeId,
        int count,
        IReadOnlyList<int>? numbers = null,
        IReadOnlyList<string>? chapters = null)
    {
        return _storage.TryWrite(
            workId,
            () => CreateCore(workId, domainKey, volumeId, count, numbers, chapters),
            out IReadOnlyList<WorkIndexEntry> created)
            ? created
            : [];
    }

    private IReadOnlyList<WorkIndexEntry> CreateCore(
        string workId,
        string domainKey,
        string? volumeId,
        int count,
        IReadOnlyList<int>? numbers,
        IReadOnlyList<string>? chapters)
    {
        WorkAllocationPlan frame = Frame(workId);
        WorkVolumePlan? row = WorkFrame.Row(frame, volumeId);

        if (!WorkFrame.Valid(frame)
            || count <= 0
            || !WorkFrame.Structural(domainKey)
            || (domainKey != WorkDomains.VolumeKey && (row is null
                || !_storage.Entries(workId, WorkDomains.VolumeKey).Any(volume => volume.Id == volumeId))))
        {
            _logger.LogWarning("作品 {WorkId} 的卷章创建缺少已确认规模或合法父卷：{DomainKey} {VolumeId}", workId, domainKey, volumeId);

            return [];
        }

        if (_storage.IsRetired(workId))
        {
            return [];
        }

        IReadOnlyList<WorkIndexEntry> allChapters = _storage.Entries(workId, WorkDomains.ChapterKey);
        Dictionary<string, WorkIndexEntry> byChapter = allChapters.ToDictionary(chapter => chapter.Id, StringComparer.Ordinal);
        HashSet<int> taken = WorkChapterNumbers.Taken(allChapters);
        IReadOnlySet<string> covered = domainKey == WorkDomains.BlueprintKey ? Covered(workId) : new HashSet<string>();
        IReadOnlyList<int> wanted = domainKey == WorkDomains.VolumeKey
            ? numbers ?? WorkFrame.FreeVolumes(frame, _storage.Entries(workId, domainKey)).Take(count).ToArray()
            : domainKey == WorkDomains.ChapterKey
                ? numbers ?? WorkChapterNumbers.Free(row!, taken).Take(count).ToArray()
                : [];
        IReadOnlyList<string> linked = domainKey == WorkDomains.BlueprintKey
            ? chapters ?? WorkChapterNumbers.Uncovered(allChapters, volumeId!, covered).Take(count).Select(chapter => chapter.Id).ToArray()
            : [];

        return _storage.Mutate(workId, domainKey, (entries, numbering) =>
        {
            HashSet<string> known = new(entries.Select(entry => entry.Id), StringComparer.Ordinal);
            List<WorkIndexEntry> added = [];

            foreach (int number in wanted.Distinct().Take(count))
            {
                if ((domainKey == WorkDomains.VolumeKey && (number <= 0 || number > frame.TotalVolumes))
                    || (domainKey == WorkDomains.ChapterKey && (!WorkFrame.Contains(row!, number) || !taken.Add(number))))
                {
                    continue;
                }

                string id = WorkIdentity.Compose(domainKey, number);

                if (!known.Add(id) || Orphaned(workId, domainKey, id))
                {
                    continue;
                }

                numbering.Reserve(domainKey, id);
                WorkIndexEntry entry = new()
                {
                    Id = id,
                    IdentityStamp = Guid.NewGuid().ToString("N"),
                    Number = number,
                    Order = domainKey == WorkDomains.ChapterKey ? number - row!.StartChapter : number - 1,
                    ParentId = domainKey == WorkDomains.ChapterKey ? volumeId : null,
                    Title = domainKey == WorkDomains.VolumeKey ? WorksText.DefaultVolumeName(number) : WorksText.DefaultChapterName(number)
                };
                entries.Add(entry);
                added.Add(entry);
            }

            foreach (string id in linked.Distinct(StringComparer.Ordinal).Take(count))
            {
                if (covered.Contains(id)
                    || !byChapter.TryGetValue(id, out WorkIndexEntry? chapter)
                    || chapter.ParentId != volumeId
                    || !Valid(workId, WorkDomains.ChapterKey, chapter))
                {
                    continue;
                }

                WorkIndexEntry blueprint = new()
                {
                    Id = numbering.Next(domainKey),
                    IdentityStamp = Guid.NewGuid().ToString("N"),
                    Number = WorkChapterNumbers.Of(chapter),
                    Order = WorkChapterNumbers.Of(chapter) - row!.StartChapter,
                    ParentId = volumeId,
                    ChapterId = id,
                    Title = chapter.Title
                };
                entries.Add(blueprint);
                added.Add(blueprint);
            }

            if (added.Count == 0)
            {
                _logger.LogWarning("作品 {WorkId} 的 {DomainKey} 没有合法空位或生成位置已被占用", workId, domainKey);
            }

            return (IReadOnlyList<WorkIndexEntry>)added;
        });
    }

    private bool Orphaned(string workId, string domainKey, string id)
    {
        string path = _storage.Layout.EntryFile(workId, domainKey, id);
        bool exists = File.Exists(path) || File.Exists(path + ".bak");

        if (domainKey == WorkDomains.ChapterKey)
        {
            string prose = _storage.Layout.ManuscriptFile(workId, id);
            exists |= File.Exists(prose) || File.Exists(prose + WorkManuscript.BackupSuffix);
        }

        if (exists)
        {
            _logger.LogWarning("作品 {WorkId} 的 {EntryId} 有索引外内容，拒绝复用编号覆盖", workId, id);
        }

        return exists;
    }
}
