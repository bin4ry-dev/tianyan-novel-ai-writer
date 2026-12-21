using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksScaleTests
{
    [Fact]
    public void EveryGenreKeyFindsAGroupAndEveryGroupSharesAddUpToOneHundred()
    {
        Assert.NotEmpty(WorkScaleTable.Groups);

        foreach (WorkScaleGroup group in WorkScaleTable.Groups)
        {
            Assert.NotNull(group.Stages);

            Assert.Equal(100, group.Stages!.Values.Sum());

            Assert.Equal(
                [.. WorkAllocation.Stages],
                [.. group.Stages.Keys.OrderBy(key => WorkAllocation.Stages.ToList().IndexOf(key))]);
        }

        foreach ((string genreKey, string groupKey) in WorkScaleTable.Genres)
        {
            Assert.Contains(groupKey, WorkScaleTable.Groups.Select(group => group.Key));
            Assert.Equal(groupKey, WorkScaleTable.Group(genreKey).Key);
        }
    }

    [Fact]
    public void TheTwentySixGenresInTheFieldTableAreAllCoveredByTheGroupingTable()
    {
        string[] declared =
        [
            .. WorkFields
                .Find(WorkDomains.MaterialKey, WorkEntries.MaterialGenreField)!
                .Choices
                .Select(choice => choice.Key)
        ];

        Assert.NotEmpty(declared);

        foreach (string genreKey in declared)
        {
            Assert.True(
                WorkScaleTable.Genres.ContainsKey(genreKey),
                $"题材 {genreKey} 没有归到任何组");
        }
    }

    [Fact]
    public void AnUnknownOrMissingGenreFallsBackToTheMainstreamGroup()
    {
        Assert.Equal(WorkScaleTable.DefaultGroupKey, WorkScaleTable.Group(null).Key);
        Assert.Equal(WorkScaleTable.DefaultGroupKey, WorkScaleTable.Group(string.Empty).Key);
        Assert.Equal(WorkScaleTable.DefaultGroupKey, WorkScaleTable.Group("根本没有这个题材").Key);
    }

    [Fact]
    public void StandardGroupsRecommend130ChaptersPerVolume()
    {
        Assert.All(
            WorkScaleTable.Groups.Where(group => group.Key != "ShortBurst"),
            group => Assert.Equal(130, group.ChaptersPerVolume!.Recommended));
        Assert.Equal(10, WorkScaleTable.Group("Duanpianshuangwen").ChaptersPerVolume!.Recommended);

        WorkScalePlan plan = WorkScale.Plan(Asking("Xuanyi", 500));

        Assert.Equal(4, plan.TotalVolumes);
    }

    [Fact]
    public void TheSameAskAlwaysProducesTheSameNumbers()
    {
        WorkScaleAsk ask = Asking("Xuanhuan", 800);

        WorkScalePlan first = WorkScale.Plan(ask);
        WorkScalePlan second = WorkScale.Plan(ask);

        Assert.Equal(first.TotalChapters, second.TotalChapters);
        Assert.Equal(first.TotalVolumes, second.TotalVolumes);
        Assert.Equal(
            first.Rows.Select(row => (row.Key, row.Value)),
            second.Rows.Select(row => (row.Key, row.Value)));

        Assert.Equal(
            first.Plots.Select(row => (row.Stage, row.EventType, row.Value)),
            second.Plots.Select(row => (row.Stage, row.EventType, row.Value)));
    }

    [Fact]
    public void TotalChaptersIsClampedIntoTheTableRangeAndTheLongWarningTripsAboveIt()
    {
        Assert.Equal(WorkScaleTable.Chapters.Floor, WorkScale.Plan(Asking("Dushi", 1)).TotalChapters);
        Assert.Equal(WorkScaleTable.Chapters.Ceiling, WorkScale.Plan(Asking("Dushi", 99999)).TotalChapters);

        Assert.False(WorkScale.Plan(Asking("Dushi", WorkScaleTable.Chapters.LongWarning)).LongWarned);
        Assert.True(WorkScale.Plan(Asking("Dushi", WorkScaleTable.Chapters.LongWarning + 1)).LongWarned);
    }

    [Fact]
    public void EveryStageGetsChaptersAndTheyAddUpToTheTotal()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Xuanhuan", 800));

        Assert.Equal([.. WorkAllocation.Stages], [.. plan.StageChapters.Keys]);
        Assert.Equal(plan.TotalChapters, plan.StageChapters.Values.Sum());
        Assert.Equal(plan.TotalVolumes, plan.StageVolumes.Values.Sum());
        Assert.All(plan.StageChapters.Values, chapters => Assert.True(chapters > 0));
    }

    [Fact]
    public void TheGroupDecidesTheShapeSoFastPacedGetsMoreClimaxThanSlowBurn()
    {
        WorkScalePlan fast = WorkScale.Plan(Asking("Xitong", 1000));
        WorkScalePlan slow = WorkScale.Plan(Asking("Lishi", 1000));

        Assert.Equal("FastPaced", fast.GroupKey);
        Assert.Equal("SlowBurn", slow.GroupKey);

        Assert.True(
            fast.StageChapters["Climax"] > slow.StageChapters["Climax"],
            $"快节奏高潮 {fast.StageChapters["Climax"]} 应多于慢热 {slow.StageChapters["Climax"]}");

        Assert.True(
            slow.StageChapters["Beginning"] > fast.StageChapters["Beginning"],
            $"慢热开端 {slow.StageChapters["Beginning"]} 应多于快节奏 {fast.StageChapters["Beginning"]}");
    }

    [Fact]
    public void EveryRowLandsInsideItsOwnBoundsAndTheDerivedRowsAreLocked()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Xuanhuan", 800));

        Assert.All(plan.Rows, row => Assert.True(
            row.Value >= row.Floor && row.Value <= row.Ceiling,
            $"{row.Key} 的 {row.Value} 不在 {row.Floor}~{row.Ceiling} 内"));

        WorkScaleRow chapters = Assert.Single(plan.Rows, row => row.Key == WorkDomains.ChapterKey);
        WorkScaleRow blueprints = Assert.Single(plan.Rows, row => row.Key == WorkDomains.BlueprintKey);
        WorkScaleRow outline = Assert.Single(plan.Rows, row => row.Key == WorkDomains.OutlineKey);

        Assert.Equal(plan.TotalChapters, chapters.Value);
        Assert.Equal(chapters.Value, blueprints.Value);
        Assert.Equal(1, outline.Value);

        Assert.All(
            new[] { chapters, blueprints, outline },
            row => Assert.True(row.Locked, $"{row.Key} 是推导值，应该锁住"));

        Assert.All(
            WorkScale.Entities,
            domainKey => Assert.False(
                Assert.Single(plan.Rows, row => row.Key == domainKey).Locked,
                $"{domainKey} 是作者可改的"));
    }

    [Fact]
    public void EntityCountsScaleWithTotalChaptersInsteadOfBeingFixed()
    {
        WorkScalePlan small = WorkScale.Plan(Asking("Dushi", 200));
        WorkScalePlan large = WorkScale.Plan(Asking("Dushi", 2000));

        foreach (string domainKey in WorkScale.Entities)
        {
            int few = Assert.Single(small.Rows, row => row.Key == domainKey).Value;
            int many = Assert.Single(large.Rows, row => row.Key == domainKey).Value;

            Assert.True(many > few, $"{domainKey}：2000 章应比 200 章多，实际 {many} vs {few}");
        }
    }

    [Fact]
    public void AnEditedValueIsKeptEvenOutsideTheSuggestedRange()
    {
        WorkScalePlan bare = WorkScale.Plan(Asking("Dushi", 500));
        WorkScaleRow before = Assert.Single(bare.Rows, row => row.Key == WorkDomains.CharacterKey);

        int inside = before.Ceiling - 1;

        WorkScalePlan kept = WorkScale.Plan(Asking("Dushi", 500) with
        {
            Edited = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [WorkDomains.CharacterKey] = inside
            }
        });

        Assert.Equal(inside, Assert.Single(kept.Rows, row => row.Key == WorkDomains.CharacterKey).Value);

        WorkScalePlan clamped = WorkScale.Plan(Asking("Dushi", 500) with
        {
            Edited = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [WorkDomains.CharacterKey] = before.Ceiling + 500
            }
        });

        Assert.Equal(
            before.Ceiling + 500,
            Assert.Single(clamped.Rows, row => row.Key == WorkDomains.CharacterKey).Value);
    }

    [Fact]
    public void VolumeMainIsOnePerVolumeAndNeverPaysChapters()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Xuanhuan", 800));

        int mains = plan.Plots
            .Where(row => row.EventType == WorkPlotFields.VolumeMain)
            .Sum(row => row.Value);

        Assert.Equal(plan.TotalVolumes, mains);
        Assert.Equal(0, WorkScaleTable.Weights(WorkScaleTable.Group("Xuanhuan"))[WorkPlotFields.VolumeMain]);
    }

    [Fact]
    public void ForeshadowRevealsAlwaysCoverTheSetups()
    {
        string[] stages = [.. WorkAllocation.Stages];

        foreach (string genreKey in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 100, 600, 3000 })
            {
                WorkScalePlan plan = WorkScale.Plan(Asking(genreKey, chapters));

                int planted = Last(plan, stages, WorkPlotFields.ForeshadowSetup);
                int paid = Last(plan, stages, WorkPlotFields.ForeshadowReveal);

                Assert.True(
                    planted < 0 || paid >= planted,
                    $"{genreKey} {chapters} 章：最后一次埋设在 {planted} 段，揭示只到 {paid} 段");
            }
        }
    }

    [Fact]
    public void AHundredChapterHorrorBookPlansTwentyPlotsSplitByStageInsteadOfFortySix()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Kongbu", 100));

        Assert.Equal(20, Paying(plan).Sum(row => row.Value));
        Assert.Equal(1, plan.Plots.Where(row => row.EventType == WorkPlotFields.VolumeMain).Sum(row => row.Value));

        Assert.Equal(3, plan.StagePlots["Beginning"]);
        Assert.Equal(9, plan.StagePlots["Rising"]);
        Assert.Equal(5, plan.StagePlots["Climax"]);
        Assert.Equal(3, plan.StagePlots["Ending"]);

        Assert.Equal(0, Typed(plan, WorkPlotFields.Transition));
        Assert.Equal(12, Typed(plan, WorkPlotFields.MainPlot));
        Assert.Equal(2, Typed(plan, WorkPlotFields.SidePlot));
        Assert.Equal(3, Typed(plan, WorkPlotFields.ForeshadowSetup));
        Assert.Equal(3, Typed(plan, WorkPlotFields.ForeshadowReveal));
        Assert.True(plan.IsFeasible);
    }

    [Fact]
    public void EveryStageSplitsItsOwnTotalInsteadOfStackingAPlotPerType()
    {
        foreach (string genreKey in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 100, 300, 800, 1500, 3000 })
            {
                WorkScalePlan plan = WorkScale.Plan(Asking(genreKey, chapters));

                foreach (string stage in WorkAllocation.Stages)
                {
                    Assert.Equal(
                        plan.StagePlots[stage],
                        Paying(plan).Where(row => row.Stage == stage).Sum(row => row.Recommended));

                    Assert.True(
                        plan.StagePlots[stage] <= plan.StageChapters[stage],
                        $"{genreKey} {chapters} 章 {stage}：{plan.StagePlots[stage]} 条剧情挤在 {plan.StageChapters[stage]} 章里");
                }

                int expected = (int)Math.Round(
                    (double)chapters / WorkScaleTable.ChaptersPerPlot,
                    MidpointRounding.AwayFromZero);

                Assert.Equal(expected, plan.StagePlots.Values.Sum());
            }
        }
    }

    [Fact]
    public void ShortBooksSpendNoSlotOnTransitionsAndLongBooksEarnSome()
    {
        foreach (string genreKey in WorkScaleTable.Genres.Keys)
        {
            Assert.Equal(0, Typed(WorkScale.Plan(Asking(genreKey, 100)), WorkPlotFields.Transition));
        }

        foreach (WorkScaleGroup group in WorkScaleTable.Groups.Where(group =>
            WorkAllocation.Stages.Any(stage => WorkScaleTable.Mix(group, stage).GetValueOrDefault(WorkPlotFields.Transition) > 0)))
        {
            string genreKey = WorkScaleTable.Genres.First(pair => pair.Value == group.Key).Key;

            Assert.True(
                Typed(WorkScale.Plan(Asking(genreKey, 3000)), WorkPlotFields.Transition) > 0,
                $"{group.Key} 3000 章仍然一条过渡都没有");
        }
    }

    [Fact]
    public void EveryGroupMixCoversEveryStageAndAddsUpToOneHundred()
    {
        foreach (WorkScaleGroup group in WorkScaleTable.Groups)
        {
            Assert.NotNull(group.Mix);

            foreach (string stage in WorkAllocation.Stages)
            {
                IReadOnlyDictionary<string, int> mix = group.Mix![stage];

                Assert.Equal(100, mix.Values.Sum());
                Assert.All(mix.Keys, type => Assert.Contains(type, WorkScale.Paying));
                Assert.True(mix.GetValueOrDefault(WorkPlotFields.MainPlot) > 0, $"{group.Key} {stage} 没有主线份额");
            }
        }
    }

    [Fact]
    public void ZeroingOneTypeKeepsTheOtherRowsAndNothingIsRaisedBehindTheAuthorsBack()
    {
        WorkScalePlan bare = WorkScale.Plan(Asking("Dushi", 800));
        string key = WorkScale.Keyed("Rising", WorkPlotFields.Transition);

        WorkScalePlan edited = WorkScale.Plan(Asking("Dushi", 800) with
        {
            EditedPlots = new Dictionary<string, int>(StringComparer.Ordinal) { [key] = 0 }
        });

        Assert.Equal(0, edited.Plots.Single(row => row.Stage == "Rising" && row.EventType == WorkPlotFields.Transition).Value);

        Assert.Equal(
            Paying(bare).Where(row => row.EventType != WorkPlotFields.Transition || row.Stage != "Rising").Select(row => row.Value),
            Paying(edited).Where(row => row.EventType != WorkPlotFields.Transition || row.Stage != "Rising").Select(row => row.Value));
    }

    [Fact]
    public void CuttingAStageTooThinIsReportedInsteadOfQuietlyPaddedBackUp()
    {
        Dictionary<string, int> edited = new(StringComparer.Ordinal);

        foreach (string type in WorkScale.Paying)
        {
            edited[WorkScale.Keyed("Rising", type)] = type == WorkPlotFields.MainPlot ? 1 : 0;
        }

        WorkScalePlan plan = WorkScale.Plan(Asking("Kongbu", 100) with { EditedPlots = edited });

        Assert.Equal(1, Paying(plan).Where(row => row.Stage == "Rising").Sum(row => row.Value));
        Assert.False(plan.IsFeasible);
        Assert.Contains(plan.Gaps, gap => gap.Assertion == 8 && gap.Stage == "Rising");
    }

    [Fact]
    public void ASetupLeftWithoutAnyLaterRevealBlocksTheTable()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Kongbu", 100) with
        {
            EditedPlots = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                [WorkScale.Keyed("Climax", WorkPlotFields.ForeshadowReveal)] = 0,
                [WorkScale.Keyed("Ending", WorkPlotFields.ForeshadowReveal)] = 0
            }
        });

        Assert.False(plan.IsFeasible);
        Assert.Equal(Typed(plan, WorkPlotFields.ForeshadowSetup), plan.Gaps.Where(gap => gap.Assertion == 4).Sum(gap => gap.Short));
    }

    [Fact]
    public void AnAskedVolumeCountStillLeavesEveryGenreFeasible()
    {
        foreach (string genreKey in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 100, 800 })
            {
                foreach (int volumes in new[] { 1, 3, 10, chapters / 2, chapters })
                {
                    WorkScalePlan plan = WorkScale.Plan(Asking(genreKey, chapters) with { AskedVolumes = volumes });

                    Assert.True(
                        plan.IsFeasible,
                        $"{genreKey} {chapters} 章 {volumes} 卷不可行：{string.Join(
                            "、",
                            plan.Gaps.Select(gap => $"第 {gap.Assertion} 条 {gap.Stage} 差 {gap.Short}"))}");

                    Assert.All(
                        plan.Plots,
                        row => Assert.True(
                            row.Value >= row.Floor && row.Value <= row.Ceiling && row.Recommended >= row.Floor && row.Recommended <= row.Ceiling,
                            $"{genreKey} {chapters} 章 {volumes} 卷 {row.Stage}.{row.EventType} 越界"));
                }
            }
        }
    }

    private static IEnumerable<WorkScalePlotRow> Paying(WorkScalePlan plan)
    {
        return plan.Plots.Where(row => row.EventType != WorkPlotFields.VolumeMain);
    }

    private static int Typed(WorkScalePlan plan, string eventType)
    {
        return plan.Plots.Where(row => row.EventType == eventType).Sum(row => row.Value);
    }

    private static int Last(WorkScalePlan plan, string[] stages, string eventType)
    {
        int last = -1;

        for (int index = 0; index < stages.Length; index++)
        {
            if (plan.Plots.Any(row => row.Stage == stages[index] && row.EventType == eventType && row.Value > 0))
            {
                last = index;
            }
        }

        return last;
    }

    [Fact]
    public void PlotTypesAreNotUsedAsAHardTestOfChapterClimaxSpacing()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Kongbu", 100) with
        {
            EditedPlots = new Dictionary<string, int>
            {
                [WorkScale.Keyed("Rising", WorkPlotFields.MainPlot)] = 1,
                [WorkScale.Keyed("Rising", WorkPlotFields.SidePlot)] = 0,
                [WorkScale.Keyed("Rising", WorkPlotFields.ForeshadowSetup)] = 8
            }
        });
        Assert.True(plan.IsFeasible);
        Assert.Equal(9, Paying(plan).Where(row => row.Stage == "Rising").Sum(row => row.Value));
    }

    [Fact]
    public void EveryGenreAtEveryCommonLengthEndsUpFeasible()
    {
        foreach (string genreKey in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 100, 300, 800, 1500, 3000 })
            {
                WorkScalePlan plan = WorkScale.Plan(Asking(genreKey, chapters));

                Assert.True(
                    plan.IsFeasible,
                    $"{genreKey} {chapters} 章不可行：{string.Join(
                        "、",
                        plan.Gaps.Select(gap => $"第 {gap.Assertion} 条 {gap.Stage} 差 {gap.Short}"))}");
            }
        }
    }

    [Fact]
    public void TheShortBurstGroupSkipsTheAssertionsThatOnlyMakeSenseForManyVolumes()
    {
        WorkScaleGroup group = WorkScaleTable.Group("Duanpianshuangwen");

        Assert.Equal("ShortBurst", group.Key);

        Assert.All(new[] { 1, 2, 3, 5 }, assertion => Assert.True(
            WorkScaleTable.Skips(group, assertion),
            $"短篇爽文应跳过第 {assertion} 条"));

        Assert.All(new[] { 4, 6 }, assertion => Assert.False(
            WorkScaleTable.Skips(group, assertion),
            $"短篇爽文仍应过第 {assertion} 条"));

        WorkScalePlan plan = WorkScale.Plan(Asking("Duanpianshuangwen", 100));

        Assert.True(plan.IsFeasible);
    }

    [Fact]
    public void WordsPerChapterComesFromTheCallerSoThereIsOnlyOneSourceForIt()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Dushi", 500) with { WordsPerChapter = 3500 });

        Assert.Equal(3500, plan.WordsPerChapter);
        Assert.Equal(0, WorkScale.Plan(Asking("Dushi", 500) with { WordsPerChapter = 0 }).WordsPerChapter);
    }

    [Fact]
    public void RaisingChildrenWithoutTransferringSeatsCannotPassTheParentBudget()
    {
        WorkScalePlan plan = WorkScale.Plan(Asking("Kongbu", 100) with
        {
            EditedPlots = new Dictionary<string, int> { [WorkScale.Keyed("Rising", WorkPlotFields.SidePlot)] = 4 }
        });
        Assert.False(plan.IsFeasible);
        Assert.Equal(9, plan.StagePlots["Rising"]);
        Assert.Contains(plan.Gaps, gap => gap.Assertion == 8 && gap.Stage == "Rising" && gap.Short == 2);
    }

    [Fact]
    public void ShortAndManyVolumeBooksHaveOneConsistentBudget()
    {
        foreach (string genre in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 1, 2, 5, 10, 17, 50, 100 })
            {
                foreach (int volumes in new[] { 1, Math.Max(1, chapters - 1), chapters })
                {
                    WorkScalePlan plan = WorkScale.Plan(Asking(genre, chapters) with { AskedVolumes = volumes });
                    Assert.True(plan.IsFeasible, $"{genre} {chapters}章 {volumes}卷");
                    Assert.Equal(chapters, plan.StageChapters.Values.Sum());
                    Assert.Equal(volumes, plan.StageVolumes.Values.Sum());
                    Assert.Equal(plan.TotalPlots, Paying(plan).Sum(row => row.Value));
                    Assert.InRange(plan.TotalPlots, volumes, chapters);
                    Assert.All(WorkAllocation.Stages, stage => Assert.InRange(plan.StageVolumes[stage], 0, plan.StageChapters[stage]));
                }
            }
        }
    }

    [Fact]
    public void RecommendedPlotsAllocateBackToExactlyTheSameStageChapters()
    {
        foreach (string genre in WorkScaleTable.Genres.Keys)
        {
            foreach (int chapters in new[] { 1, 5, 10, 50, 100, 300, 500, 800, 3000 })
            {
                WorkScalePlan plan = WorkScale.Plan(Asking(genre, chapters));
                List<WorkPlotEvent> events = [];

                foreach (WorkScalePlotRow row in plan.Plots)
                {
                    for (int i = 0; i < row.Value; i++)
                    {
                        events.Add(new WorkPlotEvent($"Plot-{events.Count + 1:D4}", row.EventType, "主线", row.Stage) { Steps = 3 });
                    }
                }

                WorkAllocationOptions options = WorkAllocation.Framed(plan.GroupKey) with { StageChapters = plan.StageChapters };
                WorkAllocationPlan allocated = WorkAllocation.Fit(plan.Frame, events, new HashSet<int>(), options);
                Assert.True(allocated.IsUsable, $"{genre} {chapters}章分配失败");
                Assert.True(WorkStagePlan.Preserves(allocated, events, plan.StageChapters, new HashSet<int>(allocated.Volumes.Select(row => row.Number))));
                Assert.All(allocated.Volumes, row => Assert.Equal(row.Chapters, row.Settled));

                foreach (string stage in WorkAllocation.Stages)
                {
                    HashSet<string> ids = new(events.Where(plot => plot.Stage == stage).Select(plot => plot.Id));
                    Assert.Equal(plan.StageChapters[stage], allocated.Volumes.SelectMany(row => row.Quotas).Where(quota => ids.Contains(quota.PlotId)).Sum(quota => quota.Chapters));
                }
            }
        }
    }

    [Fact]
    public void ExplicitVolumesAndLockedQuotasKeepTheSameStageBudget()
    {
        foreach (int chapters in new[] { 5, 10, 100, 500 })
        {
            foreach (int volumes in new[] { 1, Math.Min(9, chapters), chapters })
            {
                WorkScalePlan scale = WorkScale.Plan(Asking("Kongbu", chapters) with { AskedVolumes = volumes });
                List<WorkPlotEvent> events = [];

                foreach (WorkScalePlotRow row in scale.Plots)
                {
                    for (int i = 0; i < row.Value; i++)
                    {
                        events.Add(new WorkPlotEvent($"Plot-{events.Count + 1:D4}", row.EventType, "主线", row.Stage) { Steps = 3 });
                    }
                }

                WorkAllocationOptions options = WorkAllocation.Framed(scale.GroupKey) with { StageChapters = scale.StageChapters };
                WorkAllocationPlan first = WorkAllocation.Fit(scale.Frame, events, new HashSet<int>(), options);
                Assert.True(first.IsUsable, $"{chapters}章 {volumes}卷");
                WorkAllocationPlan locked = WorkAllocation.Fit(first, events, new HashSet<int> { 1 }, options);
                Assert.True(locked.IsUsable);
                Assert.Equal(first.Volumes[0], locked.Volumes[0]);
                Assert.Equal(chapters, locked.Volumes.Sum(row => row.Settled));
                Assert.Equal(events.Count, locked.Volumes.Sum(row => row.Plots.Count));
            }
        }
    }

    [Fact]
    public void MissingStageContentFailsWithoutCreatingTransitionChapters()
    {
        WorkScalePlan scale = WorkScale.Plan(Asking("Kongbu", 100));
        WorkAllocationPlan result = WorkAllocation.Fit(scale.Frame,
            [new WorkPlotEvent("Plot-0001", WorkPlotFields.MainPlot, "主线", "Beginning") { Steps = 1 }],
            new HashSet<int>(), WorkAllocation.Framed(scale.GroupKey) with { StageChapters = scale.StageChapters });
        Assert.True(result.Blocked);
        Assert.Equal(scale.Frame.Volumes, result.Volumes);
    }

    private static WorkScaleAsk Asking(string? genreKey, int chapters)
    {
        return new WorkScaleAsk
        {
            GenreKey = genreKey,
            TotalChapters = chapters,
            WordsPerChapter = 3500
        };
    }
}
