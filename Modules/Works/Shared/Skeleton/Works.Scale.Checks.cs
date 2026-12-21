using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public static partial class WorkScale
{
    public const int PlotsVersion = 3;

    public static IReadOnlyList<string> Paying { get; } =
    [
        WorkPlotFields.MainPlot,
        WorkPlotFields.SidePlot,
        WorkPlotFields.Transition,
        WorkPlotFields.ForeshadowSetup,
        WorkPlotFields.ForeshadowReveal
    ];

    private static Dictionary<string, int> Totals(
        IReadOnlyDictionary<string, int> stageChapters,
        IReadOnlyDictionary<string, int> minimums)
    {
        int chapters = stageChapters.Values.Sum();
        int whole = Math.Max(minimums.Values.Sum(), (int)Math.Round(
            (double)chapters / WorkScaleTable.ChaptersPerPlot,
            MidpointRounding.AwayFromZero));
        int[] totals = WorkStagePlan.Divide(whole,
            [.. WorkAllocation.Stages.Select(stage => stageChapters[stage])],
            [.. WorkAllocation.Stages.Select(stage => minimums[stage])],
            [.. WorkAllocation.Stages.Select(stage => stageChapters[stage])]);
        return WorkAllocation.Stages.Select((stage, i) => (stage, i))
            .ToDictionary(pair => pair.stage, pair => totals[pair.i], StringComparer.Ordinal);
    }

    private static List<WorkScalePlotRow> Plots(
        WorkScaleAsk ask,
        WorkScaleGroup group,
        IReadOnlyDictionary<string, int> stageVolumes,
        IReadOnlyDictionary<string, int> stagePlots)
    {
        Dictionary<string, int[]> seats = new(StringComparer.Ordinal);

        foreach (string stage in WorkAllocation.Stages)
        {
            seats[stage] = Composed(WorkScaleTable.Mix(group, stage), stagePlots[stage], stageVolumes[stage]);
        }

        bool revealed = false;

        for (int i = WorkAllocation.Stages.Count - 1; i >= 0; i--)
        {
            int[] staged = seats[WorkAllocation.Stages[i]];
            revealed |= staged[4] > 0;

            if (!revealed)
            {
                staged[0] += staged[3];
                staged[3] = 0;
            }
        }

        List<WorkScalePlotRow> plots = [];

        foreach (string stage in WorkAllocation.Stages)
        {
            if (stagePlots[stage] <= 0)
            {
                continue;
            }

            for (int i = 0; i < Paying.Count; i++)
            {
                string type = Paying[i];
                int recommended = seats[stage][i];
                int floor = type == WorkPlotFields.MainPlot ? stageVolumes[stage] : 0;
                int ceiling = stagePlots[stage] - (type == WorkPlotFields.MainPlot ? 0 : stageVolumes[stage]);
                int value = ask.EditedPlots is { } edited && edited.TryGetValue(Keyed(stage, type), out int asked)
                    ? Math.Clamp(asked, floor, ceiling)
                    : recommended;
                plots.Add(new WorkScalePlotRow(stage, type, recommended, floor, ceiling) { Value = value });
            }

            int volumes = stageVolumes[stage];

            if (volumes > 0)
            {
                plots.Add(new WorkScalePlotRow(stage, WorkPlotFields.VolumeMain, volumes, volumes, volumes) { Value = volumes });
            }
        }

        return plots;
    }

    private static int[] Composed(IReadOnlyDictionary<string, int> mix, int total, int mains)
    {
        int[] shares = [.. Paying.Select(type => Math.Max(0, mix.GetValueOrDefault(type)))];
        int[] seats = new int[Paying.Count];
        seats[0] = mains;

        for (int left = total - mains; left > 0; left--)
        {
            int best = 0;

            for (int i = 1; i < shares.Length; i++)
            {
                long mine = (long)shares[i] * (seats[best] + 1);
                long theirs = (long)shares[best] * (seats[i] + 1);

                if (mine > theirs || (mine == theirs && shares[i] > shares[best]))
                {
                    best = i;
                }
            }

            seats[best]++;
        }

        return seats;
    }

    public static string Keyed(string stage, string eventType) => string.Concat(stage, ".", eventType);

    private static List<WorkScaleGap> Check(
        IReadOnlyList<WorkScalePlotRow> plots,
        IReadOnlyDictionary<string, int> stagePlots)
    {
        List<WorkScaleGap> gaps = [];

        foreach (string stage in WorkAllocation.Stages)
        {
            int counted = plots.Where(row => row.Stage == stage && row.EventType != WorkPlotFields.VolumeMain).Sum(row => row.Value);

            if (counted != stagePlots[stage])
            {
                gaps.Add(new WorkScaleGap(8, stage, Math.Abs(counted - stagePlots[stage])));
            }
        }

        bool revealed = false;

        for (int i = WorkAllocation.Stages.Count - 1; i >= 0; i--)
        {
            string stage = WorkAllocation.Stages[i];
            revealed |= plots.Any(row => row.Stage == stage && row.EventType == WorkPlotFields.ForeshadowReveal && row.Value > 0);
            int setups = plots.Where(row => row.Stage == stage && row.EventType == WorkPlotFields.ForeshadowSetup).Sum(row => row.Value);

            if (!revealed && setups > 0)
            {
                gaps.Add(new WorkScaleGap(4, stage, setups));
            }
        }

        return gaps;
    }
}
