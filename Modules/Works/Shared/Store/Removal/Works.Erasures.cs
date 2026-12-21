using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkErasureRecord))]
internal sealed partial class WorkErasureJson : JsonSerializerContext
{
}

public sealed class WorkErasureRow
{
    public string DomainKey { get; set; } = string.Empty;

    public string EntryId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public DateTimeOffset At { get; set; }
}

public sealed class WorkErasureRecord
{
    public List<WorkErasureRow> Rows { get; set; } = [];
}

public sealed class WorkErasures
{
    public const int Keep = 20;

    public const int KeepDays = 7;

    public static TimeSpan Window { get; } = TimeSpan.FromDays(KeepDays);

    private static readonly JsonTypeInfo<WorkErasureRecord> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkErasureRecord>(WorkErasureJson.Default);

    private readonly WorkLayout _layout;

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly TimeProvider _clock;

    public WorkErasures(WorkLayout layout, WorkStorage storage, IJsonStore store, TimeProvider clock)
    {
        _layout = layout;
        _storage = storage;
        _store = store;
        _clock = clock;
    }

    public IReadOnlyList<WorkErasureRow> Recent(string workId)
    {
        if (_store.Read(_layout.ErasureFile(workId), TypeInfo)?.Rows is not { Count: > 0 } rows)
        {
            return [];
        }

        DateTimeOffset since = _clock.GetUtcNow() - Window;
        List<WorkErasureRow> fresh = [];

        foreach (WorkErasureRow row in rows)
        {
            if (row.At > since)
            {
                fresh.Add(row);
            }
        }

        return fresh;
    }

    public void Note(string workId, IReadOnlyList<WorkErasureRow> erased)
    {
        if (erased.Count == 0)
        {
            return;
        }

        lock (_storage.Gate(workId))
        {
            WorkErasureRecord record = _store.Read(_layout.ErasureFile(workId), TypeInfo)
                ?? new WorkErasureRecord();

            DateTimeOffset at = _clock.GetUtcNow();

            record.Rows.RemoveAll(kept => kept.At <= at - Window);

            foreach (WorkErasureRow row in erased)
            {
                if (row.EntryId.Length == 0)
                {
                    continue;
                }

                record.Rows.RemoveAll(kept => kept.EntryId == row.EntryId);

                record.Rows.Add(new WorkErasureRow
                {
                    DomainKey = row.DomainKey,
                    EntryId = row.EntryId,
                    Title = row.Title.Length > 0 ? row.Title : row.EntryId,
                    At = at
                });
            }

            if (record.Rows.Count > Keep)
            {
                record.Rows.RemoveRange(0, record.Rows.Count - Keep);
            }

            string path = _layout.ErasureFile(workId);

            _storage.TryWrite(workId, () => _store.Write(path, record, TypeInfo));
        }
    }
}
