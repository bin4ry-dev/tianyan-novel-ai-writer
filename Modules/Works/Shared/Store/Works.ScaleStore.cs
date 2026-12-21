using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkScaleRecord))]
internal sealed partial class WorkScaleRecordJson : JsonSerializerContext
{
}

public sealed class WorkScaleValue
{
    public string Key { get; set; } = string.Empty;

    public int Value { get; set; }

    public int Floor { get; set; }

    public int Ceiling { get; set; }
}

public sealed class WorkScalePlotValue
{
    public string Stage { get; set; } = string.Empty;

    public string EventType { get; set; } = string.Empty;

    public int Value { get; set; }

    public int Floor { get; set; }

    public int Ceiling { get; set; }
}

public sealed class WorkScaleRecord
{
    public string GenreKey { get; set; } = string.Empty;

    public string GroupKey { get; set; } = string.Empty;

    public int TotalChapters { get; set; }

    public int TotalVolumes { get; set; }

    public int? AskedVolumes { get; set; }

    public string Stamp { get; set; } = string.Empty;

    public List<WorkVolumePlan> Volumes { get; set; } = [];

    public int WordsPerChapter { get; set; }

    public List<WorkScaleValue> Rows { get; set; } = [];

    public List<WorkScalePlotValue> Plots { get; set; } = [];

    public int PlotsVersion { get; set; }

    public Dictionary<string, int> StageChapters { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, int>? Edits { get; set; }

    public bool Refused { get; set; }

    public bool Reminded { get; set; }

    public DateTimeOffset? At { get; set; }

    public bool IsPlanned => TotalChapters > 0 && At is not null;
}

public sealed class WorkScaleStore
{
    private static readonly JsonTypeInfo<WorkScaleRecord> TypeInfo =
        JsonTypeInfoFactory.Readable<WorkScaleRecord>(WorkScaleRecordJson.Default);

    private readonly WorkLayout _layout;

    private readonly WorkStorage _storage;

    private readonly IJsonStore _store;

    private readonly TimeProvider _clock;

    private readonly ILogger<WorkScaleStore> _logger;

    public WorkScaleStore(WorkLayout layout, WorkStorage storage, IJsonStore store, TimeProvider clock, ILogger<WorkScaleStore> logger)
    {
        _layout = layout;
        _storage = storage;
        _store = store;
        _clock = clock;
        _logger = logger;
    }

    public WorkScaleRecord? Read(string workId)
    {
        return _store.Read(_layout.ScaleFile(workId), TypeInfo);
    }

    public bool Planned(string workId)
    {
        return Read(workId) is { IsPlanned: true };
    }

    public bool Refused(string workId)
    {
        return Read(workId) is { Refused: true };
    }

    public bool Reminded(string workId)
    {
        return Read(workId) is { Reminded: true };
    }

    public int Chapters(string workId)
    {
        return Read(workId) is { IsPlanned: true } record ? record.TotalChapters : 0;
    }

    public int Volumes(string workId)
    {
        return Read(workId) is { IsPlanned: true } record ? record.TotalVolumes : 0;
    }

    public int Wanted(string workId, string domainKey)
    {
        if (Read(workId) is not { IsPlanned: true } record)
        {
            return 0;
        }

        foreach (WorkScaleValue row in record.Rows)
        {
            if (string.Equals(row.Key, domainKey, StringComparison.Ordinal))
            {
                return row.Value;
            }
        }

        return 0;
    }

    public int WantedPlots(string workId, string stage, string eventType)
    {
        if (Read(workId) is not { IsPlanned: true } record)
        {
            return 0;
        }

        foreach (WorkScalePlotValue row in record.Plots)
        {
            if (string.Equals(row.Stage, stage, StringComparison.Ordinal)
                && string.Equals(row.EventType, eventType, StringComparison.Ordinal))
            {
                return row.Value;
            }
        }

        return 0;
    }

