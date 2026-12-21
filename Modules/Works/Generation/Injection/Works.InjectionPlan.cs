using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkSlot(int Index, int ChapterNumber, string EntryId, string Title)
{
    public int VolumeNumber { get; init; }

    public string PlotId { get; init; } = string.Empty;

    public string Stage { get; init; } = string.Empty;

    public string EventType { get; init; } = string.Empty;
}

public sealed class WorkInjectionPlan
{
    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkScaleStore _scale;

    private readonly WorkPositions _positions;

    private readonly WorkManuscript _manuscript;

    private readonly ILogger<WorkInjectionPlan> _logger;

    public WorkInjectionPlan(
        WorkStorage storage,
        WorkEntries entries,
        WorkScaleStore scale,
        WorkManuscript manuscript,
        WorkPositions positions,
        ILogger<WorkInjectionPlan> logger)
    {
        _storage = storage;
        _entries = entries;
        _scale = scale;
        _manuscript = manuscript;
        _positions = positions;
        _logger = logger;
    }

    public string Stamp(string workId) => _positions.Stamp(workId);

    public int Plot(AgentDomainCall call, Dictionary<string, JsonElement> extra, int batch)
    {
        string? type = WorkInjection.Named(call.Arguments, "EventType");
        List<WorkSlot> slots = [];

        foreach (WorkScalePlotValue row in _scale.RemainingPlots(call.WorkId, type))
        {
            for (int i = 0; i < row.Value && slots.Count < batch; i++)
            {
                slots.Add(new WorkSlot(slots.Count + 1, 0, string.Empty, string.Empty) { Stage = row.Stage, EventType = row.EventType });
            }
        }

        extra[WorkArguments.FrameStamp] = WorkPlaceholders.Word(Stamp(call.WorkId));
        extra[WorkArguments.Slots] = Write(slots);

        return slots.Count;
    }

