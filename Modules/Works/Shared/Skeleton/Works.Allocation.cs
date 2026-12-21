using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed record WorkPlotEvent(string Id, string EventType, string Storyline, string Stage)
{
    public IReadOnlyList<string> Prerequisites { get; init; } = [];

    public int Steps { get; init; }
}

public sealed record WorkChapterQuota(string PlotId, int Chapters);

public sealed record WorkVolumePlan(
    int Number,
    int StartChapter,
    int EndChapter,
    IReadOnlyList<string> Plots,
    IReadOnlyList<WorkChapterQuota> Quotas)
{
    public int Chapters => EndChapter - StartChapter + 1;

    public int Spare { get; init; }

    public int Settled => Quotas.Sum(quota => quota.Chapters);
}

public sealed record WorkAllocationOptions
{
    public const int DefaultChaptersPerVolume = 130;

    public const int DefaultChaptersPerWeight = 2;

    public const int DefaultStepsPerPlot = 3;

    public const int DefaultStepsCeiling = 8;

    public int ChaptersPerVolume { get; init; } = DefaultChaptersPerVolume;

    public int ChaptersPerWeight { get; init; } = DefaultChaptersPerWeight;

    public int StepsPerPlot { get; init; } = DefaultStepsPerPlot;

    public int StepsCeiling { get; init; } = DefaultStepsCeiling;

    public double SpanCeiling { get; init; } = 1.5;

    public int? AskedChapters { get; init; }

    public int? AskedVolumes { get; init; }

    public IReadOnlyDictionary<string, int> Weights { get; init; } = WorkAllocation.Weights;

    public double FirstVolumeScale { get; init; } = 0.85;

    public double LastVolumeScale { get; init; } = 0.90;

    public IReadOnlyDictionary<string, int>? StageChapters { get; init; }

    public IReadOnlyDictionary<string, double> StageShares { get; init; } = WorkAllocation.StageShares;
}

public sealed record WorkAllocationPlan(
    int TotalVolumes,
    int TotalChapters,
    IReadOnlyList<WorkVolumePlan> Volumes)
{
    public const string VolumesField = "TotalVolumeCount";

    public const string ChaptersField = "TotalChapterCount";

    public const string RowsField = "VolumeAllocation";

    public static WorkAllocationPlan None { get; } = new(0, 0, []);

    public IReadOnlyList<AgentIssue> Faults { get; init; } = [];

    public bool Blocked => Faults.Any(issue => WorkLedgerRules.Blocks(issue.RuleKey));

    public bool IsUsable => !Blocked && Volumes.Count > 0;

    public static WorkAllocationPlan Read(IReadOnlyDictionary<string, JsonElement> fields)
    {
        if (!Count(fields, VolumesField, out int volumes) || !Count(fields, ChaptersField, out int chapters))
        {
            return None;
        }

        if (!fields.TryGetValue(RowsField, out JsonElement rows) || rows.ValueKind != JsonValueKind.Array)
        {
            return None;
        }

        List<WorkVolumePlan> plans = [];

        foreach (JsonElement row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            IReadOnlyList<WorkChapterQuota> packed = Quotas(Word(row, "ChapterQuota"));

            plans.Add(new WorkVolumePlan(
                Whole(row, "Number"),
                Whole(row, "StartChapter"),
                Whole(row, "EndChapter"),
                Names(row, "Plots"),
                [.. packed.Where(quota => quota.PlotId != SpareKey)])
            {
                Spare = packed.FirstOrDefault(quota => quota.PlotId == SpareKey)?.Chapters ?? 0
            });
        }

        return plans.Count == 0 ? None : new WorkAllocationPlan(volumes, chapters, plans);
    }

    public const string SpareKey = "Transition";

    public static string Quota(IReadOnlyList<WorkChapterQuota> quotas, int spare = 0)
    {
        IEnumerable<WorkChapterQuota> rows = spare > 0
            ? [.. quotas, new WorkChapterQuota(SpareKey, spare)]
            : quotas;

        return string.Join(",", rows.Select(quota => string.Concat(quota.PlotId, ":", quota.Chapters)));
    }

    private static IReadOnlyList<WorkChapterQuota> Quotas(string packed)
    {
        List<WorkChapterQuota> quotas = [];

        foreach (string part in packed.Split(',', StringSplitOptions.RemoveEmptyEntries
            | StringSplitOptions.TrimEntries))
        {
            int mark = part.LastIndexOf(':');

            if (mark <= 0 || !int.TryParse(part[(mark + 1)..], out int chapters))
            {
                continue;
            }

            quotas.Add(new WorkChapterQuota(part[..mark], chapters));
        }

        return quotas;
    }

    private static bool Count(IReadOnlyDictionary<string, JsonElement> fields, string name, out int value)
    {
        value = 0;

        return fields.TryGetValue(name, out JsonElement element)
            && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out value)
            && value > 0;
    }

    private static int Whole(JsonElement holder, string name)
    {
        return JsonValues.Whole(holder, name);
    }

    private static string Word(JsonElement holder, string name)
    {
        return JsonValues.Word(holder, name);
    }

    private static IReadOnlyList<string> Names(JsonElement holder, string name)
    {
        if (!holder.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<string> names = [];

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text)
            {
                names.Add(text);
            }
        }

        return names;
    }
}

