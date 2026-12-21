using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAllocationFrameTests
{
    [Fact]
    public void APlotWithMoreStepsTakesMoreChaptersThanOneWithFewer()
    {
        WorkPlotEvent thin = Plot("Plot-0001", WorkPlotFields.MainPlot, "主线", "Rising", 2);
        WorkPlotEvent thick = Plot("Plot-0002", WorkPlotFields.MainPlot, "主线", "Rising", 8);

        WorkAllocationOptions options = new();

        Assert.True(
            WorkAllocation.Span(thick, options) > WorkAllocation.Span(thin, options),
            "步骤多的格子该更长");

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            [thin, thick],
            options with { AskedChapters = 20, AskedVolumes = 1 });

        WorkVolumePlan volume = Assert.Single(plan.Volumes);

        int few = volume.Quotas.Single(quota => quota.PlotId == thin.Id).Chapters;
        int many = volume.Quotas.Single(quota => quota.PlotId == thick.Id).Chapters;

        Assert.True(many > few, $"步骤多的该分到更多章，实际 {many} vs {few}");
    }

    [Fact]
    public void APlotWithNoStepsFallsBackToTheTypeWeightInsteadOfGettingNothing()
    {
        WorkPlotEvent bare = Plot("Plot-0001", WorkPlotFields.MainPlot, "主线", "Rising", 0);

        WorkAllocationOptions options = new();

        Assert.Equal(
            options.Weights[WorkPlotFields.MainPlot] * options.StepsPerPlot,
            WorkAllocation.Span(bare, options));
    }

    [Fact]
    public void AVolumeThatCannotBeFilledByItsPlotsKeepsTheRestAsTransitionChapters()
    {
        WorkPlotEvent only = Plot("Plot-0001", WorkPlotFields.Transition, "支线", "Rising", 1);

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            [only],
            new WorkAllocationOptions { AskedChapters = 40, AskedVolumes = 1 });

        WorkVolumePlan volume = Assert.Single(plan.Volumes);

        Assert.True(volume.Spare > 0, "填不满的章该留成过渡，不该摊回已有剧情");
        Assert.Equal(volume.Chapters, volume.Settled + volume.Spare);

        int taken = volume.Quotas.Single(quota => quota.PlotId == only.Id).Chapters;

        Assert.True(
            taken <= WorkAllocation.Span(only, new WorkAllocationOptions()) * 2,
            $"一条过渡剧情不该吃下整卷，实际 {taken} 章");
    }

    [Fact]
    public void TheTransitionChaptersSurviveBeingWrittenToTheOutlineAndReadBack()
    {
        WorkPlotEvent only = Plot("Plot-0001", WorkPlotFields.Transition, "支线", "Rising", 1);

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            [only],
            new WorkAllocationOptions { AskedChapters = 40, AskedVolumes = 1 });

        WorkVolumePlan before = Assert.Single(plan.Volumes);

        Assert.True(before.Spare > 0);

        string packed = WorkAllocationPlan.Quota(before.Quotas, before.Spare);

        Assert.Contains(WorkAllocationPlan.SpareKey, packed, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryChapterInAVolumeKnowsWhichPlotItBelongsTo()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 120, AskedVolumes = 3 });

        foreach (WorkVolumePlan volume in plan.Volumes)
        {
            Dictionary<int, string> owners = WorkInjectionPlan.Owners(volume);

            Assert.Equal(volume.Settled, owners.Count);

            foreach ((int chapter, string plot) in owners)
            {
                Assert.InRange(chapter, volume.StartChapter, volume.EndChapter);
                Assert.Contains(plot, volume.Quotas.Select(quota => quota.PlotId));
            }
        }
    }

    [Fact]
    public void AppendingLeavesTheWrittenVolumesExactlyAsTheyWere()
    {
        IReadOnlyList<WorkPlotEvent> first = Book();

        WorkAllocationPlan stored = WorkAllocation.Allocate(
            first,
            new WorkAllocationOptions { AskedChapters = 200, AskedVolumes = 5 });

        Assert.True(stored.Volumes.Count >= 3);

        WorkVolumePlan[] kept = [.. stored.Volumes.Take(2)];

        List<WorkPlotEvent> grown = [.. first];

        for (int index = 0; index < 6; index++)
        {
            grown.Add(Plot(
                $"Plot-9{index:D3}",
                index % 2 == 0 ? WorkPlotFields.MainPlot : WorkPlotFields.SidePlot,
                "新线",
                "Rising",
                4));
        }

        WorkAllocationPlan appended = WorkAllocation.Append(stored, grown, 2);

        Assert.True(appended.Volumes.Count >= kept.Length);

        for (int index = 0; index < kept.Length; index++)
        {
            WorkVolumePlan before = kept[index];
            WorkVolumePlan after = appended.Volumes[index];

            Assert.Equal(before.Number, after.Number);
            Assert.Equal(before.StartChapter, after.StartChapter);
            Assert.Equal(before.EndChapter, after.EndChapter);
            Assert.Equal(before.Plots, after.Plots);
        }
    }

    [Fact]
    public void AppendingKeepsTheChapterNumbersContinuous()
    {
        WorkAllocationPlan stored = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 200, AskedVolumes = 5 });

        List<WorkPlotEvent> grown = [.. Book()];

        grown.Add(Plot("Plot-9001", WorkPlotFields.MainPlot, "新线", "Rising", 5));

        WorkAllocationPlan appended = WorkAllocation.Append(stored, grown, 2);

        int expected = 1;

        foreach (WorkVolumePlan volume in appended.Volumes)
        {
            Assert.Equal(expected, volume.StartChapter);

            expected = volume.EndChapter + 1;
        }

        Assert.Equal(appended.TotalChapters, expected - 1);
    }

    [Fact]
    public void AppendingWithNothingNewPreservesAllConfirmedVolumeRanges()
    {
        WorkAllocationPlan stored = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 200, AskedVolumes = 5 });

        HashSet<string> settled = new(
            stored.Volumes.Take(2).SelectMany(volume => volume.Plots),
            StringComparer.Ordinal);

        WorkAllocationPlan appended = WorkAllocation.Append(
            stored,
            [.. Book().Where(plot => settled.Contains(plot.Id))],
            2);

        Assert.Equal(stored.TotalVolumes, appended.Volumes.Count);
        Assert.Equal(stored.Volumes.Select(row => (row.StartChapter, row.EndChapter)),
            appended.Volumes.Select(row => (row.StartChapter, row.EndChapter)));
        Assert.Empty(appended.Faults);
    }

    [Fact]
    public void AppendingWithNothingWrittenIsTheSameAsPlanningFromScratch()
    {
        IReadOnlyList<WorkPlotEvent> events = Book();
        WorkAllocationOptions options = new() { AskedChapters = 200, AskedVolumes = 5 };

        WorkAllocationPlan stored = WorkAllocation.Allocate(events, options);
        WorkAllocationPlan fresh = WorkAllocation.Append(stored, events, 0, options);

        Assert.Equal(stored.TotalChapters, fresh.TotalChapters);
        Assert.Equal(stored.TotalVolumes, fresh.TotalVolumes);
        Assert.Equal(
            stored.Volumes.Select(volume => volume.Plots),
            fresh.Volumes.Select(volume => volume.Plots));
    }

    [Fact]
    public void NoVolumeEverEndsUpWithMoreQuotaThanItHasChapters()
    {
        foreach ((int chapters, int plots) in new[] { (60, 47), (500, 30), (1000, 20), (400, 12) })
        {
            WorkAllocationPlan plan = WorkAllocation.Allocate(
                Many(plots),
                new WorkAllocationOptions { AskedChapters = chapters });

            foreach (WorkVolumePlan volume in plan.Volumes)
            {
                Assert.True(
                    volume.Settled + volume.Spare <= volume.Chapters,
                    $"{chapters} 章 {plots} 条：第 {volume.Number} 卷配额 {volume.Settled}+{volume.Spare} 超过卷长 {volume.Chapters}");
            }
        }
    }

    [Fact]
    public void NoSinglePlotEverSwallowsAWholeVolume()
    {
        WorkAllocationOptions options = new() { AskedChapters = 1000 };
        WorkAllocationPlan plan = WorkAllocation.Allocate(Many(20), options);

        foreach (WorkVolumePlan volume in plan.Volumes)
        {
            foreach (WorkChapterQuota quota in volume.Quotas.Where(quota => quota.Chapters > 0))
            {
                WorkPlotEvent plot = Many(20).Single(row => row.Id == quota.PlotId);
                int ceiling = (int)Math.Ceiling(WorkAllocation.Span(plot, options) * options.SpanCeiling);

                Assert.True(
                    quota.Chapters <= Math.Max(ceiling, 1),
                    $"{quota.PlotId} 拿到 {quota.Chapters} 章，超过它该有的 {ceiling}");
            }
        }
    }

    [Fact]
    public void TheChapterTotalAlwaysAddsUpAfterTheRewrite()
    {
        foreach (int chapters in new[] { 100, 224, 500, 1000 })
        {
            WorkAllocationPlan plan = WorkAllocation.Allocate(
                Many(30),
                new WorkAllocationOptions { AskedChapters = chapters });

            Assert.Equal(chapters, plan.Volumes.Sum(volume => volume.Chapters));
            Assert.DoesNotContain(
                WorkLedgerRules.AllocationChapterMismatch,
                plan.Faults.Select(issue => issue.RuleKey));
        }
    }

    private static WorkPlotEvent Plot(
        string id,
        string eventType,
        string storyline,
        string stage,
        int steps)
    {
        return new WorkPlotEvent(id, eventType, storyline, stage) { Steps = steps };
    }

    private static IReadOnlyList<WorkPlotEvent> Book()
    {
        return Many(24);
    }

    private static IReadOnlyList<WorkPlotEvent> Many(int count)
    {
        string[] stages = [.. WorkAllocation.Stages];
        string[] types =
        [
            WorkPlotFields.MainPlot,
            WorkPlotFields.SidePlot,
            WorkPlotFields.Transition,
            WorkPlotFields.ForeshadowSetup,
            WorkPlotFields.ForeshadowReveal
        ];

        List<WorkPlotEvent> events = [];

        for (int index = 0; index < count; index++)
        {
            events.Add(Plot(
                $"Plot-{index + 1:D4}",
                types[index % types.Length],
                index % 2 == 0 ? "主线" : "支线",
                stages[index % stages.Length],
                2 + (index % 6)));
        }

        return events;
    }
}