    public IReadOnlyList<WorkPlotEvent> PlotEvents(string workId)
    {
        return [.. _storage.Entries(workId, WorkDomains.PlotKey).Select(entry => WorkAllocation.Event(entry,
            _store.Read(_layout.EntryFile(workId, WorkDomains.PlotKey, entry.Id), WorkEntries.TypeInfo)?.Fields
                ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal)))];
    }

    public static bool CurrentPlots(WorkScaleRecord? record)
    {
        if (record is not { IsPlanned: true, PlotsVersion: WorkScale.PlotsVersion }
            || record.StageChapters.Count != WorkAllocation.Stages.Count
            || WorkAllocation.Stages.Any(stage => !record.StageChapters.ContainsKey(stage))
            || record.StageChapters.Values.Any(value => value < 0)
            || record.StageChapters.Values.Sum() != record.TotalChapters
            || !WorkFrame.Valid(Frame(record)))
        {
            return false;
        }

        return record.Plots.Count > 0
            && record.Plots.All(row => row.Value >= 0
                && WorkAllocation.Stages.Contains(row.Stage)
                && (WorkScale.Paying.Contains(row.EventType) || row.EventType == WorkPlotFields.VolumeMain))
            && record.Plots.Select(row => WorkScale.Keyed(row.Stage, row.EventType)).Distinct(StringComparer.Ordinal).Count() == record.Plots.Count;
    }

    public static bool FitsPlots(WorkScaleRecord record, IReadOnlyList<WorkPlotEvent> events, bool complete)
    {
        if (!CurrentPlots(record))
        {
            return false;
        }

        Dictionary<string, int> wanted = record.Plots.ToDictionary(row => WorkScale.Keyed(row.Stage, row.EventType), row => row.Value, StringComparer.Ordinal);

        foreach (WorkPlotEvent plot in events)
        {
            string key = WorkScale.Keyed(plot.Stage, plot.EventType);

            if (!wanted.TryGetValue(key, out int left) || left <= 0)
            {
                return false;
            }

            wanted[key] = left - 1;
        }

        return !complete || wanted.Values.All(value => value == 0);
    }

    public IReadOnlyList<WorkScalePlotValue> RemainingPlots(string workId, string? type = null)
    {
        WorkScaleRecord? record = Read(workId);

        if (!CurrentPlots(record))
        {
            return [];
        }

        IReadOnlyList<WorkPlotEvent> events = PlotEvents(workId);

        if (!FitsPlots(record!, events, false))
        {
            return [];
        }

        Dictionary<string, int> built = events.GroupBy(plot => WorkScale.Keyed(plot.Stage, plot.EventType))
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);

