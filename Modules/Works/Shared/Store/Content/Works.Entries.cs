using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkEntryRecord))]
internal sealed partial class WorkEntryJson : JsonSerializerContext
{
}

public sealed class WorkEntryRecord
{
    public Dictionary<string, JsonElement> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed record WorkEntryDraft(string EntryId, IReadOnlyDictionary<string, JsonElement> Fields)
{
    public string? Title { get; init; }

    public string? CategoryKey { get; init; }

    public IReadOnlyDictionary<string, JsonElement>? Baseline { get; init; }

    public string? ExpectedIdentity { get; init; }

    public bool Patch { get; init; }
}

public sealed class WorkEntries
{
    public const string AllocatedVolumesField = "TotalVolumeCount";

    public const string ChapterNumberField = "ChapterNumber";

    public const string BlueprintChapterField = "Chapter";

    public const string MaterialGenreField = "Genre";

    public static JsonTypeInfo<WorkEntryRecord> TypeInfo { get; } =
        JsonTypeInfoFactory.Readable<WorkEntryRecord>(WorkEntryJson.Default);

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly IManuscriptGenreLink _genreLink;

    private readonly WorkReciprocity _reciprocity;

    private readonly WorkScaleStore _scale;

    private readonly WorkPositions _positions;

    private readonly ILogger<WorkEntries> _logger;

    public WorkEntries(
        WorkStorage storage,
        IJsonStore store,
        IManuscriptGenreLink genreLink,
        WorkReciprocity reciprocity,
        WorkScaleStore scale,
        WorkPositions positions,
        ILogger<WorkEntries> logger)
    {
        _storage = storage;
        _store = store;
        _genreLink = genreLink;
        _reciprocity = reciprocity;
        _scale = scale;
        _positions = positions;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<string, JsonElement>> ReadAsync(
        string workId,
        string domainKey,
        string entryId,
        CancellationToken token = default)
    {
        return await Task.Run(() => Load(workId, domainKey, entryId), token);
    }

    public IReadOnlyDictionary<string, JsonElement> Read(string workId, string domainKey, string entryId)
    {
        return Load(workId, domainKey, entryId);
    }

    public async Task<WorkIndexEntry?> WriteAsync(
        string workId,
        string domainKey,
        string entryId,
        IReadOnlyDictionary<string, JsonElement> fields,
        string? title = null,
        string? categoryKey = null,
        CancellationToken token = default)
    {
        return await Task.Run(() => Save(workId, domainKey, entryId, fields, title, categoryKey), token);
    }

    public async Task<IReadOnlyList<WorkIndexEntry>> WriteManyAsync(
        string workId,
        string domainKey,
        IReadOnlyList<WorkEntryDraft> drafts,
        CancellationToken token = default)
    {
        return await Task.Run(() => SaveMany(workId, domainKey, drafts, token), token);
    }

    public IReadOnlyList<WorkIndexEntry> WriteMany(
        string workId,
        string domainKey,
        IReadOnlyList<WorkEntryDraft> drafts,
        CancellationToken token = default)
    {
        return SaveMany(workId, domainKey, drafts, token);
    }

    public WorkIndexEntry? Write(
        string workId,
        string domainKey,
        string entryId,
        IReadOnlyDictionary<string, JsonElement> fields,
        string? title = null,
        string? categoryKey = null)
    {
        return Save(workId, domainKey, entryId, fields, title, categoryKey);
    }

    public async Task<WorkIndexEntry?> WriteAsync(
        string workId,
        string domainKey,
        WorkEntryDraft draft,
        CancellationToken token = default)
    {
        return await Task.Run(() => Write(workId, domainKey, draft), token);
    }

    public WorkIndexEntry? Write(string workId, string domainKey, WorkEntryDraft draft)
    {
        IReadOnlyList<WorkIndexEntry> written = SaveMany(workId, domainKey, [draft], CancellationToken.None);

        return written.Count == 0 ? null : written[0];
    }

    public bool PlotAllocationMatches(string workId) => _scale.PlotAllocationMatches(workId);

    public WorkAllocationPlan Allocation(string workId) => _scale.Allocation(workId);

    public async Task<int> VolumesAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => Volumes(workId), token);
    }

