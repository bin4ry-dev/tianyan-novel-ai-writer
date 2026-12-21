using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkEntryWriter
{
    private sealed record ProducedEntry(JsonElement Item, int Index)
    {
        public string EntryId { get; set; } = string.Empty;

        public bool Existing { get; init; }

        public string? Category { get; init; }

        public WorkSlot? Slot { get; set; }
    }

    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    private readonly WorkStructure _structure;

    private readonly WorkEntries _entries;

    private readonly WorkReferenceCanon _canon;

    private readonly Func<string, string, IReadOnlyDictionary<string, JsonElement>?> _seen;

    private readonly WorkScaleStore _scale;

    private readonly ILogger _logger;

    public WorkEntryWriter(
        WorkDomainRow domain,
        WorkStorage storage,
        WorkStructure structure,
        WorkEntries entries,
        WorkReferenceCanon canon,
        Func<string, string, IReadOnlyDictionary<string, JsonElement>?> seen,
        WorkScaleStore scale,
        ILogger logger)
    {
        _domain = domain;
        _storage = storage;
        _structure = structure;
        _entries = entries;
        _canon = canon;
        _seen = seen;
        _scale = scale;
        _logger = logger;
    }

    public async ValueTask<AgentDomainCall> SaveAsync(AgentDomainCall call, CancellationToken token)
    {
        return await Task.Run(
            () => _storage.TryWrite(
                call.WorkId,
                () =>
                {
                    token.ThrowIfCancellationRequested();

                    if ((_domain.Key == WorkDomains.OutlineKey || WorkFrame.Structural(_domain.Key))
                        && !_structure.Positions.Matches(call.WorkId, WorkInjection.Named(call.Arguments, WorkArguments.FrameStamp)))
                    {
                        _logger.LogWarning("作品 {WorkId} 的规模或卷章在生成期间发生变化，拒绝旧结果：{DomainKey}", call.WorkId, _domain.Key);

                        return call with { Entries = [], Issues = [WorkLedgerRules.Issue(WorkLedgerRules.FrameChanged)] };
                    }

                    return Save(call, token);
                },
                out AgentDomainCall written)
                ? written
                : call with { Entries = [] },
            token);
    }

    private AgentDomainCall Save(AgentDomainCall call, CancellationToken token)
    {
        IReadOnlyList<JsonElement> produced =
            [.. WorkOutput.Produced(call.Generated).Where(item => Substantial(_domain.Key, item))];

        if (produced.Count == 0)
        {
            if (call.Revises)
            {
                _logger.LogInformation("域 {DomainKey} 这一次对齐与补齐没有要改的条目", _domain.Key);
            }
            else
            {
                _logger.LogWarning("域 {DomainKey} 的结果里没有实质内容可写盘的条目", _domain.Key);
            }

            return call with { Entries = [] };
        }

        IReadOnlyList<WorkSlot> slots = call.Revises ? [] : WorkInjection.Slots(call.Arguments);

        if (_domain.Key == WorkDomains.PlotKey && !AcceptPlots(call, produced, slots))
        {
            _logger.LogWarning("作品 {WorkId} 的剧情生成结果与当前额度不符，本批未保存", call.WorkId);

            return call with { Entries = [], Issues = [WorkLedgerRules.Issue(WorkLedgerRules.PlotBudgetConflict)] };
        }

        List<ProducedEntry> bound = Bind(call, produced, slots, token);
        Dictionary<int, string> byIndex = [];

        foreach (ProducedEntry entry in bound)
        {
            byIndex[entry.Index] = entry.EntryId;
        }

        JsonElement? structure = WorkInjection.Structure(call.Arguments);
        List<WorkEntryDraft> drafts = new(bound.Count);

        foreach (ProducedEntry entry in bound)
        {
            Dictionary<string, JsonElement> fields = Fields(call.WorkId, entry.Item, byIndex);

            Assign(fields, entry.Slot, structure);

            Carry(call.Arguments, fields);

            if (_domain.Key == WorkDomains.AnalysisKey
                && WorkInjection.SourceScope(call.Arguments) is { Length: > 0 } scope)
            {
                fields[WorkAnalysisFields.SourceScopeField] = WorkPlaceholders.Word(scope);
            }

            bool patch = WorkSealing.Patching(call.Arguments);

            drafts.Add(new WorkEntryDraft(entry.EntryId, fields)
            {
                Title = patch ? null : WorkOutput.Text(entry.Item, WorkArguments.Title),
                CategoryKey = patch
                    ? null
                    : _domain.Key == WorkDomains.PlotKey && entry.Slot is { Stage.Length: > 0 } plotSlot
                        ? plotSlot.Stage
                        : WorkOutput.Text(entry.Item, WorkArguments.Category),
                Baseline = !patch && entry.Existing ? _seen(call.WorkId, entry.EntryId) : null,
                Patch = patch
            });
        }

        IReadOnlyList<WorkIndexEntry> rows = _entries.WriteMany(
            call.WorkId,
            _domain.Key,
            drafts,
            token);

        List<AgentEntryRef> written = new(rows.Count);

        foreach (WorkIndexEntry row in rows)
        {
            written.Add(new AgentEntryRef(_domain.Key, row.Id, row.Title));
        }

        return call with { Entries = written };
    }

    private bool AcceptPlots(AgentDomainCall call, IReadOnlyList<JsonElement> produced, IReadOnlyList<WorkSlot> slots)
    {
        WorkScaleRecord? record = _scale.Read(call.WorkId);

        if (record is not { IsPlanned: true })
        {
            return true;
        }

        IReadOnlyList<WorkPlotEvent> existing = _scale.PlotEvents(call.WorkId);
        Dictionary<string, WorkPlotEvent> proposed = existing.ToDictionary(plot => plot.Id, StringComparer.Ordinal);
        HashSet<int> claimed = [];
        int ordinal = 0;
        bool fresh = false;

        foreach (JsonElement item in produced)
        {
            int index = WorkSlotPlan.Index(item, ++ordinal);
            string? id = WorkOutput.Text(item, WorkArguments.Entry) ?? WorkOutput.Text(call.Arguments, WorkArguments.Entry);

            if (id is not null && proposed.TryGetValue(id, out WorkPlotEvent? before))
            {
                string type = WorkOutput.Text(item, "EventType") ?? WorkOutput.Text(call.Arguments, "EventType") ?? before.EventType;
                string stage = WorkOutput.Text(item, WorkArguments.Category) ?? before.Stage;
                proposed[id] = before with { EventType = type, Stage = stage };
                continue;
            }

            if (call.Revises)
            {
                continue;
            }

            WorkSlot? slot = slots.FirstOrDefault(slot => slot.Index == index);

            if (slot is null || slot.Stage.Length == 0 || !claimed.Add(index))
            {
                return false;
            }

            proposed[$"pending:{index}"] = new WorkPlotEvent($"pending:{index}", slot.EventType, string.Empty, slot.Stage);
            fresh = true;
        }

        if (!fresh && existing.All(plot => proposed.TryGetValue(plot.Id, out WorkPlotEvent? after)
            && plot.Stage == after.Stage
            && plot.EventType == after.EventType))
        {
            return true;
        }

        if (fresh && !_structure.Positions.Matches(call.WorkId, WorkInjection.Named(call.Arguments, WorkArguments.FrameStamp)))
        {
            return false;
        }

        return WorkScaleStore.FitsPlots(record, [.. proposed.Values], false);
    }

    private List<ProducedEntry> Bind(
        AgentDomainCall call,
        IReadOnlyList<JsonElement> produced,
        IReadOnlyList<WorkSlot> slots,
        CancellationToken token)
    {
        HashSet<string> known = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(call.WorkId, _domain.Key))
        {
            known.Add(entry.Id);
        }

        List<ProducedEntry> bound = [];
        List<ProducedEntry> pending = [];
        HashSet<string> claimed = new(StringComparer.Ordinal);
        int ordinal = 0;

        foreach (JsonElement item in produced)
        {
            ordinal++;

            if (item.ValueKind != JsonValueKind.Object)
            {
                _logger.LogWarning("域 {DomainKey} 第 {Ordinal} 条不是一个对象，跳过", _domain.Key, ordinal);

                continue;
            }

            int index = WorkSlotPlan.Index(item, ordinal);

            string? asked = WorkOutput.Text(item, WorkArguments.Entry)
                ?? WorkOutput.Text(call.Arguments, WorkArguments.Entry);

            if (asked is not null && known.Contains(asked))
            {
                if (call.Revises && !claimed.Add(asked))
                {
                    _logger.LogWarning("同一条在这次对齐里被交了两次，只取第一次：{DomainKey} {EntryId}", _domain.Key, asked);

                    continue;
                }

                bound.Add(new ProducedEntry(item, index) { EntryId = asked, Existing = true });

                continue;
            }

            if (call.Revises)
            {
                _logger.LogWarning(
                    "对齐与补齐只改已有的条目，这一条没对上现有标识，丢弃不新建：{DomainKey} {EntryId}",
                    _domain.Key,
                    asked ?? string.Empty);

                continue;
            }

            if (asked is not null)
            {
                _logger.LogWarning("要改的条目不在，改成新建一条：{DomainKey} {EntryId}", _domain.Key, asked);
            }

            ProducedEntry waiting = new(item, index) { Category = WorkOutput.Text(item, WorkArguments.Category) };

            bound.Add(waiting);
            pending.Add(waiting);
        }

        if (slots.Count > 0 && pending.Count > 0)
        {
            Slot(pending, bound, slots);
        }

        int room = Room(call);

        if (room > 0 && pending.Count > room)
        {
            _logger.LogWarning(
                "域 {DomainKey} 这一次要新建 {Asked} 条，模型交了 {Produced} 条，多出来的 {Extra} 条不落盘",
                _domain.Key,
                room,
                pending.Count,
                pending.Count - room);

            HashSet<ProducedEntry> dropped = new(pending.Skip(room), ReferenceEqualityComparer.Instance);

            bound.RemoveAll(dropped.Contains);
            pending.RemoveRange(room, pending.Count - room);
        }

        if (pending.Count > 0)
        {
            Create(call, pending, token);
        }

        bound.RemoveAll(entry => entry.EntryId.Length == 0);

        return bound;
    }

    private void Slot(List<ProducedEntry> pending, List<ProducedEntry> bound, IReadOnlyList<WorkSlot> slots)
    {
        WorkSlotPlan plan = WorkSlotPlan.Of([.. pending.Select(entry => entry.Index)], slots);

        foreach (ProducedEntry entry in pending)
        {
            entry.Slot = plan.Bound.GetValueOrDefault(entry.Index);
        }

        if (plan.Clean)
        {
            return;
        }

        _logger.LogWarning(
            "域 {DomainKey} 有几条对不上系统给的位置，不落盘：重复的序号 {Repeated}，不在位置里的序号 {Unknown}",
            _domain.Key,
            WorkSlotPlan.Join(plan.Repeated),
            WorkSlotPlan.Join(plan.Unknown));

        HashSet<ProducedEntry> stray = new(pending.Where(entry => entry.Slot is null), ReferenceEqualityComparer.Instance);

        bound.RemoveAll(stray.Contains);
        pending.RemoveAll(stray.Contains);
    }

    private void Create(AgentDomainCall call, List<ProducedEntry> pending, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        if (WorkFrame.Structural(_domain.Key))
        {
            if (pending.Any(entry => entry.Slot is null))
            {
                _logger.LogWarning("卷章蓝图生成结果没有系统位置，不创建：{DomainKey}", _domain.Key);

                return;
            }

            IReadOnlyList<WorkIndexEntry> created = _structure.Positions.Create(
                call.WorkId,
                _domain.Key,
                call.ScopeId,
                pending.Count,
                _domain.Key == WorkDomains.VolumeKey
                    ? [.. pending.Select(entry => entry.Slot!.VolumeNumber)]
                    : [.. pending.Select(entry => entry.Slot!.ChapterNumber)],
                [.. pending.Select(entry => entry.Slot!.EntryId)]);

            foreach (ProducedEntry entry in pending)
            {
                entry.EntryId = created.FirstOrDefault(row => _domain.Key switch
                {
                    WorkDomains.VolumeKey => WorkFrame.Volume(row.Id) == entry.Slot!.VolumeNumber,
                    WorkDomains.ChapterKey => WorkChapterNumbers.Of(row) == entry.Slot!.ChapterNumber,
                    _ => row.ChapterId == entry.Slot!.EntryId
                })?.Id ?? string.Empty;
            }

            return;
        }

        IReadOnlyList<WorkIndexEntry> rows = _structure.CreateMany(
            call.WorkId,
            _domain.Key,
            _domain.ParentKey is null ? null : call.ScopeId,
            [.. pending.Select(entry => _domain.Key == WorkDomains.PlotKey && entry.Slot is { Stage.Length: > 0 } plotSlot
                ? plotSlot.Stage
                : entry.Category)]);

        for (int index = 0; index < pending.Count && index < rows.Count; index++)
        {
            pending[index].EntryId = rows[index].Id;
        }
    }

    private static int Room(AgentDomainCall call)
    {
        return !call.Revises && call.Arguments.ValueKind == JsonValueKind.Object
            ? WorkOutput.Whole(call.Arguments, WorkArguments.Batch)
            : 0;
    }

    private void Carry(JsonElement arguments, Dictionary<string, JsonElement> fields)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        foreach (WorkFieldRow row in WorkFields.Filled(_domain.Key, WorkFieldFill.Input))
        {
            if (fields.ContainsKey(row.Key))
            {
                continue;
            }

            if (arguments.TryGetProperty(row.Key, out JsonElement value) && !WorkOutput.Blank(value))
            {
                fields[row.Key] = value.Clone();
            }
        }
    }

    public static bool Substantial(string domainKey, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        foreach (JsonProperty property in item.EnumerateObject())
        {
            if (property.NameEquals(WorkArguments.Category)
                || property.NameEquals(WorkArguments.Entry)
                || property.NameEquals(WorkArguments.Index))
            {
                continue;
            }

            if (WorkFields.Find(domainKey, property.Name) is { Fill: WorkFieldFill.Input or WorkFieldFill.System })
            {
                continue;
            }

            if (!WorkOutput.Blank(property.Value))
            {
                return true;
            }
        }

        return false;
    }

    private Dictionary<string, JsonElement> Fields(
        string workId,
        JsonElement item,
        IReadOnlyDictionary<int, string> byIndex)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach (JsonProperty property in item.EnumerateObject())
        {
            if (property.NameEquals(WorkArguments.Title)
                || property.NameEquals(WorkArguments.Category)
                || property.NameEquals(WorkArguments.Index)
                || property.NameEquals(WorkArguments.Entry))
            {
                continue;
            }

            WorkFieldRow? row = WorkFields.Find(_domain.Key, property.Name);

            if (row is null)
            {
                fields[property.Name] = property.Value;

                continue;
            }

            if (row.Fill == WorkFieldFill.System)
            {
                continue;
            }

            fields[property.Name] = _canon.Normalize(
                workId,
                row,
                WorkPlaceholders.Resolve(_domain.Key, row, property.Value, byIndex));
        }

        return fields;
    }

    private void Assign(
        Dictionary<string, JsonElement> fields,
        WorkSlot? slot,
        JsonElement? structure)
    {
        if (structure is { } plan && _domain.Key == WorkDomains.OutlineKey)
        {
            foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(plan))
            {
                fields[key] = value;
            }
        }

        if (slot is null)
        {
            return;
        }

        if (_domain.Key == WorkDomains.PlotKey && slot.EventType.Length > 0)
        {
            fields["EventType"] = WorkPlaceholders.Word(slot.EventType);
        }

        if (_domain.Key == WorkDomains.ChapterKey && slot.ChapterNumber > 0)
        {
            fields[WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(slot.ChapterNumber);
        }

        if (_domain.Key == WorkDomains.ChapterKey && slot.PlotId.Length > 0)
        {
            fields[WorkChapterFields.OwningPlotField] = WorkPlaceholders.Word(slot.PlotId);
        }

        if (_domain.Key == WorkDomains.BlueprintKey && slot.EntryId.Length > 0)
        {
            fields[WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(slot.EntryId);
        }
    }
}