    public async ValueTask OutlineAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        CancellationToken token)
    {
        WorkAllocationPlan plan = await PlanAsync(call.WorkId, Asked(call.Arguments, call.WorkId), token);

        if (!plan.IsUsable)
        {
            _logger.LogWarning("分配结果不可用，大纲拿不到总卷总章：{WorkId}", call.WorkId);

            return;
        }

        extra[WorkArguments.Structure] = Describe(plan);
    }

    public async ValueTask<int> VolumeAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        int batch,
        bool named,
        CancellationToken token)
    {
        WorkAllocationPlan plan = await OutlinePlanAsync(call.WorkId, token);

        if (!plan.IsUsable)
        {
            _logger.LogWarning("大纲上还没有分配表，分卷不知道分几卷：{WorkId}", call.WorkId);

            return batch;
        }

        extra[WorkArguments.Structure] = Describe(plan);

        if (named)
        {
            return batch;
        }

        int[] free = [.. WorkFrame.FreeVolumes(plan, _storage.Entries(call.WorkId, WorkDomains.VolumeKey))];
        List<WorkSlot> slots = [.. free.Take(Math.Max(0, batch))
            .Select((number, index) => new WorkSlot(index + 1, 0, string.Empty, string.Empty) { VolumeNumber = number })];
        extra[WorkArguments.Slots] = Write(slots);

        return slots.Count;
    }

    public static Dictionary<int, string> Owners(WorkVolumePlan row)
    {
        Dictionary<int, string> owners = [];
        int chapter = row.StartChapter;

        foreach (WorkChapterQuota quota in row.Quotas)
        {
            for (int taken = 0; taken < quota.Chapters && chapter <= row.EndChapter; taken++)
            {
                owners[chapter] = quota.PlotId;
                chapter++;
            }
        }

        return owners;
    }

    public async ValueTask<int> ChapterAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        int batch,
        bool named,
        CancellationToken token)
    {
        WorkVolumePlan? row = await RowAsync(call, extra, token);

        if (row is null)
        {
            return 0;
        }

        if (named)
        {
            return batch;
        }

        IReadOnlyList<int> free = WorkChapterNumbers.Free(
            row,
            WorkChapterNumbers.Taken(_storage.Entries(call.WorkId, WorkDomains.ChapterKey)));
        Dictionary<int, string> owners = Owners(row);

        List<WorkSlot> wanted = [];

        foreach (int chapter in free.Take(Math.Max(0, batch)))
        {
            wanted.Add(new WorkSlot(wanted.Count + 1, chapter, string.Empty, string.Empty)
            {
                PlotId = owners.TryGetValue(chapter, out string? plot) ? plot : string.Empty
            });
        }

        if (wanted.Count == 0)
        {
            _logger.LogWarning("第 {Volume} 卷的章节已经排满，没有空位：{ScopeId}", row.Number, call.ScopeId);

            return 0;
        }

        extra[WorkArguments.Slots] = Write(wanted);

        return wanted.Count;
    }

    public async ValueTask<int> BlueprintAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        int batch,
        bool named,
        CancellationToken token)
    {
        WorkVolumePlan? row = await RowAsync(call, extra, token);

        if (row is null)
        {
            return 0;
        }

        if (named)
        {
            return batch;
        }

        HashSet<string> covered = await CoveredAsync(call.WorkId, token);
        IReadOnlyList<WorkIndexEntry> open = WorkChapterNumbers.Uncovered(
            _storage.Entries(call.WorkId, WorkDomains.ChapterKey),
            call.ScopeId ?? string.Empty,
            covered);

        List<WorkSlot> wanted = [];

        foreach (WorkIndexEntry chapter in open.Take(Math.Max(0, batch)))
        {
            wanted.Add(new WorkSlot(wanted.Count + 1, 0, chapter.Id, chapter.Title));
        }

        if (wanted.Count == 0)
        {
            _logger.LogWarning("第 {Volume} 卷没有还缺蓝图的章节：{ScopeId}", row.Number, call.ScopeId);

            return 0;
        }

        extra[WorkArguments.Slots] = Write(wanted);

        return wanted.Count;
    }

    public WorkAllocationPlan Outline(string workId)
    {
        return _scale.Allocation(workId);
    }

    public static JsonElement Describe(WorkAllocationPlan plan)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("totalVolumes", plan.TotalVolumes);
            writer.WriteNumber("totalChapters", plan.TotalChapters);
            writer.WriteStartArray("volumes");

            foreach (WorkVolumePlan row in plan.Volumes)
            {
                Row(writer, row);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return WorkInjectionJson.Parse(buffer);
    }

    public WorkVacancy Vacancy(string workId, string domainKey)
    {
        return new WorkVacancy(
            _storage.Entries(workId, WorkDomains.ChapterKey),
            domainKey == WorkDomains.BlueprintKey
                ? Covered(workId, CancellationToken.None)
                : new HashSet<string>(StringComparer.Ordinal));
    }

    private async ValueTask<HashSet<string>> CoveredAsync(string workId, CancellationToken token)
    {
        return await Task.Run(() => Covered(workId, token), token);
    }

    private HashSet<string> Covered(string workId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        return new HashSet<string>(_positions.Covered(workId), StringComparer.Ordinal);
    }

    private async ValueTask<WorkVolumePlan?> RowAsync(
        AgentDomainCall call,
        Dictionary<string, JsonElement> extra,
        CancellationToken token)
    {
        WorkAllocationPlan plan = await OutlinePlanAsync(call.WorkId, token);

        if (!plan.IsUsable)
        {
            _logger.LogWarning("大纲上还没有分配表，按卷注入无从下手：{WorkId}", call.WorkId);

            return null;
        }

        extra[WorkArguments.Structure] = Describe(plan);

        int number = Ordinal(call.WorkId, call.ScopeId);
        WorkVolumePlan? row = plan.Volumes.FirstOrDefault(candidate => candidate.Number == number);

        if (row is null)
        {
            _logger.LogWarning("分配表里没有第 {Number} 卷这一行：{ScopeId}", number, call.ScopeId);

            return null;
        }

        extra[WorkArguments.VolumeRow] = Write(row);

        return row;
    }

    private IReadOnlyList<WorkIndexEntry> Owned(string workId, string domainKey, string? scopeId)
    {
        IReadOnlyList<WorkIndexEntry> rows = _storage.Entries(workId, domainKey);
        bool scoped = !string.IsNullOrEmpty(scopeId);
        List<WorkIndexEntry> owned = [];

        for (int index = 0; index < rows.Count; index++)
        {
            if (!scoped || rows[index].ParentId == scopeId)
            {
                owned.Add(rows[index]);
            }
        }

        owned.Sort(WorkStorage.Compare);

        return owned;
    }

    private int Ordinal(string workId, string? scopeId)
    {
        if (string.IsNullOrEmpty(scopeId))
        {
            return 0;
        }

        return _storage.Entries(workId, WorkDomains.VolumeKey).Any(volume => volume.Id == scopeId)
            ? WorkFrame.Volume(scopeId)
            : 0;
    }

    public WorkAllocationOptions Asked(JsonElement arguments, string workId)
    {
        return _scale.Options(workId);
    }

    private static int? Whole(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number > 0
                ? number
                : null;
    }

    private async ValueTask<WorkAllocationPlan> PlanAsync(
        string workId,
        WorkAllocationOptions options,
        CancellationToken token)
    {
        IReadOnlyList<WorkIndexEntry> plots = _storage.Entries(workId, WorkDomains.PlotKey);

        return await Task.Run(
            () =>
            {
                List<WorkPlotEvent> events = new(plots.Count);

                for (int index = 0; index < plots.Count; index++)
                {
                    token.ThrowIfCancellationRequested();

                    WorkIndexEntry entry = plots[index];

                    IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(
                        workId,
                        WorkDomains.PlotKey,
                        entry.Id);

                    events.Add(WorkAllocation.Event(entry, fields));
                }

                WorkAllocationPlan stored = Outline(workId);

                return WorkAllocation.Fit(stored, events, _scale.Occupied(workId), options);
            },
            token);
    }

    private ValueTask<WorkAllocationPlan> OutlinePlanAsync(string workId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        return ValueTask.FromResult(_scale.Allocation(workId));
    }

    private static JsonElement Write(WorkVolumePlan row)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            Row(writer, row);
        }

        return WorkInjectionJson.Parse(buffer);
    }

    private static JsonElement Write(IReadOnlyList<WorkSlot> slots)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (WorkSlot slot in slots)
            {
                writer.WriteStartObject();
                writer.WriteNumber(WorkArguments.Index, slot.Index);

                if (slot.Stage.Length > 0)
                {
                    writer.WriteString("stage", slot.Stage);
                    writer.WriteString("eventType", slot.EventType);
                }

                if (slot.VolumeNumber > 0)
                {
                    writer.WriteNumber("volumeNumber", slot.VolumeNumber);
                }

                if (slot.ChapterNumber > 0)
                {
                    writer.WriteNumber("chapterNumber", slot.ChapterNumber);
                }

                if (slot.EntryId.Length > 0)
                {
                    writer.WriteString("chapterId", slot.EntryId);
                    writer.WriteString("chapterTitle", slot.Title);
                }

                if (slot.PlotId.Length > 0)
                {
                    writer.WriteString("plotId", slot.PlotId);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return WorkInjectionJson.Parse(buffer);
    }

    private static void Row(Utf8JsonWriter writer, WorkVolumePlan row)
    {
        writer.WriteStartObject();
        writer.WriteNumber("number", row.Number);
        writer.WriteNumber("startChapter", row.StartChapter);
        writer.WriteNumber("endChapter", row.EndChapter);
        writer.WriteNumber("chapters", row.Chapters);
        writer.WriteStartArray("plots");

        foreach (string plot in row.Plots)
        {
            writer.WriteStringValue(plot);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("quota");

        foreach (WorkChapterQuota quota in row.Quotas)
        {
            writer.WriteStartObject();
            writer.WriteString("plotId", quota.PlotId);
            writer.WriteNumber("chapters", quota.Chapters);
            writer.WriteEndObject();
        }

        if (row.Spare > 0)
        {
            writer.WriteStartObject();
            writer.WriteString("plotId", WorkAllocationPlan.SpareKey);
            writer.WriteNumber("chapters", row.Spare);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }
}