public static class WorkAllocation
{
    public static IReadOnlyDictionary<string, int> Weights { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        [WorkPlotFields.VolumeMain] = 0,
        [WorkPlotFields.MainPlot] = 4,
        [WorkPlotFields.SidePlot] = 2,
        [WorkPlotFields.Transition] = 1,
        [WorkPlotFields.ForeshadowSetup] = 1,
        [WorkPlotFields.ForeshadowReveal] = 2
    };

    public static IReadOnlyDictionary<string, double> StageShares { get; } =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Beginning"] = 0.12,
            ["Rising"] = 0.48,
            ["Climax"] = 0.25,
            ["Ending"] = 0.15
        };

    public static IReadOnlyList<string> Stages { get; } =
        [.. WorkCategories.Fixed(WorkDomains.PlotKey).Select(row => row.Key)];

    public static WorkAllocationPlan Append(
        WorkAllocationPlan stored,
        IReadOnlyList<WorkPlotEvent> events,
        int written,
        WorkAllocationOptions? options = null)
    {
        return Fit(stored, events, new HashSet<int>(Enumerable.Range(1, Math.Max(0, written))), options);
    }

    public static WorkAllocationPlan Fit(
        WorkAllocationPlan frame,
        IReadOnlyList<WorkPlotEvent> events,
        IReadOnlySet<int> locked,
        WorkAllocationOptions? options = null)
    {
        if (!WorkFrame.Valid(frame))
        {
            return WorkAllocationPlan.None;
        }

        if (options?.StageChapters is { Count: > 0 })
        {
            return WorkStagePlan.Fit(frame, events, locked, options);
        }

        HashSet<string> known = new(events.Select(plot => plot.Id), StringComparer.Ordinal);
        HashSet<string> assignedIds = new(frame.Volumes.SelectMany(row => row.Plots), StringComparer.Ordinal);

        if (assignedIds.Count > 0 && known.SetEquals(assignedIds))
        {
            List<AgentIssue> checkedIssues = [];

            foreach (IGrouping<string, WorkPlotEvent> stage in events.GroupBy(plot => plot.Stage))
            {
                Ordered([.. stage], checkedIssues);
            }

            checkedIssues.AddRange(OutOfOrder(events, frame.Volumes));

            return frame with { Faults = checkedIssues };
        }

        options ??= new WorkAllocationOptions();
        List<WorkVolumePlan> kept = [.. frame.Volumes.Where(row => locked.Contains(row.Number) && row.Plots.Count > 0)];
        HashSet<string> settled = new(kept.SelectMany(row => row.Plots), StringComparer.Ordinal);
        IReadOnlyList<WorkPlotEvent> loose = [.. events.Where(plot => !settled.Contains(plot.Id))];
        List<WorkVolumePlan> open = [.. frame.Volumes.Where(row => !kept.Any(old => old.Number == row.Number))];

        if (loose.Count == 0 || open.Count == 0)
        {
            return frame with
            {
                Faults = loose.Count > 0
                    ? [WorkLedgerRules.Issue(WorkLedgerRules.FrameChanged)]
                    : []
            };
        }

        WorkAllocationPlan allocated = Allocate(loose, options with
        {
            AskedChapters = open.Sum(row => row.Chapters),
            AskedVolumes = open.Count
        });
        Dictionary<string, WorkPlotEvent> byId = events.ToDictionary(plot => plot.Id, StringComparer.Ordinal);
        List<WorkVolumePlan> rows = [.. kept];

        for (int index = 0; index < open.Count; index++)
        {
            WorkVolumePlan position = open[index];
            WorkVolumePlan assigned = allocated.Volumes[index];
            (IReadOnlyList<WorkChapterQuota> quotas, int spare) = Quotas(
                [.. assigned.Plots.Select(id => byId[id])],
                position.Chapters,
                options);

            rows.Add(position with { Plots = assigned.Plots, Quotas = quotas, Spare = spare });
        }

        rows.Sort((left, right) => left.Number.CompareTo(right.Number));

        return frame with { Volumes = rows, Faults = allocated.Faults };
    }

    public static WorkAllocationOptions Framed(string? groupKey)
    {
        WorkScaleGroup group = WorkScaleTable.Groups
            .FirstOrDefault(row => string.Equals(row.Key, groupKey, StringComparison.Ordinal))
            ?? WorkScaleTable.Group(null);

        IReadOnlyDictionary<string, double> shares = WorkScaleTable.Shares(group);

        return new WorkAllocationOptions
        {
            ChaptersPerVolume = group.ChaptersPerVolume is { Recommended: > 0 } band
                ? band.Recommended
                : WorkAllocationOptions.DefaultChaptersPerVolume,
            Weights = WorkScaleTable.Weights(group),
            StageShares = shares.Count > 0 ? shares : StageShares
        };
    }

    public static WorkAllocationPlan Allocate(
        IReadOnlyList<WorkPlotEvent> events,
        WorkAllocationOptions? options = null)
    {
        options ??= new WorkAllocationOptions();

        List<AgentIssue> faults = [];

        if (events.Count == 0)
        {
            return WorkAllocationPlan.None with
            {
                Faults = [WorkLedgerRules.Issue(WorkLedgerRules.AllocationNoPlots)]
            };
        }

        foreach (WorkPlotEvent plot in events.Where(plot => !Stages.Contains(plot.Stage)))
        {
            faults.Add(WorkLedgerRules.Issue(WorkLedgerRules.AllocationUnknownStage, plot.Id));
        }

        int weight = events.Sum(plot => Weight(plot, options));
        int totalChapters = options.AskedChapters is { } askedChapters and > 0
            ? askedChapters
            : Math.Max(events.Count, weight * Math.Max(1, options.ChaptersPerWeight));
        int totalVolumes = options.AskedVolumes is { } askedVolumes and > 0
            ? askedVolumes
            : Math.Max(
                1,
                (int)Math.Ceiling((double)totalChapters / Math.Max(1, options.ChaptersPerVolume)));

        if (totalVolumes > totalChapters)
        {
            faults.Add(WorkLedgerRules.Issue(
                WorkLedgerRules.AllocationTooManyVolumes,
                Count(totalVolumes),
                Count(totalChapters)));

            totalVolumes = totalChapters;
        }

        int[] lengths = Lengths(totalVolumes, totalChapters, options);
        List<List<WorkPlotEvent>> buckets = Spread(events, totalVolumes, options, faults);

        List<WorkVolumePlan> volumes = [];
        int start = 1;

        for (int index = 0; index < totalVolumes; index++)
        {
            List<WorkPlotEvent> carried = buckets[index];
            int number = index + 1;

            if (carried.Count == 0)
            {
                faults.Add(WorkLedgerRules.Issue(WorkLedgerRules.AllocationEmptyVolume, Count(number)));
            }
            else if (!carried.Any(plot => plot.EventType == WorkPlotFields.MainPlot))
            {
                faults.Add(WorkLedgerRules.Issue(WorkLedgerRules.AllocationNoClimax, Count(number)));
            }

            int paying = carried.Count(plot => Span(plot, options) > 0);

            if (paying > lengths[index])
            {
                faults.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.AllocationTooManyPlots,
                    Count(number),
                    Count(lengths[index]),
                    Count(paying)));
            }

            (IReadOnlyList<WorkChapterQuota> quotas, int spare) = Quotas(carried, lengths[index], options);

            volumes.Add(new WorkVolumePlan(
                number,
                start,
                start + lengths[index] - 1,
                [.. carried.Select(plot => plot.Id)],
                quotas)
            {
                Spare = spare
            });

            start += lengths[index];
        }

        faults.AddRange(OutOfOrder(events, volumes));

        if (start - 1 != totalChapters)
        {
            faults.Add(WorkLedgerRules.Issue(
                WorkLedgerRules.AllocationChapterMismatch,
                Count(start - 1),
                Count(totalChapters)));
        }

        return new WorkAllocationPlan(totalVolumes, totalChapters, volumes) { Faults = faults };
    }

    public static string Count(int number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }

    public static string Percent(int part, int whole)
    {
        return whole <= 0
            ? "0%"
            : string.Concat((part * 100 / whole).ToString(CultureInfo.InvariantCulture), "%");
    }

    public static WorkPlotEvent Event(WorkIndexEntry entry, IReadOnlyDictionary<string, JsonElement> fields)
    {
        return new WorkPlotEvent(
            entry.Id,
            Text(fields, "EventType"),
            Text(fields, "Storyline"),
            entry.CategoryKey ?? string.Empty)
        {
            Prerequisites = Texts(fields, "Prerequisites"),
            Steps = Rows(fields, "Steps")
        };
    }

    private static int Rows(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? value.GetArrayLength()
            : 0;
    }

    private static string Text(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static IReadOnlyList<string> Texts(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        if (!fields.TryGetValue(key, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(text => text.Length > 0)
        ];
    }

    public static int Weight(WorkPlotEvent plot, WorkAllocationOptions options)
    {
        return options.Weights.TryGetValue(plot.EventType, out int weight) ? weight : 0;
    }

    public static int Span(WorkPlotEvent plot, WorkAllocationOptions options)
    {
        int weight = Weight(plot, options);

        if (weight <= 0)
        {
            return 0;
        }

        if (plot.Steps <= 0)
        {
            return weight * options.StepsPerPlot;
        }

        return weight * Math.Min(plot.Steps, options.StepsCeiling);
    }

    public static int[] Lengths(int volumes, int totalChapters, WorkAllocationOptions options)
    {
        double basis = (double)totalChapters / volumes;
        int[] lengths = new int[volumes];

        for (int index = 0; index < volumes; index++)
        {
            double scale = volumes == 1
                ? 1
                : index == 0
                    ? options.FirstVolumeScale
                    : index == volumes - 1
                        ? options.LastVolumeScale
                        : 1;

            lengths[index] = Math.Max(1, (int)Math.Round(basis * scale, MidpointRounding.AwayFromZero));
        }

        int[] middle = volumes > 2
            ? [.. Enumerable.Range(1, volumes - 2)]
            : [.. Enumerable.Range(0, volumes)];

        int drift = totalChapters - lengths.Sum();
        int cursor = 0;

        while (drift != 0 && middle.Length > 0)
        {
            int target = middle[cursor % middle.Length];

            if (drift > 0)
            {
                lengths[target]++;
                drift--;
            }
            else if (lengths[target] > 1)
            {
                lengths[target]--;
                drift++;
            }
            else if (middle.All(index => lengths[index] <= 1))
            {
                break;
            }

            cursor++;
        }

        return lengths;
    }

    private static int[] Volumes(int volumes, WorkAllocationOptions options)
    {
        int[] counts = new int[Stages.Count];

        for (int index = 0; index < Stages.Count; index++)
        {
            double share = options.StageShares.TryGetValue(Stages[index], out double value) ? value : 0;

            counts[index] = (int)Math.Floor(volumes * share);
        }

        int[] ranked =
        [
            .. Enumerable.Range(0, Stages.Count)
                .OrderByDescending(index => options.StageShares.TryGetValue(Stages[index], out double share) ? share : 0)
                .ThenBy(index => index)
        ];

        for (int index = 0; index < Stages.Count && counts.Sum() < volumes; index++)
        {
            if (counts[ranked[index]] == 0)
            {
                counts[ranked[index]] = 1;
            }
        }

        int cursor = 0;

        while (counts.Sum() < volumes)
        {
            counts[ranked[cursor % ranked.Length]]++;
            cursor++;
        }

        while (counts.Sum() > volumes)
        {
            int target = ranked[^(1 + (cursor % ranked.Length))];

            if (counts[target] > 0)
            {
                counts[target]--;
            }

            cursor++;
        }

        return counts;
    }

    private static List<List<WorkPlotEvent>> Spread(
        IReadOnlyList<WorkPlotEvent> events,
        int volumes,
        WorkAllocationOptions options,
        List<AgentIssue> faults)
    {
        List<List<WorkPlotEvent>> buckets = [.. Enumerable.Range(0, volumes).Select(_ => new List<WorkPlotEvent>())];

        int[] perStage = Volumes(volumes, options);
        int offset = 0;

        for (int stage = 0; stage < Stages.Count; stage++)
        {
            Place(
                [.. events.Where(plot => plot.Stage == Stages[stage])],
                buckets,
                offset,
                perStage[stage],
                faults);

            offset += perStage[stage];
        }

        Place(
            [.. events.Where(plot => !Stages.Contains(plot.Stage))],
            buckets,
            0,
            volumes,
            faults);

        foreach (List<WorkPlotEvent> bucket in buckets)
        {
            Climax(bucket, options);
        }

        return buckets;
    }

    private static void Place(
        List<WorkPlotEvent> stage,
        List<List<WorkPlotEvent>> buckets,
        int offset,
        int span,
        List<AgentIssue> faults)
    {
        List<WorkPlotEvent> ordered = Ordered(stage, faults);

        if (ordered.Count == 0)
        {
            return;
        }

        if (span == 0)
        {
            buckets[Math.Min(Math.Max(offset - 1, 0), buckets.Count - 1)].AddRange(ordered);

            return;
        }

        int[] cuts = Cuts(ordered, span);

        for (int slot = 0; slot < span; slot++)
        {
            buckets[Math.Min(offset + slot, buckets.Count - 1)]
                .AddRange(ordered.GetRange(cuts[slot], cuts[slot + 1] - cuts[slot]));
        }
    }

    private static int[] Cuts(List<WorkPlotEvent> ordered, int span)
    {
        int[] mains =
        [
            .. Enumerable.Range(0, ordered.Count)
                .Where(index => ordered[index].EventType == WorkPlotFields.MainPlot)
        ];

        int[] cuts = new int[span + 1];
        int before = 0;

        cuts[span] = ordered.Count;

        for (int slot = 1; slot < span; slot++)
        {
            int even = ((slot * ordered.Count) + span - 1) / span;

            if (mains.Length < span)
            {
                cuts[slot] = even;

                continue;
            }

            cuts[slot] = Math.Clamp(even, mains[before] + 1, mains[mains.Length - span + slot]);

            while (mains[before] < cuts[slot])
            {
                before++;
            }
        }

        return cuts;
    }

    private static void Climax(List<WorkPlotEvent> bucket, WorkAllocationOptions options)
    {
        if (bucket.Count < 2)
        {
            return;
        }

        int heaviest = 0;

        for (int index = 1; index < bucket.Count; index++)
        {
            if (Weight(bucket[index], options) > Weight(bucket[heaviest], options))
            {
                heaviest = index;
            }
        }

        WorkPlotEvent last = bucket[heaviest];

        bucket.RemoveAt(heaviest);
        bucket.Add(last);
    }

    internal static List<WorkPlotEvent> Ordered(List<WorkPlotEvent> stage, List<AgentIssue> faults)
    {
        Dictionary<string, WorkPlotEvent> byId = stage.ToDictionary(plot => plot.Id, StringComparer.Ordinal);
        List<WorkPlotEvent> ordered = [];
        HashSet<string> placed = new(StringComparer.Ordinal);
        List<WorkPlotEvent> waiting = [.. stage.OrderBy(plot => plot.Storyline, StringComparer.Ordinal)
            .ThenBy(plot => plot.Id, StringComparer.Ordinal)];

        while (waiting.Count > 0)
        {
            List<WorkPlotEvent> layer =
            [
                .. waiting.Where(plot => plot.Prerequisites
                    .Where(byId.ContainsKey)
                    .All(placed.Contains))
            ];

            if (layer.Count == 0)
            {
                faults.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.AllocationCycle,
                    string.Join("、", waiting.Select(plot => plot.Id))));

                ordered.AddRange(waiting);

                break;
            }

            foreach (WorkPlotEvent plot in Interleaved(layer))
            {
                ordered.Add(plot);
                placed.Add(plot.Id);
                waiting.Remove(plot);
            }
        }

        return ordered;
    }

    private static IEnumerable<WorkPlotEvent> Interleaved(List<WorkPlotEvent> layer)
    {
        List<List<WorkPlotEvent>> lines =
        [
            .. layer
                .GroupBy(plot => plot.Storyline, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => group.OrderBy(plot => plot.Id, StringComparer.Ordinal).ToList())
        ];

        int taken = 0;

        while (taken < layer.Count)
        {
            foreach (List<WorkPlotEvent> line in lines.Where(line => line.Count > 0))
            {
                yield return line[0];

                line.RemoveAt(0);
                taken++;
            }
        }
    }

    internal static (IReadOnlyList<WorkChapterQuota> Quotas, int Spare) Quotas(
        List<WorkPlotEvent> carried,
        int chapters,
        WorkAllocationOptions options)
    {
        List<WorkPlotEvent> paying = [.. carried.Where(plot => Span(plot, options) > 0)];

        if (paying.Count == 0)
        {
            return ([.. carried.Select(plot => new WorkChapterQuota(plot.Id, 0))], chapters);
        }

        int total = paying.Sum(plot => Span(plot, options));
        Dictionary<string, int> quotas = new(StringComparer.Ordinal);

        foreach (WorkPlotEvent plot in carried)
        {
            int span = Span(plot, options);

            if (span == 0)
            {
                quotas[plot.Id] = 0;

                continue;
            }

            int share = Math.Max(
                1,
                (int)Math.Round((double)chapters * span / total, MidpointRounding.AwayFromZero));

            quotas[plot.Id] = Math.Min(share, Ceiling(plot, options));
        }

        int[] bySpan =
        [
            .. Enumerable.Range(0, paying.Count)
                .OrderByDescending(index => Span(paying[index], options))
                .ThenBy(index => paying[index].Id, StringComparer.Ordinal)
        ];

        int drift = chapters - quotas.Values.Sum();
        int cursor = 0;

        while (drift > 0 && cursor < bySpan.Length * options.StepsCeiling)
        {
            WorkPlotEvent plot = paying[bySpan[cursor % bySpan.Length]];

            if (quotas[plot.Id] < Ceiling(plot, options))
            {
                quotas[plot.Id]++;
                drift--;
            }
            else if (paying.All(row => quotas[row.Id] >= Ceiling(row, options)))
            {
                break;
            }

            cursor++;
        }

        cursor = 0;

        while (drift < 0)
        {
            string id = paying[bySpan[^(1 + (cursor % bySpan.Length))]].Id;

            if (quotas[id] > 1)
            {
                quotas[id]--;
                drift++;
            }
            else if (paying.All(plot => quotas[plot.Id] <= 1))
            {
                break;
            }

            cursor++;
        }

        return ([.. carried.Select(plot => new WorkChapterQuota(plot.Id, quotas[plot.Id]))], Math.Max(0, drift));
    }

    private static int Ceiling(WorkPlotEvent plot, WorkAllocationOptions options)
    {
        return Math.Max(1, (int)Math.Ceiling(Span(plot, options) * options.SpanCeiling));
    }

    internal static IEnumerable<AgentIssue> OutOfOrder(
        IReadOnlyList<WorkPlotEvent> events,
        IReadOnlyList<WorkVolumePlan> volumes)
    {
        Dictionary<string, int> position = new(StringComparer.Ordinal);
        int cursor = 0;

        foreach (WorkVolumePlan volume in volumes)
        {
            foreach (string id in volume.Plots)
            {
                position[id] = cursor++;
            }
        }

        foreach (WorkPlotEvent plot in events)
        {
            foreach (string required in plot.Prerequisites)
            {
                if (!position.TryGetValue(required, out int before)
                    || !position.TryGetValue(plot.Id, out int after)
                    || before >= after)
                {
                    yield return WorkLedgerRules.Issue(
                        WorkLedgerRules.AllocationOutOfOrder,
                        plot.Id,
                        required);
                }
            }
        }
    }
}
