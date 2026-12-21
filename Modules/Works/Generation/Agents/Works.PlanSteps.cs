using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkPlanRange(int From, int To)
{
    public int Count => To - From + 1;
}

public sealed class WorkPlanSteps
{
    private static readonly string[] Rewritten =
    [
        WorkArguments.Count,
        WorkArguments.Scope,
        WorkArguments.From,
        WorkArguments.To
    ];

    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    private readonly WorkManuscript _manuscript;

    private readonly WorkInjection _injection;

    private readonly WorkSchemas _schemas;

    private readonly WorkScaleStore _scale;

    public WorkPlanSteps(
        WorkDomainRow domain,
        WorkStorage storage,
        WorkManuscript manuscript,
        WorkInjection injection,
        WorkSchemas schemas,
        WorkScaleStore scale)
    {
        _domain = domain;
        _storage = storage;
        _manuscript = manuscript;
        _injection = injection;
        _schemas = schemas;
        _scale = scale;
    }

    public static int? Whole(JsonElement arguments, string name)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number > 0
                ? number
                : null;
    }

    public static WorkPlanRange? Range(JsonElement arguments)
    {
        int? from = Whole(arguments, WorkArguments.From);
        int? to = Whole(arguments, WorkArguments.To);
        int? count = Whole(arguments, WorkArguments.Count);

        if (from is null && to is null)
        {
            return null;
        }

        int low = from ?? (count is { } before && to is { } end ? Math.Max(1, end - before + 1) : 1);
        int high = to ?? (count is { } after ? low + after - 1 : low);

        return high < low ? new WorkPlanRange(high, low) : new WorkPlanRange(low, high);
    }

    public Task<AgentPlanUnit?> NextAsync(
        string workId,
        AgentPlanStep step,
        AgentPlanTally tally,
        CancellationToken token)
    {
        return Task.Run(() => Next(workId, step, tally), token);
    }

    public AgentPlanStep Fit(string workId, AgentPlanStep step)
        => Fit(workId, step, [], 0);

    public AgentPlanStep Fit(string workId, AgentPlanStep step, IReadOnlyList<AgentPlanStep> preceding, int done)
    {
        if (!WorkFrame.Structural(_domain.Key)
            || WorkInjection.Named(step.Arguments, WorkArguments.Entry) is not null)
        {
            return step;
        }

        WorkAllocationPlan plan = _injection.Allocation(workId);

        if (!plan.IsUsable)
        {
            return step with
            {
                Arguments = WorkInjectionJson.Merge(step.Arguments,
                    new Dictionary<string, JsonElement> { [WorkArguments.Notice] = WorkPlaceholders.Word(_schemas.Notices.ScaleRequired ?? string.Empty) })
            };
        }

        int room = Room(workId, plan, WorkInjection.Named(step.Arguments, WorkArguments.Scope), preceding);
        return step with { Arguments = Capped(step.Arguments, done + room) };
    }

    private int Room(string workId, WorkAllocationPlan plan, string? pinned, IReadOnlyList<AgentPlanStep> preceding)
    {
        if (_domain.Key == WorkDomains.VolumeKey)
        {
            return WorkFrame.FreeVolumes(plan, _storage.Entries(workId, WorkDomains.VolumeKey)).Count;
        }

        WorkVacancy vacancy = _injection.Vacancy(workId, _domain.Key);
        int room = 0;

        foreach (WorkVolumePlan row in plan.Volumes)
        {
            string volumeId = WorkIdentity.Compose(WorkDomains.VolumeKey, row.Number);

            if (pinned is not null && pinned != volumeId)
            {
                continue;
            }

            if (_domain.Key == WorkDomains.ChapterKey)
            {
                room += vacancy.Unnumbered(row);
            }
            else
            {
                room += vacancy.Uncovered(volumeId);

                if (preceding.Any(step => step.DomainKey == WorkDomains.ChapterKey
                    && WorkInjection.Named(step.Arguments, WorkArguments.Entry) is null
                    && (WorkInjection.Named(step.Arguments, WorkArguments.Scope) is not { } scope || scope == volumeId)))
                {
                    room += vacancy.Unnumbered(row);
                }
            }
        }

        return room;
    }

    private static JsonElement Capped(JsonElement arguments, int count)
    {
        return WorkInjectionJson.Merge(arguments, new Dictionary<string, JsonElement>
        {
            [WorkArguments.Count] = WorkInjectionJson.Number(count),
            [WorkArguments.Notice] = WorkPlaceholders.Word(string.Empty)
        });
    }

    private static int? Count(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Count, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number >= 0
                ? number
                : null;
    }

    private AgentPlanUnit? Next(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        if (WorkInjection.Named(step.Arguments, WorkArguments.Notice) is { Length: > 0 } notice)
        {
            return AgentPlanUnit.Halted(notice);
        }

        if (_domain.HasIndex && WorkInjection.Named(step.Arguments, WorkArguments.Entry) is { } entryId)
        {
            string? scope = WorkInjection.Named(step.Arguments, WorkArguments.Scope) ?? Parent(workId, entryId);

            return tally.Rounds == 0 && tally.Done == 0 ? Unit(step.Arguments, scope, null) with { Asked = 1 } : null;
        }

        return _domain.Key switch
        {
            WorkDomains.OutlineKey => tally.Rounds == 0 && tally.Done == 0
                ? Unit(step.Arguments, null, null) with { Asked = 1 }
                : null,
            WorkDomains.VolumeKey => Volumes(workId, step, tally),
            WorkDomains.ChapterKey or WorkDomains.BlueprintKey => Slotted(workId, step, tally),
            WorkDomains.ManuscriptKey => Prose(workId, step, tally),
            WorkDomains.PolishKey => Polishing(workId, step, tally),
            _ when WorkSchemas.Batched(_domain.Key) => Counted(workId, step, tally),
            _ => Single(step, tally)
        };
    }

    private AgentPlanUnit? Counted(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        int ceiling = Math.Max(1, WorkAgentDomains.Batch(_domain.Key));

        if (_domain.Key == WorkDomains.PlotKey && _scale.Planned(workId))
        {
            WorkScaleRecord? record = _scale.Read(workId);

            if (!WorkScaleStore.CurrentPlots(record) || !WorkScaleStore.FitsPlots(record!, _scale.PlotEvents(workId), false))
            {
                return AgentPlanUnit.Halted(WorksPlanText.NoticePlotBudgetConflict);
            }

            int free = _scale.RemainingPlots(workId, WorkInjection.Named(step.Arguments, "EventType")).Sum(row => row.Value);
            int remaining = Whole(step.Arguments, WorkArguments.Count) is { } specified ? specified - tally.Done : free;

            if (remaining <= 0)
            {
                return null;
            }

            if (free == 0)
            {
                return tally.Rounds == 0 ? AgentPlanUnit.Closed(WorksPlanText.StatusPlotsFull) : null;
            }

            int plotTarget = tally.Asked > 0 ? tally.Asked : tally.Done + Math.Min(free, remaining);

            return Unit(step.Arguments, null, Math.Min(ceiling, Math.Min(free, remaining))) with { Asked = plotTarget };
        }

        if (Whole(step.Arguments, WorkArguments.Count) is { } counted)
        {
            int remaining = counted - tally.Done;

            return remaining <= 0
                ? null
                : Unit(step.Arguments, null, Math.Min(remaining, ceiling)) with { Asked = counted };
        }

        if (Wanted(workId) is { } wanted)
        {
            return Unit(step.Arguments, null, Math.Min(wanted, ceiling)) with { Asked = wanted };
        }

        if (tally.Rounds > 0 || (tally.Done > 0 && _scale.Wanted(workId, _domain.Key) > 0))
        {
            return null;
        }

        int asked = Proceeding(step) ? ceiling : 0;

        if (tally.Done <= 0)
        {
            return Unit(step.Arguments, null, null) with { Asked = asked };
        }

        int left = (tally.Asked > 0 ? tally.Asked : asked) - tally.Done;

        return left <= 0
            ? null
            : Unit(step.Arguments, null, Math.Min(left, ceiling)) with { Asked = asked };
    }

    private static AgentPlanUnit? Single(AgentPlanStep step, AgentPlanTally tally)
    {
        int asked = Whole(step.Arguments, WorkArguments.Count) ?? 1;

        return tally.Done < asked ? Unit(step.Arguments, null, null) with { Asked = asked } : null;
    }

    private int? Wanted(string workId)
    {
        if (_scale.Wanted(workId, _domain.Key) is not (> 0 and int wanted))
        {
            return null;
        }

        int built = _storage.Entries(workId, _domain.Key).Count;

        return built >= wanted ? null : wanted - built;
    }

    private AgentPlanUnit? Volumes(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        int? count = Count(step.Arguments);
        int? left = (tally.Asked > 0 ? tally.Asked : count) is { } target
            ? target - tally.Done
            : null;

        if (left is <= 0)
        {
            return null;
        }

        WorkAllocationPlan plan = _injection.Allocation(workId);

        if (!plan.IsUsable)
        {
            return Unit(step.Arguments, null, left ?? count) with { Asked = count ?? 0 };
        }

        int built = _storage.Entries(workId, WorkDomains.VolumeKey).Count;
        int free = WorkFrame.FreeVolumes(plan, _storage.Entries(workId, WorkDomains.VolumeKey)).Count;

        if (count is null && left is null && !Proceeding(step))
        {
            return Unit(step.Arguments, null, null);
        }

        int wanted = count ?? tally.Done + free;
        string full = WorkGate.Say(_schemas.Notices.VolumesFull, plan.TotalVolumes, built, free);

        if (free == 0)
        {
            return AgentPlanUnit.Closed(full) with { Asked = wanted };
        }

        int needed = left ?? wanted;
        int taken = Math.Min(Math.Min(needed, free), WorkAgentDomains.Batch(_domain.Key));

        return Unit(step.Arguments, null, taken) with
        {
            Asked = tally.Asked > 0 ? tally.Asked : wanted,
            Remark = free < needed ? full : string.Empty
        };
    }

    private AgentPlanUnit? Slotted(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        if (tally.Rounds == 0 && _injection.Unmet(_domain.Key, workId) is { Length: > 0 } unmet)
        {
            return AgentPlanUnit.Halted(unmet);
        }

        int? count = Count(step.Arguments);

        if (count is { } completed && tally.Done >= completed)
        {
            return null;
        }

        bool proceeding = Proceeding(step);
        string? pinned = WorkInjection.Named(step.Arguments, WorkArguments.Scope);
        WorkAllocationPlan plan = _injection.Allocation(workId);

        if (!plan.IsUsable || (count is null && !proceeding))
        {
            if (tally.Rounds > 0)
            {
                return null;
            }

            int? rest = count is { } whole && tally.Done > 0 ? whole - tally.Done : count;

            return rest is <= 0
                ? null
                : Unit(step.Arguments, pinned ?? First(workId), rest) with { Asked = count ?? 0 };
        }

        if (count is { } limit && tally.Done >= limit)
        {
            return null;
        }

        IReadOnlyList<(string VolumeId, int Free)> open = Open(workId, plan, pinned, tally.Spent);
        int capacity = open.Sum(slot => slot.Free);
        int asked = count ?? (tally.Asked > 0 ? tally.Asked : tally.Rounds == 0 ? capacity + tally.Done : 0);

        if (open.Count == 0)
        {
            return count is null && tally.Rounds > 0
                ? null
                : AgentPlanUnit.Closed(Full(tally.Done)) with { Asked = asked };
        }

        int remaining = count is { } wanted ? wanted - tally.Done : open[0].Free;
        int batch = Math.Max(1, Math.Min(Math.Min(remaining, open[0].Free), WorkAgentDomains.Batch(_domain.Key)));

        return Unit(step.Arguments, open[0].VolumeId, batch) with { Asked = asked };
    }

    private string Full(int done)
    {
        return WorkGate.Say(
            _domain.Key == WorkDomains.BlueprintKey ? _schemas.Notices.BlueprintsCovered : _schemas.Notices.SlotsFull,
            done);
    }

    private List<(string VolumeId, int Free)> Open(
        string workId,
        WorkAllocationPlan plan,
        string? pinned,
        IReadOnlyList<string> spent)
    {
        List<WorkIndexEntry> volumes = [.. _storage.Entries(workId, WorkDomains.VolumeKey)];

        volumes.Sort(WorkStorage.Compare);

        WorkVacancy vacancy = _injection.Vacancy(workId, _domain.Key);
        List<(string VolumeId, int Free)> open = [];

        for (int index = 0; index < volumes.Count; index++)
        {
            string id = volumes[index].Id;

            if ((pinned is not null && id != pinned) || spent.Contains(id))
            {
                continue;
            }

            int number = WorkFrame.Volume(id);

            if (plan.Volumes.FirstOrDefault(candidate => candidate.Number == number) is not { } row)
            {
                continue;
            }

            int free = _domain.Key == WorkDomains.BlueprintKey
                ? vacancy.Uncovered(id)
                : vacancy.Unnumbered(row);

            if (free > 0)
            {
                open.Add((id, free));
            }
        }

        return open;
    }

    private string? First(string workId)
    {
        List<WorkIndexEntry> volumes = [.. _storage.Entries(workId, WorkDomains.VolumeKey)];

        volumes.Sort(WorkStorage.Compare);

        return volumes.Count > 0 ? volumes[0].Id : null;
    }

    private AgentPlanUnit? Prose(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        int? count = Whole(step.Arguments, WorkArguments.Count);
        WorkPlanRange? range = Range(step.Arguments);

        if (count is null && range is null)
        {
            return tally.Rounds == 0 ? AgentPlanUnit.Halted(WorkGate.Say(_schemas.Notices.RangeMissing)) : null;
        }

        IReadOnlyList<WorkIndexEntry> chapters = Ordered(workId);
        int highest = chapters.Count == 0 ? 0 : WorkChapterNumbers.Of(chapters[^1]);

        if (range is null)
        {
            int wanted = count ?? 0;

            if (tally.Done >= wanted)
            {
                return null;
            }

            WorkIndexEntry? next = chapters.FirstOrDefault(chapter => !_manuscript.Has(workId, chapter.Id));

            return next is null
                ? AgentPlanUnit.Closed(WorkGate.Say(_schemas.Notices.OutlineEnded, highest)) with { Asked = wanted }
                : Unit(step.Arguments, next.Id, null) with { Asked = wanted };
        }

        Dictionary<int, WorkIndexEntry> byNumber = [];

        foreach (WorkIndexEntry chapter in chapters)
        {
            byNumber.TryAdd(WorkChapterNumbers.Of(chapter), chapter);
        }

        int passed = 0;
        List<int> missing = [];
        WorkIndexEntry? target = null;

        for (int number = range.From; number <= range.To; number++)
        {
            if (!byNumber.TryGetValue(number, out WorkIndexEntry? chapter))
            {
                if (number <= highest)
                {
                    missing.Add(number);
                }

                continue;
            }

            bool written = _manuscript.Has(workId, chapter.Id);

            if (written)
            {
                passed++;
            }
            else if (target is null && !tally.Spent.Contains(chapter.Id))
            {
                target = chapter;
            }
        }

        passed = tally.Rounds == 0 ? passed : 0;

        if (target is not null)
        {
            return Unit(step.Arguments, target.Id, null) with { Asked = range.Count, Passed = passed };
        }

        if (missing.Count > 0)
        {
            return AgentPlanUnit.Closed(WorkGate.Say(
                _schemas.Notices.ChapterMissing,
                WorkSlotPlan.Join(missing))) with
            {
                Asked = range.Count,
                Passed = passed
            };
        }

        if (range.To > highest)
        {
            return AgentPlanUnit.Closed(WorkGate.Say(_schemas.Notices.OutlineEnded, highest)) with
            {
                Asked = range.Count,
                Passed = passed
            };
        }

        return tally.Rounds == 0
            ? AgentPlanUnit.Closed(string.Empty) with { Asked = range.Count, Passed = passed }
            : null;
    }

    private AgentPlanUnit? Polishing(string workId, AgentPlanStep step, AgentPlanTally tally)
    {
        if (WorkInjection.Named(step.Arguments, WorkArguments.Scope) is { } pinned)
        {
            return tally.Rounds == 0 ? Unit(step.Arguments, pinned, null) with { Asked = 1 } : null;
        }

        IReadOnlyList<string> wanted = Polishable(workId, step);

        if (wanted.Count == 0)
        {
            return tally.Rounds == 0
                ? AgentPlanUnit.Halted(WorkGate.Say(_schemas.Notices.PolishRangeMissing))
                : null;
        }

        return tally.Done < wanted.Count
            ? Unit(step.Arguments, wanted[tally.Done], null) with { Asked = wanted.Count }
            : null;
    }

    private IReadOnlyList<string> Polishable(string workId, AgentPlanStep step)
    {
        WorkPlanRange? range = Range(step.Arguments);
        int? count = Whole(step.Arguments, WorkArguments.Count);

        if (range is null && count is null)
        {
            return [];
        }

        IReadOnlyList<WorkIndexEntry> chapters = Ordered(workId);
        List<string> wanted = [];

        if (range is { } asked)
        {
            foreach (WorkIndexEntry chapter in chapters)
            {
                int number = WorkChapterNumbers.Of(chapter);

                if (number >= asked.From && number <= asked.To && _manuscript.Has(workId, chapter.Id))
                {
                    wanted.Add(chapter.Id);
                }
            }

            return wanted;
        }

        foreach (WorkIndexEntry chapter in chapters)
        {
            if (wanted.Count >= count!.Value)
            {
                break;
            }

            if (_manuscript.Has(workId, chapter.Id))
            {
                wanted.Add(chapter.Id);
            }
        }

        return wanted;
    }

    private IReadOnlyList<WorkIndexEntry> Ordered(string workId)
    {
        return WorkChapterNumbers.Ordered(_storage.Entries(workId, WorkDomains.ChapterKey));
    }

    private string? Parent(string workId, string? entryId)
    {
        return entryId is null || !WorkSchemas.NeedsScope(_domain.Key)
            ? null
            : _storage.Entries(workId, _domain.Key).FirstOrDefault(entry => entry.Id == entryId)?.ParentId;
    }

    private static AgentPlanUnit Unit(JsonElement arguments, string? scopeId, int? count)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    if (!Rewritten.Contains(property.Name, StringComparer.Ordinal))
                    {
                        property.WriteTo(writer);
                    }
                }
            }

            if (scopeId is { Length: > 0 })
            {
                writer.WriteString(WorkArguments.Scope, scopeId);
            }

            if (count is { } counted)
            {
                writer.WriteNumber(WorkArguments.Count, counted);
            }

            writer.WriteEndObject();
        }

        return new AgentPlanUnit(WorkInjectionJson.Parse(buffer)) { ScopeId = scopeId };
    }

    private static bool Proceeding(AgentPlanStep step)
    {
        return step.Arguments.ValueKind == JsonValueKind.Object
            && step.Arguments.TryGetProperty(WorkArguments.Proceed, out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }
}
