using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public sealed record WorkStageSlice(string Stage, int Volume, int StartChapter, int EndChapter)
{
    public int Chapters => EndChapter - StartChapter + 1;
}

public static class WorkStagePlan
{
    public static int[] Divide(int total, IReadOnlyList<int> weights, IReadOnlyList<int>? floors = null, IReadOnlyList<int>? ceilings = null)
    {
        int[] low = [.. Enumerable.Range(0, weights.Count).Select(i => floors?[i] ?? 0)];
        int[] high = [.. Enumerable.Range(0, weights.Count).Select(i => ceilings?[i] ?? total)];
        long sum = weights.Sum(value => (long)Math.Max(0, value));

        if (total < 0
            || low.Sum(value => (long)value) > total
            || high.Sum(value => (long)value) < total
            || low.Where((value, i) => value < 0 || value > high[i]).Any())
        {
            throw new ArgumentOutOfRangeException(nameof(total), "分配总数超出可分配范围");
        }

        double[] targets = [.. weights.Select(value => sum > 0 ? (double)total * Math.Max(0, value) / sum : 0)];
        int[] result = [.. targets.Select((value, i) => Math.Clamp((int)Math.Floor(value), low[i], high[i]))];
        int drift = total - result.Sum();

        while (drift != 0)
        {
            bool adding = drift > 0;
            int chosen = Enumerable.Range(0, result.Length)
                .Where(i => adding ? result[i] < high[i] : result[i] > low[i])
                .OrderByDescending(i => adding ? targets[i] - result[i] : result[i] - targets[i])
                .ThenByDescending(i => weights[i])
                .ThenBy(i => i)
                .First();
            result[chosen] += adding ? 1 : -1;
            drift += adding ? -1 : 1;
        }

        return result;
    }

    public static Dictionary<string, int> Chapters(int total, IReadOnlyDictionary<string, double> shares)
    {
        int[] parts = Divide(total, [.. WorkAllocation.Stages.Select(stage =>
            (int)Math.Round(shares.GetValueOrDefault(stage) * 10000, MidpointRounding.AwayFromZero))]);
        return WorkAllocation.Stages.Select((stage, i) => (stage, i))
            .ToDictionary(pair => pair.stage, pair => parts[pair.i], StringComparer.Ordinal);
    }

    public static IReadOnlyList<WorkStageSlice> Slices(WorkAllocationPlan frame, IReadOnlyDictionary<string, int> chapters)
    {
        List<WorkStageSlice> slices = [];
        int start = 1;

        foreach (string stage in WorkAllocation.Stages)
        {
            int count = chapters.GetValueOrDefault(stage);
            int end = start + count - 1;

            if (count > 0)
            {
                foreach (WorkVolumePlan volume in frame.Volumes)
                {
                    int first = Math.Max(start, volume.StartChapter);
                    int last = Math.Min(end, volume.EndChapter);

                    if (first <= last)
                    {
                        slices.Add(new WorkStageSlice(stage, volume.Number, first, last));
                    }
                }
            }

            start = end + 1;
        }

        return slices;
    }

    public static Dictionary<string, int> Volumes(WorkAllocationPlan frame, IReadOnlyDictionary<string, int> chapters)
    {
        IReadOnlyList<WorkStageSlice> slices = Slices(frame, chapters);
        Dictionary<string, int> counts = WorkAllocation.Stages.ToDictionary(stage => stage, _ => 0, StringComparer.Ordinal);

        foreach (IGrouping<int, WorkStageSlice> volume in slices.GroupBy(slice => slice.Volume))
        {
            counts[volume.OrderByDescending(slice => slice.Chapters).First().Stage]++;
        }

        return counts;
    }

    public static bool Preserves(WorkAllocationPlan frame, IReadOnlyList<WorkPlotEvent> events,
        IReadOnlyDictionary<string, int> chapters, IReadOnlySet<int> locked)
    {
        if (!WorkFrame.Valid(frame)
            || chapters.Values.Sum() != frame.TotalChapters
            || events.Select(plot => plot.Id).Distinct(StringComparer.Ordinal).Count() != events.Count)
        {
            return false;
        }

        Dictionary<string, WorkPlotEvent> known = events.ToDictionary(plot => plot.Id, StringComparer.Ordinal);
        IReadOnlyList<WorkStageSlice> slices = Slices(frame, chapters);
        Dictionary<int, string> spineStages = slices.GroupBy(slice => slice.Volume)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(slice => slice.Chapters).First().Stage);
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (WorkVolumePlan row in frame.Volumes.Where(row => locked.Contains(row.Number)))
        {
            if (row.Spare != 0
                || row.Settled != row.Chapters
                || !row.Plots.SequenceEqual(row.Quotas.Select(quota => quota.PlotId)))
            {
                return false;
            }

            int cursor = row.StartChapter;
            int spines = 0;

            foreach (WorkChapterQuota quota in row.Quotas)
            {
                if (!seen.Add(quota.PlotId) || !known.TryGetValue(quota.PlotId, out WorkPlotEvent? plot))
                {
                    return false;
                }

                if (plot.EventType == WorkPlotFields.VolumeMain)
                {
                    if (quota.Chapters != 0 || plot.Stage != spineStages[row.Number])
                    {
                        return false;
                    }

                    spines++;
                    continue;
                }

                if (quota.Chapters <= 0 || !slices.Any(slice => slice.Volume == row.Number
                    && slice.Stage == plot.Stage
                    && cursor >= slice.StartChapter
                    && cursor + quota.Chapters - 1 <= slice.EndChapter))
                {
                    return false;
                }

                cursor += quota.Chapters;
            }

            if (spines != 1)
            {
                return false;
            }
        }