        return [.. record!.Plots.Where(row => type is null || row.EventType == type)
            .Select(row => new WorkScalePlotValue
            {
                Stage = row.Stage,
                EventType = row.EventType,
                Value = Math.Max(0, row.Value - built.GetValueOrDefault(WorkScale.Keyed(row.Stage, row.EventType)))
            }).Where(row => row.Value > 0)];
    }

    public WorkAllocationOptions Options(string workId)
    {
        WorkScaleRecord? record = Read(workId);
        return WorkAllocation.Framed(record?.GroupKey) with
        {
            AskedChapters = record?.TotalChapters,
            AskedVolumes = record?.TotalVolumes,
            StageChapters = CurrentPlots(record) ? record!.StageChapters : null
        };
    }

    public bool PlotAllocationMatches(string workId)
    {
        WorkScaleRecord? record = Read(workId);

        if (record is not { Plots.Count: > 0 })
        {
            return true;
        }

        IReadOnlyList<WorkPlotEvent> events = PlotEvents(workId);
        WorkAllocationPlan frame = Frame(record);

        return FitsPlots(record, events, true)
            && WorkStagePlan.Preserves(frame, events, record.StageChapters, new HashSet<int>(frame.Volumes.Select(row => row.Number)))
            && frame.Volumes.Sum(row => row.Plots.Count) == events.Count;
    }

    public WorkAllocationPlan Allocation(string workId)
    {
        return Frame(Read(workId));
    }

    public static WorkAllocationPlan Frame(WorkScaleRecord? record)
    {
        WorkAllocationPlan plan = record is { IsPlanned: true }
            ? new(record.TotalVolumes, record.TotalChapters, record.Volumes)
            : WorkAllocationPlan.None;

        return WorkFrame.Valid(plan) ? plan : WorkAllocationPlan.None;
    }

    public IReadOnlySet<int> Occupied(string workId)
    {
        return new HashSet<int>(_storage.Entries(workId, WorkDomains.ChapterKey)
            .Select(chapter => WorkFrame.Volume(chapter.ParentId)).Where(number => number > 0));
    }

    public bool TrySave(string workId, string? genreKey, WorkScalePlan plan, out WorkScaleRecord? saved)
    {
        WorkScaleRecord? result = null;
        bool committed = _storage.TryWrite(workId, () =>
        {
            WorkScaleRecord previous = Read(workId) ?? new WorkScaleRecord();
            WorkAllocationPlan old = Frame(previous);
            IReadOnlySet<int> occupied = Occupied(workId);
            int locked = occupied.Count == 0 ? 0 : occupied.Max();
            WorkAllocationPlan frame = WorkFrame.Resize(old, plan.TotalChapters, plan.TotalVolumes, locked);

            if (!WorkFrame.Valid(frame)
                || !plan.IsFeasible
                || plan.AskedVolumes is <= 0
                || plan.AskedVolumes > plan.TotalChapters
                || _storage.Entries(workId, WorkDomains.VolumeKey).Any(volume => WorkFrame.Row(frame, volume.Id) is null)
                || _storage.Entries(workId, WorkDomains.ChapterKey).Any(chapter =>
                    WorkFrame.Row(frame, chapter.ParentId) is not { } row
                    || !WorkFrame.Contains(row, WorkChapterNumbers.Of(chapter))
                    || WorkChapterNumbers.Of(chapter) != WorkIdentity.ChapterNumber(chapter.Id)))
            {
                _logger.LogWarning("作品 {WorkId} 的规模变更与已有卷章冲突，未保存", workId);

                return false;
            }

            if (plan.Plots.Count > 0 && (!WorkFrame.Valid(plan.Frame)
                || !frame.Volumes.Select(row => (row.Number, row.StartChapter, row.EndChapter))
                    .SequenceEqual(plan.Frame.Volumes.Select(row => (row.Number, row.StartChapter, row.EndChapter)))))
            {
                _logger.LogWarning("作品 {WorkId} 的阶段预算与当前卷区间不一致，未保存", workId);

                return false;
            }

            WorkScaleRecord record = new()
            {
                GenreKey = genreKey ?? string.Empty,
                GroupKey = plan.GroupKey,
                TotalChapters = plan.TotalChapters,
                TotalVolumes = plan.TotalVolumes,
                AskedVolumes = plan.AskedVolumes,
                Volumes = [.. frame.Volumes],
                Stamp = Guid.NewGuid().ToString("N"),
                WordsPerChapter = plan.WordsPerChapter,
                At = _clock.GetUtcNow(),
                Edits = new Dictionary<string, int>(plan.Edits, StringComparer.Ordinal),
                Reminded = previous.Reminded,
                Rows = [.. plan.Rows.Select(row => new WorkScaleValue
                {
                    Key = row.Key,
                    Value = row.Value,
                    Floor = row.Floor,
                    Ceiling = row.Ceiling
                })],
                PlotsVersion = plan.Plots.Count > 0 ? WorkScale.PlotsVersion : 0,
                StageChapters = new Dictionary<string, int>(plan.StageChapters, StringComparer.Ordinal),
                Plots = [.. plan.Plots.Select(row => new WorkScalePlotValue
                {
                    Stage = row.Stage,
                    EventType = row.EventType,
                    Value = row.Value,
                    Floor = row.Floor,
                    Ceiling = row.Ceiling
                })]
            };

            if (record.Plots.Count > 0)
            {
                IReadOnlyList<WorkPlotEvent> events = PlotEvents(workId);
                IReadOnlySet<int> assigned = new HashSet<int>(frame.Volumes
                    .Where(row => occupied.Contains(row.Number) && row.Plots.Count > 0).Select(row => row.Number));

                if (!FitsPlots(record, events, false)
                    || (assigned.Count > 0 && !WorkStagePlan.Preserves(frame, events, record.StageChapters, assigned)))
                {
                    _logger.LogWarning("作品 {WorkId} 的剧情或已排章节与新阶段预算冲突，未保存", workId);

                    return false;
                }
            }

            if (!TryStore(workId, record))
            {
                return false;
            }

            result = record;

            return true;
        }, out bool written) && written;

        saved = result;

        return committed;
    }

    public bool TryAssign(string workId, WorkAllocationPlan plan)
    {
        return _storage.TryWrite(workId, () =>
        {
            WorkScaleRecord? record = Read(workId);
            WorkAllocationPlan frame = Frame(record);

            if (!WorkFrame.Valid(frame)
                || !WorkFrame.Valid(plan)
                || frame.TotalChapters != plan.TotalChapters
                || frame.TotalVolumes != plan.TotalVolumes)
            {
                return false;
            }

            IReadOnlySet<int> occupied = Occupied(workId);

            for (int index = 0; index < frame.Volumes.Count; index++)
            {
                WorkVolumePlan before = frame.Volumes[index];
                WorkVolumePlan after = plan.Volumes[index];

                if (before.StartChapter != after.StartChapter
                    || before.EndChapter != after.EndChapter
                    || after.Quotas.Any(quota => quota.Chapters < 0)
                    || after.Spare < 0
                    || after.Settled + after.Spare != after.Chapters
                    || (occupied.Contains(before.Number)
                        && before.Plots.Count > 0
                        && (!before.Plots.SequenceEqual(after.Plots) || !before.Quotas.SequenceEqual(after.Quotas))))
                {
                    _logger.LogWarning("作品 {WorkId} 的分配覆盖了已固定的卷章，未保存", workId);

                    return false;
                }
            }

            if (CurrentPlots(record))
            {
                IReadOnlyList<WorkPlotEvent> events = PlotEvents(workId);

                if (!FitsPlots(record!, events, true)
                    || plan.Volumes.Sum(row => row.Plots.Count) != events.Count
                    || !WorkStagePlan.Preserves(plan, events, record!.StageChapters, new HashSet<int>(plan.Volumes.Select(row => row.Number))))
                {
                    _logger.LogWarning("作品 {WorkId} 的分章不符合已确认阶段预算，拒绝保存", workId);

                    return false;
                }
            }

            if (WorkFrame.Fields(frame)[WorkAllocationPlan.RowsField].GetRawText()
                == WorkFrame.Fields(plan)[WorkAllocationPlan.RowsField].GetRawText())
            {
                return true;
            }

            record!.Volumes = [.. plan.Volumes];
            record.Stamp = Guid.NewGuid().ToString("N");

            return TryStore(workId, record);
        }, out bool saved) && saved;
    }

    private bool TryStore(string workId, WorkScaleRecord record)
    {
        try
        {
            _store.Write(_layout.ScaleFile(workId), record, TypeInfo);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "作品 {WorkId} 的规模未能保存", workId);

            return false;
        }
    }

    public void Refuse(string workId)
    {
        Mark(workId, record => record.Refused = true);
    }

    public void Remind(string workId)
    {
        Mark(workId, record => record.Reminded = true);
    }

    private void Mark(string workId, Action<WorkScaleRecord> stamp)
    {
        _storage.TryWrite(workId, () =>
        {
            WorkScaleRecord record = Read(workId) ?? new WorkScaleRecord();

            stamp(record);
            TryStore(workId, record);
        });
    }
}