    public IReadOnlyList<WorkIndexEntry> References(string workId, string domainKey, IEnumerable<string> entryIds)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            return [];
        }

        IReadOnlyList<WorkIndexEntry> known = _storage.Entries(workId, domainKey);
        List<WorkIndexEntry> found = [];

        foreach (string entryId in entryIds)
        {
            WorkIndexEntry? row = known.FirstOrDefault(entry => entry.Id == entryId);

            if (row is null)
            {
                _logger.LogWarning("引用指向的条目已经不在：{DomainKey} {EntryId}", domainKey, entryId);

                continue;
            }

            found.Add(row);
        }

        return found;
    }

    private int Volumes(string workId)
    {
        WorkIndexEntry? outline = _storage.Entries(workId, WorkDomains.OutlineKey).FirstOrDefault();

        if (outline is null)
        {
            return 0;
        }

        IReadOnlyDictionary<string, JsonElement> fields = Load(workId, WorkDomains.OutlineKey, outline.Id);

        if (!fields.TryGetValue(AllocatedVolumesField, out JsonElement value)
            || value.ValueKind != JsonValueKind.Number
            || !value.TryGetInt32(out int volumes))
        {
            return 0;
        }

        return Math.Max(0, volumes);
    }

    private IReadOnlyDictionary<string, JsonElement> Load(string workId, string domainKey, string entryId)
    {
        if (WorkDomains.Find(domainKey) is not { HasIndex: true })
        {
            _logger.LogWarning("域 {DomainKey} 没有条目文件", domainKey);

            return Empty;
        }

        WorkEntryRecord? record = _store.Read(_storage.Layout.EntryFile(workId, domainKey, entryId), TypeInfo);

        Dictionary<string, JsonElement> fields = new(record?.Fields ?? new(), StringComparer.Ordinal);

        if (domainKey == WorkDomains.OutlineKey && _scale.Allocation(workId) is { IsUsable: true } frame)
        {
            foreach ((string key, JsonElement value) in WorkFrame.Fields(frame))
            {
                fields[key] = value;
            }
        }
        else if (WorkFrame.Structural(domainKey)
            && _storage.Entries(workId, domainKey).FirstOrDefault(row => row.Id == entryId) is { } entry)
        {
            foreach ((string key, JsonElement value) in _positions.Fields(workId, domainKey, entry))
            {
                fields[key] = value;
            }
        }

        return Declared(domainKey, fields);
    }

    private WorkIndexEntry? Save(
        string workId,
        string domainKey,
        string entryId,
        IReadOnlyDictionary<string, JsonElement> fields,
        string? title,
        string? categoryKey)
    {
        return Write(
            workId,
            domainKey,
            new WorkEntryDraft(entryId, fields) { Title = title, CategoryKey = categoryKey });
    }

    private IReadOnlyList<WorkIndexEntry> SaveMany(
        string workId,
        string domainKey,
        IReadOnlyList<WorkEntryDraft> drafts,
        CancellationToken token)
    {
        WorkDomainRow? domain = WorkDomains.Find(domainKey);

        if (domain is not { HasIndex: true })
        {
            _logger.LogWarning("域 {DomainKey} 不接受条目内容", domainKey);

            return [];
        }

        if (drafts.Count == 0)
        {
            return [];
        }

        token.ThrowIfCancellationRequested();

        return _storage.TryWrite(workId, () => Commit(workId, domain, drafts), out IReadOnlyList<WorkIndexEntry> committed)
            ? committed
            : [];
    }

    private IReadOnlyList<WorkIndexEntry> Commit(
        string workId,
        WorkDomainRow domain,
        IReadOnlyList<WorkEntryDraft> drafts)
    {
        HashSet<string> known = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domain.Key))
        {
            known.Add(entry.Id);
        }

        List<WorkEntryDraft> stored = new(drafts.Count);
        List<WorkReciprocalChange> changes = new(drafts.Count);

        foreach (WorkEntryDraft draft in drafts)
        {
            if (!known.Contains(draft.EntryId))
            {
                _logger.LogWarning("索引里没有这一条，先建条目再写内容：{DomainKey} {EntryId}", domain.Key, draft.EntryId);

                continue;
            }

            if (TryStore(workId, domain.Key, draft) is { } change)
            {
                stored.Add(draft);
                changes.Add(change);
            }
        }

        if (stored.Count == 0)
        {
            return [];
        }

        IReadOnlyList<WorkIndexEntry> projected = Project(workId, domain, stored, changes);

        _reciprocity.Close(workId, domain.Key, changes);

        return projected;
    }

    private WorkReciprocalChange? TryStore(string workId, string domainKey, WorkEntryDraft draft)
    {
        WorkIndexEntry? indexed = _storage.Entries(workId, domainKey).FirstOrDefault(row => row.Id == draft.EntryId);

        if (draft.ExpectedIdentity is not null && indexed?.IdentityStamp != draft.ExpectedIdentity)
        {
            _logger.LogWarning("条目已被删除或重建，旧编辑不覆盖新条目：{DomainKey} {EntryId}", domainKey, draft.EntryId);

            return null;
        }

        if (WorkFrame.Structural(domainKey) && (indexed is null
            || !_positions.Valid(workId, domainKey, indexed)
            || (domainKey == WorkDomains.ChapterKey
                && draft.Fields.ContainsKey(ChapterNumberField)
                && Ordinal(draft.Fields) != WorkChapterNumbers.Of(indexed))
            || (domainKey == WorkDomains.BlueprintKey
                && draft.Fields.ContainsKey(BlueprintChapterField)
                && Text(draft.Fields, BlueprintChapterField) != _positions.Chapter(workId, indexed))))
        {
            _logger.LogWarning("条目的编号或所属卷与全书规模不一致，拒绝写入：{DomainKey} {EntryId}", domainKey, draft.EntryId);

            return null;
        }

        if (domainKey == WorkDomains.OutlineKey
            && draft.Fields.ContainsKey(WorkAllocationPlan.RowsField)
            && !_scale.TryAssign(workId, WorkAllocationPlan.Read(draft.Fields)))
        {
            _logger.LogWarning("大纲分配与全书规模不一致，拒绝覆盖：{WorkId}", workId);

            return null;
        }

        string path = _storage.Layout.EntryFile(workId, domainKey, draft.EntryId);

        WorkEntryRecord record = _store.Read(path, TypeInfo) ?? new WorkEntryRecord();

        string previousGenre = Text(record.Fields, MaterialGenreField);
        Dictionary<string, IReadOnlySet<string>> removed = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in draft.Fields)
        {
            if (!WorkFields.Declares(domainKey, key))
            {
                _logger.LogWarning("字段表里没有这一格，不写盘：{DomainKey} {FieldKey}", domainKey, key);

                continue;
            }

            record.Fields.TryGetValue(key, out JsonElement theirs);

            JsonElement merged = WorkMerge
                .Field(domainKey, key, value, theirs, draft.Baseline, draft.Patch)
                .Clone();

            record.Fields[key] = merged;

            if (!draft.Patch
                && WorkMerge.Removed(domainKey, key, merged, draft.Baseline) is { Count: > 0 } gone)
            {
                removed[key] = gone;
            }
        }

        if (domainKey == WorkDomains.OutlineKey)
        {
            record.Fields.Remove(WorkAllocationPlan.VolumesField);
            record.Fields.Remove(WorkAllocationPlan.ChaptersField);
            record.Fields.Remove(WorkAllocationPlan.RowsField);
        }

        if (WorkFrame.Structural(domainKey) && indexed is not null)
        {
            foreach ((string key, JsonElement value) in _positions.Fields(workId, domainKey, indexed))
            {
                record.Fields[key] = value;
            }
        }

        try
        {
            _store.Write(path, record, TypeInfo);

            LinkGenre(domainKey, record, previousGenre);

            return new WorkReciprocalChange(draft.EntryId)
            {
                Removed = removed,
                Digest = WorkDigest.Of(
                    domainKey,
                    draft.Title ?? Titled(workId, domainKey, draft.EntryId),
                    Declared(domainKey, record.Fields))
            };
        }
        catch (IOException failure)
        {
            _logger.LogWarning(failure, "条目没能写进去：{DomainKey} {EntryId}", domainKey, draft.EntryId);

            return null;
        }
        catch (UnauthorizedAccessException failure)
        {
            _logger.LogWarning(failure, "条目没有写权限：{DomainKey} {EntryId}", domainKey, draft.EntryId);

            return null;
        }
    }

    private void LinkGenre(string domainKey, WorkEntryRecord record, string previousGenre)
    {
        if (!string.Equals(domainKey, WorkDomains.MaterialKey, StringComparison.Ordinal))
        {
            return;
        }

        string genre = Text(record.Fields, MaterialGenreField);

        if (genre.Length == 0 || string.Equals(genre, previousGenre, StringComparison.Ordinal))
        {
            return;
        }

        _genreLink.Enable(genre);
    }

    private string Titled(string workId, string domainKey, string entryId)
    {
        return _storage
            .Entries(workId, domainKey)
            .FirstOrDefault(entry => entry.Id == entryId)?.Title ?? string.Empty;
    }

    private static string Text(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static int Ordinal(IReadOnlyDictionary<string, JsonElement> fields)
    {
        return fields.TryGetValue(ChapterNumberField, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : 0;
    }

    private IReadOnlyList<WorkIndexEntry> Project(
        string workId,
        WorkDomainRow domain,
        IReadOnlyList<WorkEntryDraft> drafts,
        IReadOnlyList<WorkReciprocalChange> changes)
    {
        Dictionary<string, string> digests = new(StringComparer.Ordinal);

        foreach (WorkReciprocalChange change in changes)
        {
            if (change.Digest.Length > 0)
            {
                digests[change.EntryId] = change.Digest;
            }
        }

        return _storage.Mutate(workId, domain.Key, (entries, numbering) =>
        {
            Dictionary<string, WorkIndexEntry> byId = new(entries.Count, StringComparer.Ordinal);

            for (int index = 0; index < entries.Count; index++)
            {
                byId[entries[index].Id] = entries[index];
            }

            List<WorkIndexEntry> projected = new(drafts.Count);

            for (int index = 0; index < drafts.Count; index++)
            {
                WorkEntryDraft draft = drafts[index];

                if (!byId.TryGetValue(draft.EntryId, out WorkIndexEntry? row))
                {
                    continue;
                }

                if (!draft.Patch && !string.IsNullOrWhiteSpace(draft.Title))
                {
                    row.Title = draft.Title.Trim();
                }

                if (domain.Key == WorkDomains.ChapterKey && Ordinal(draft.Fields) is > 0 and int number)
                {
                    row.Number = number;
                }

                if (domain.CategorySource == WorkCategorySource.Fixed)
                {
                    row.CategoryKey = WorkCategories.Assign(
                        domain.Key,
                        draft.CategoryKey ?? row.CategoryKey);
                }

                if (digests.TryGetValue(draft.EntryId, out string? digest)
                    && !string.Equals(row.Digest, digest, StringComparison.Ordinal))
                {
                    row.Digest = digest;
                    row.Revision = numbering.Revise();
                }

                projected.Add(row);
            }

            return (IReadOnlyList<WorkIndexEntry>)projected;
        });
    }

    private static IReadOnlyDictionary<string, JsonElement> Declared(
        string domainKey,
        Dictionary<string, JsonElement> stored)
    {
        Dictionary<string, JsonElement> kept = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in stored)
        {
            if (WorkFields.Declares(domainKey, key))
            {
                kept[key] = value;
            }
        }

        return kept;
    }

    private static IReadOnlyDictionary<string, JsonElement> Empty { get; } =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);
}