        return true;
    }

    public static WorkAllocationPlan Fit(WorkAllocationPlan frame, IReadOnlyList<WorkPlotEvent> events,
        IReadOnlySet<int> locked, WorkAllocationOptions options)
    {
        IReadOnlyDictionary<string, int> chapters = options.StageChapters!;
        WorkAllocationPlan failed = frame with { Faults = [WorkLedgerRules.Issue(WorkLedgerRules.PlotBudgetConflict)] };

        if (!Preserves(frame, events, chapters, locked)
            || events.Any(plot => !WorkAllocation.Stages.Contains(plot.Stage)
                || (plot.EventType != WorkPlotFields.VolumeMain && !WorkScale.Paying.Contains(plot.EventType))))
        {
            return failed;
        }

        IReadOnlyList<WorkStageSlice> slices = Slices(frame, chapters);
        HashSet<string> settled = new(frame.Volumes.Where(row => locked.Contains(row.Number)).SelectMany(row => row.Plots), StringComparer.Ordinal);
        Dictionary<int, List<WorkChapterQuota>> quotas = frame.Volumes.Where(row => !locked.Contains(row.Number))
            .ToDictionary(row => row.Number, _ => new List<WorkChapterQuota>());
        List<TY.Framework.Common.Contracts.AgentIssue> faults = [];

        foreach (string stage in WorkAllocation.Stages)
        {
            List<WorkPlotEvent> plots = WorkAllocation.Ordered(
                [.. events.Where(plot => plot.Stage == stage && plot.EventType != WorkPlotFields.VolumeMain && !settled.Contains(plot.Id))],
                faults);
            WorkStageSlice[] open = [.. slices.Where(slice => slice.Stage == stage && !locked.Contains(slice.Volume))];

            if (plots.Count < open.Length || plots.Count > open.Sum(slice => slice.Chapters))
            {
                return failed;
            }

            int[]? counts = Counts(plots, open, options);

            if (counts is null)
            {
                return failed;
            }

            int offset = 0;

            for (int i = 0; i < open.Length; i++)
            {
                (IReadOnlyList<WorkChapterQuota> assigned, int spare) = WorkAllocation.Quotas(plots.GetRange(offset, counts[i]), open[i].Chapters, options);

                if (spare != 0 || assigned.Sum(quota => quota.Chapters) != open[i].Chapters)
                {
                    return failed;
                }

                quotas[open[i].Volume].AddRange(assigned);
                offset += counts[i];
            }
        }

        Dictionary<int, string> owners = slices.GroupBy(slice => slice.Volume)
            .ToDictionary(group => group.Key, group => group.OrderByDescending(slice => slice.Chapters).First().Stage);

        foreach (string stage in WorkAllocation.Stages)
        {
            WorkPlotEvent[] spines = [.. events.Where(plot => plot.Stage == stage && plot.EventType == WorkPlotFields.VolumeMain && !settled.Contains(plot.Id))
                .OrderBy(plot => plot.Id, StringComparer.Ordinal)];
            int[] volumes = [.. frame.Volumes.Where(row => !locked.Contains(row.Number) && owners[row.Number] == stage).Select(row => row.Number)];

            if (spines.Length != volumes.Length)
            {
                return failed;
            }

            for (int i = 0; i < volumes.Length; i++)
            {
                quotas[volumes[i]].Insert(0, new WorkChapterQuota(spines[i].Id, 0));
            }
        }

        WorkVolumePlan[] result = [.. frame.Volumes.Select(row => locked.Contains(row.Number)
            ? row
            : row with
            {
                Plots = [.. quotas[row.Number].Select(quota => quota.PlotId)],
                Quotas = quotas[row.Number],
                Spare = 0
            })];
        faults.AddRange(WorkAllocation.OutOfOrder(events, result));

        return faults.Count == 0 && result.Sum(row => row.Plots.Count) == events.Count
            ? frame with { Volumes = result, Faults = [] }
            : failed with { Faults = [.. faults, .. failed.Faults] };
    }

    private static int[]? Counts(IReadOnlyList<WorkPlotEvent> plots, IReadOnlyList<WorkStageSlice> slices, WorkAllocationOptions options)
    {
        int[] counts = new int[slices.Count];
        int offset = 0;
        int remainingChapters = slices.Sum(slice => slice.Chapters);

        for (int i = 0; i < slices.Count; i++)
        {
            remainingChapters -= slices[i].Chapters;
            int minimum = Math.Max(1, plots.Count - offset - remainingChapters);
            int maximum = Math.Min(slices[i].Chapters, plots.Count - offset - (slices.Count - i - 1));
            int capacity = 0;
            int taken = 0;

            while (taken < maximum && (taken < minimum || capacity < slices[i].Chapters))
            {
                capacity += Math.Max(1, (int)Math.Ceiling(WorkAllocation.Span(plots[offset + taken], options) * options.SpanCeiling));
                taken++;
            }

            if (taken < minimum || capacity < slices[i].Chapters)
            {
                return null;
            }

            counts[i] = taken;
            offset += taken;
        }

        return offset == plots.Count ? counts : null;
    }

    public static Dictionary<string, int> Minimums(WorkAllocationPlan frame, IReadOnlyDictionary<string, int> chapters)
    {
        IReadOnlyList<WorkStageSlice> slices = Slices(frame, chapters);
        return WorkAllocation.Stages.ToDictionary(stage => stage, stage => slices.Count(slice => slice.Stage == stage), StringComparer.Ordinal);
    }
}
