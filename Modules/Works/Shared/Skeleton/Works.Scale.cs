using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public sealed record WorkScaleRow(string Key, int Recommended, int Floor, int Ceiling)
{
    public int Value { get; init; }

    public bool Locked { get; init; }

    public int Clamp(int asked)
    {
        return Math.Min(Math.Max(asked, Floor), Ceiling);
    }
}

public sealed record WorkScalePlotRow(string Stage, string EventType, int Recommended, int Floor, int Ceiling)
{
    public int Value { get; init; }
}

public sealed record WorkScaleAsk
{
    public string? GenreKey { get; init; }

    public int TotalChapters { get; init; }

    public int? AskedVolumes { get; init; }

    public int WordsPerChapter { get; init; }

    public IReadOnlyDictionary<string, int>? Edited { get; init; }

    public IReadOnlyDictionary<string, int>? EditedPlots { get; init; }

    public WorkAllocationPlan Frame { get; init; } = WorkAllocationPlan.None;

    public int LockedVolumes { get; init; }
}

public sealed record WorkScaleGap(int Assertion, string Stage, int Short);

public sealed record WorkScalePlan
{
    public static WorkScalePlan None { get; } = new();

    public string GroupKey { get; init; } = WorkScaleTable.DefaultGroupKey;

    public int TotalChapters { get; init; }

    public int TotalVolumes { get; init; }

    public int? AskedVolumes { get; init; }

    public int WordsPerChapter { get; init; }

    public IReadOnlyList<WorkScaleRow> Rows { get; init; } = [];

    public IReadOnlyList<WorkScalePlotRow> Plots { get; init; } = [];

    public IReadOnlyDictionary<string, int> StageChapters { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> StageVolumes { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, int> StagePlots { get; init; } =
        new Dictionary<string, int>(StringComparer.Ordinal);

    public WorkAllocationPlan Frame { get; init; } = WorkAllocationPlan.None;

    public IReadOnlyDictionary<string, int> Edits { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);

    public int TotalPlots => StagePlots.Values.Sum();

    public IReadOnlyList<WorkScaleGap> Gaps { get; init; } = [];

    public bool LongWarned { get; init; }

    public bool IsFeasible => Gaps.Count == 0;
}

public static partial class WorkScale
{
    public const string VolumesKey = "Volume";

    public const int DensityFloor = 100;

    public static IReadOnlyList<string> Entities { get; } =
    [
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey
    ];

    public static WorkScalePlan Plan(WorkScaleAsk ask)
    {
        WorkScaleGroup group = WorkScaleTable.Group(ask.GenreKey);
        WorkScaleChapters bounds = WorkScaleTable.Chapters;
        int chapters = Math.Min(Math.Max(ask.TotalChapters, bounds.Floor), bounds.Ceiling);
        WorkScaleBand perVolume = group.ChaptersPerVolume
            ?? new WorkScaleBand(130, 100, 200);

        int volumes = Volumes(ask, chapters, perVolume);
        IReadOnlyDictionary<string, double> shares = WorkScaleTable.Shares(group);

        WorkAllocationPlan frame = WorkFrame.Resize(ask.Frame, chapters, volumes, ask.LockedVolumes);
        Dictionary<string, int> stageChapters = WorkStagePlan.Chapters(chapters, shares);
        WorkAllocationPlan shape = WorkFrame.Valid(frame) ? frame : WorkFrame.Resize(WorkAllocationPlan.None, chapters, volumes, 0);
        Dictionary<string, int> stageVolumes = WorkStagePlan.Volumes(shape, stageChapters);
        Dictionary<string, int> minimums = WorkStagePlan.Minimums(shape, stageChapters);

        List<WorkScaleRow> rows = Rows(ask, chapters, volumes, perVolume);
        Dictionary<string, int> stagePlots = Totals(stageChapters, minimums);
        List<WorkScalePlotRow> plots = Plots(ask, group, stageVolumes, stagePlots);
        List<WorkScaleGap> gaps = Check(plots, stagePlots);

        if (!WorkFrame.Valid(frame))
        {
            gaps.Add(new WorkScaleGap(9, VolumesKey, 1));
        }

        return new WorkScalePlan
        {
            GroupKey = group.Key,
            TotalChapters = chapters,
            TotalVolumes = volumes,
            AskedVolumes = ask.AskedVolumes ?? (ask.Edited?.TryGetValue(VolumesKey, out int chosen) == true && chosen > 0 ? chosen : null),
            WordsPerChapter = ask.WordsPerChapter,
            Rows = rows,
            Plots = plots,
            StageChapters = stageChapters,
            StageVolumes = stageVolumes,
            StagePlots = stagePlots,
            Frame = frame,
            Gaps = gaps,
            LongWarned = chapters > bounds.LongWarning
        };
    }

    private static int Volumes(WorkScaleAsk ask, int chapters, WorkScaleBand perVolume)
    {
        int? specified = ask.AskedVolumes
            ?? (ask.Edited?.TryGetValue(VolumesKey, out int edited) == true && edited > 0 ? edited : null);

        if (specified is { } asked and > 0)
        {
            return Math.Min(asked, chapters);
        }

        int each = Math.Max(1, perVolume.Recommended);

        return Math.Max(1, (int)Math.Ceiling((double)chapters / each));
    }

    private static List<WorkScaleRow> Rows(
        WorkScaleAsk ask,
        int chapters,
        int volumes,
        WorkScaleBand perVolume)
    {
        List<WorkScaleRow> rows =
        [
            new WorkScaleRow(VolumesKey, volumes, 1, Math.Max(1, chapters))
            {
                Value = volumes
            }
        ];

        foreach (string domainKey in Entities)
        {
            WorkScaleBand band = WorkScaleTable.Density(domainKey);
            int recommended = Scaled(band.Recommended, chapters);
            int floor = Scaled(band.Floor, chapters);
            int ceiling = Scaled(band.Ceiling, chapters);

            int value = ask.Edited is { } edited && edited.TryGetValue(domainKey, out int asked)
                ? Math.Max(0, asked)
                : recommended;

            rows.Add(new WorkScaleRow(domainKey, recommended, floor, ceiling) { Value = value });
        }

        rows.Add(new WorkScaleRow(WorkDomains.OutlineKey, 1, 1, 1) { Value = 1, Locked = true });
        rows.Add(new WorkScaleRow(WorkDomains.ChapterKey, chapters, chapters, chapters)
        {
            Value = chapters,
            Locked = true
        });

        rows.Add(new WorkScaleRow(WorkDomains.BlueprintKey, chapters, chapters, chapters)
        {
            Value = chapters,
            Locked = true
        });

        return rows;
    }

    private static int Scaled(int perHundred, int chapters)
    {
        return Math.Max(1, (int)Math.Round((double)perHundred * chapters / DensityFloor, MidpointRounding.AwayFromZero));
    }
}
