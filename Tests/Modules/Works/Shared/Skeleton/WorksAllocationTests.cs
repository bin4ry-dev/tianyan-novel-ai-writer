using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksAllocationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void NoPlotEventsMeansNothingToAllocateAndTheReasonIsSaidOutLoud()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate([]);

        Assert.False(plan.IsUsable);
        Assert.True(plan.Blocked);
        Assert.Equal(0, plan.TotalVolumes);
        Assert.NotEmpty(plan.Faults);
    }

    [Fact]
    public void TheWeightTableIsTheOneTheOutlineDocumentNames()
    {
        Assert.Equal(0, WorkAllocation.Weights[WorkPlotFields.VolumeMain]);
        Assert.Equal(4, WorkAllocation.Weights[WorkPlotFields.MainPlot]);
        Assert.Equal(2, WorkAllocation.Weights[WorkPlotFields.SidePlot]);
        Assert.Equal(1, WorkAllocation.Weights[WorkPlotFields.Transition]);
        Assert.Equal(1, WorkAllocation.Weights[WorkPlotFields.ForeshadowSetup]);
        Assert.Equal(2, WorkAllocation.Weights[WorkPlotFields.ForeshadowReveal]);

        Assert.Equal(
            WorkPlotFields.EventTypes.Select(choice => choice.Key),
            WorkAllocation.Weights.Keys);

        Assert.Equal(130, WorkAllocationOptions.DefaultChaptersPerVolume);
        Assert.Equal(2, WorkAllocationOptions.DefaultChaptersPerWeight);

        Assert.Equal(["Beginning", "Rising", "Climax", "Ending"], WorkAllocation.Stages);
        Assert.Equal(1, WorkAllocation.StageShares.Values.Sum(), 6);
    }

    [Fact]
    public void EveryVolumeIsAsLongAsTheCurveSaysAndTheyAddUpToTheTotal()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(Book());

        Assert.True(plan.IsUsable, Keys(plan));
        Assert.Equal(plan.TotalChapters, plan.Volumes.Sum(volume => volume.Chapters));
        Assert.Equal(plan.TotalVolumes, plan.Volumes.Count);

        Assert.True(
            plan.TotalVolumes * WorkAllocationOptions.DefaultChaptersPerVolume >= plan.TotalChapters,
            $"{plan.TotalVolumes} 卷装不下 {plan.TotalChapters} 章");
    }

    [Fact]
    public void TheFirstVolumeStartsAtChapterOneAndTheVolumesRunOnWithoutAGap()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(Book());

        Assert.Equal(1, plan.Volumes[0].StartChapter);

        for (int index = 1; index < plan.Volumes.Count; index++)
        {
            Assert.Equal(plan.Volumes[index - 1].EndChapter + 1, plan.Volumes[index].StartChapter);
        }

        Assert.Equal(plan.TotalChapters, plan.Volumes[^1].EndChapter);
    }

    [Fact]
    public void TheOpeningAndClosingVolumesComeInShorterThanTheMiddleOnes()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(Book());

        int middle = plan.Volumes[plan.Volumes.Count / 2].Chapters;

        Assert.True(plan.Volumes[0].Chapters <= middle, $"{plan.Volumes[0].Chapters} vs {middle}");
        Assert.True(plan.Volumes[^1].Chapters <= middle, $"{plan.Volumes[^1].Chapters} vs {middle}");
    }

    [Fact]
    public void EveryPlotEventLandsInExactlyOneVolume()
    {
        IReadOnlyList<WorkPlotEvent> events = Book();
        WorkAllocationPlan plan = WorkAllocation.Allocate(events);

        string[] placed = [.. plan.Volumes.SelectMany(volume => volume.Plots)];

        Assert.Equal(events.Count, placed.Length);
        Assert.Equal(events.Count, placed.Distinct(StringComparer.Ordinal).Count());

        foreach (WorkPlotEvent plot in events)
        {
            Assert.Contains(plot.Id, placed);
        }
    }

    [Fact]
    public void APrerequisiteAlwaysComesBeforeTheEventThatNeedsIt()
    {
        IReadOnlyList<WorkPlotEvent> events = Book();
        WorkAllocationPlan plan = WorkAllocation.Allocate(events);

        Dictionary<string, int> position = new(StringComparer.Ordinal);
        int cursor = 0;

        foreach (string id in plan.Volumes.SelectMany(volume => volume.Plots))
        {
            position[id] = cursor++;
        }

        foreach (WorkPlotEvent plot in events)
        {
            foreach (string required in plot.Prerequisites)
            {
                Assert.True(position[required] < position[plot.Id], $"{plot.Id} 排在 {required} 之前");
            }
        }
    }

    [Fact]
    public void ACycleInThePrerequisitesIsReportedInsteadOfSpinningForever()
    {
        WorkPlotEvent left = new("Plot-0001", WorkPlotFields.MainPlot, "主线", "Beginning")
        {
            Prerequisites = ["Plot-0002"]
        };

        WorkPlotEvent right = new("Plot-0002", WorkPlotFields.MainPlot, "主线", "Beginning")
        {
            Prerequisites = ["Plot-0001"]
        };

        WorkAllocationPlan plan = WorkAllocation.Allocate([left, right]);

        Assert.False(plan.IsUsable);
        Assert.True(plan.Blocked);
        Assert.NotEmpty(plan.Faults);
    }

    [Fact]
    public void EveryVolumeEndsOnItsHeaviestEvent()
    {
        WorkAllocationOptions options = new();
        IReadOnlyList<WorkPlotEvent> events = Book();
        WorkAllocationPlan plan = WorkAllocation.Allocate(events, options);

        Dictionary<string, WorkPlotEvent> byId = events.ToDictionary(plot => plot.Id, StringComparer.Ordinal);

        foreach (WorkVolumePlan volume in plan.Volumes)
        {
            int heaviest = volume.Plots.Max(id => WorkAllocation.Weight(byId[id], options));

            Assert.Equal(heaviest, WorkAllocation.Weight(byId[volume.Plots[^1]], options));
        }
    }

    [Fact]
    public void AVolumeThatCannotHoldItsEventsSaysSoWithoutMakingThePlanUnusable()
    {
        List<WorkPlotEvent> crowded =
        [
            .. Enumerable.Range(1, 40).Select(number => new WorkPlotEvent(
                WorkIdentity.Compose(WorkDomains.PlotKey, number),
                WorkPlotFields.MainPlot,
                "主线",
                "Beginning"))
        ];

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            crowded,
            new WorkAllocationOptions { AskedChapters = 20, AskedVolumes = 1 });
        WorkVolumePlan first = plan.Volumes[0];

        Assert.True(first.Plots.Count > first.Chapters, $"{first.Plots.Count} 条剧情压在 {first.Chapters} 章里");

        AgentIssue overload = Assert.Single(
            plan.Faults,
            issue => issue.RuleKey == WorkLedgerRules.AllocationTooManyPlots);

        Assert.Equal(
            [
                WorkAllocation.Count(first.Number),
                WorkAllocation.Count(first.Chapters),
                WorkAllocation.Count(first.Plots.Count)
            ],
            overload.Arguments);

        Assert.Equal(
            WorksLedgerText.NoticeAllocationTooManyPlots(
                WorkAllocation.Count(first.Number),
                WorkAllocation.Count(first.Chapters),
                WorkAllocation.Count(first.Plots.Count)),
            WorkLedgerRules.Message(overload));

        Assert.True(plan.IsUsable, Keys(plan));
        Assert.False(plan.Blocked);
        Assert.Equal(crowded.Count, plan.Volumes.Sum(volume => volume.Plots.Count));
    }

    [Fact]
    public void AVolumeWithoutAMainPlotEventIsAWarningNotABlocker()
    {
        List<WorkPlotEvent> quiet =
        [
            .. Enumerable.Range(1, 60).Select(number => new WorkPlotEvent(
                WorkIdentity.Compose(WorkDomains.PlotKey, number),
                WorkPlotFields.Transition,
                "过渡",
                "Beginning"))
        ];

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            quiet,
            new WorkAllocationOptions { ChaptersPerVolume = 200, ChaptersPerWeight = 1 });

        Assert.Contains(WorkLedgerRules.AllocationNoClimax, Rules(plan));
        Assert.True(plan.IsUsable, Keys(plan));
        Assert.False(plan.Blocked);
    }

    [Fact]
    public void EveryVolumeGetsAMainPlotWheneverItsStageHasAtLeastOneMainPlotPerVolume()
    {
        IReadOnlyList<WorkPlotEvent> events = EvenStages();
        Dictionary<string, WorkPlotEvent> byId = events.ToDictionary(row => row.Id, StringComparer.Ordinal);
        int mainsPerStage = events.Count(row => row.Stage == WorkAllocation.Stages[0]
            && row.EventType == WorkPlotFields.MainPlot);

        for (int asked = 4; asked <= 30; asked++)
        {
            WorkAllocationPlan plan = WorkAllocation.Allocate(
                events,
                WorkAllocation.Framed("Mainstream") with { AskedChapters = 40 * asked, AskedVolumes = asked });

            foreach (WorkVolumePlan volume in plan.Volumes)
            {
                Assert.Single(volume.Plots.Select(plot => byId[plot].Stage).Distinct(StringComparer.Ordinal));
            }

            foreach (IGrouping<string, WorkVolumePlan> stage in plan.Volumes
                .GroupBy(volume => byId[volume.Plots[0]].Stage, StringComparer.Ordinal))
            {
                if (mainsPerStage < stage.Count())
                {
                    continue;
                }

                int[] mainless =
                [
                    .. stage
                        .Where(volume => !volume.Plots.Any(plot => byId[plot].EventType == WorkPlotFields.MainPlot))
                        .Select(volume => volume.Number)
                ];

                Assert.True(
                    mainless.Length == 0,
                    $"{asked} 卷时 {stage.Key} 有 {mainsPerStage} 条主线撑 {stage.Count()} 卷，没有主线的卷：{string.Join("、", mainless)}");
            }
        }
    }

    [Fact]
    public void AStageWithFewerMainPlotsThanVolumesNamesEveryVolumeLeftWithoutOne()
    {
        IReadOnlyList<WorkPlotEvent> events = EvenStages();
        Dictionary<string, WorkPlotEvent> byId = events.ToDictionary(row => row.Id, StringComparer.Ordinal);

        WorkAllocationPlan plan = WorkAllocation.Allocate(
            events,
            WorkAllocation.Framed("Mainstream") with { AskedChapters = 800, AskedVolumes = 20 });

        string[] mainless =
        [
            .. plan.Volumes
                .Where(volume => !volume.Plots.Any(plot => byId[plot].EventType == WorkPlotFields.MainPlot))
                .Select(volume => volume.Number.ToString(System.Globalization.CultureInfo.InvariantCulture))
        ];

        string[] reported =
        [
            .. plan.Faults
                .Where(issue => issue.RuleKey == WorkLedgerRules.AllocationNoClimax)
                .Select(issue => issue.Arguments[0])
        ];

        Assert.NotEmpty(mainless);
        Assert.Equal(mainless, reported);
        Assert.DoesNotContain(WorkLedgerRules.AllocationEmptyVolume, Rules(plan));
        Assert.True(plan.IsUsable, Keys(plan));
    }

    [Fact]
    public void AnUnknownStageIsAWarningAndTheEventStillLandsInAVolume()
    {
        List<WorkPlotEvent> events = [.. Book()];

        WorkPlotEvent stray = new(
            WorkIdentity.Compose(WorkDomains.PlotKey, 9001),
            WorkPlotFields.MainPlot,
            "主线",
            "Nowhere");

        events.Add(stray);

        WorkAllocationPlan plan = WorkAllocation.Allocate(events);

        Assert.Contains(
            plan.Faults,
            issue => issue.RuleKey == WorkLedgerRules.AllocationUnknownStage
                && issue.Arguments.Contains(stray.Id));

        Assert.True(plan.IsUsable, Keys(plan));
        Assert.False(plan.Blocked);
        Assert.Contains(stray.Id, plan.Volumes.SelectMany(volume => volume.Plots));
        Assert.Equal(events.Count, plan.Volumes.Sum(volume => volume.Plots.Count));
    }

    [Fact]
    public void APrerequisiteThatSitsInALaterVolumeIsAWarningNotABlocker()
    {
        List<WorkPlotEvent> events = [.. Book()];
        WorkPlotEvent last = events[^1];

        events[1] = events[1] with { Prerequisites = [last.Id] };

        WorkAllocationPlan plan = WorkAllocation.Allocate(events);

        Assert.Contains(
            plan.Faults,
            issue => issue.RuleKey == WorkLedgerRules.AllocationOutOfOrder
                && issue.Arguments.Contains(events[1].Id)
                && issue.Arguments.Contains(last.Id));

        Assert.True(plan.IsUsable, Keys(plan));
        Assert.False(plan.Blocked);
    }

    [Fact]
    public void AForeshadowingEventTakesChaptersInsteadOfCountingAsSkeleton()
    {
        WorkPlotEvent setup = new(
            WorkIdentity.Compose(WorkDomains.PlotKey, 1),
            WorkPlotFields.ForeshadowSetup,
            "主线",
            "Beginning");

        WorkPlotEvent reveal = new(
            WorkIdentity.Compose(WorkDomains.PlotKey, 2),
            WorkPlotFields.ForeshadowReveal,
            "主线",
            "Ending");

        WorkPlotEvent spine = new(
            WorkIdentity.Compose(WorkDomains.PlotKey, 3),
            WorkPlotFields.VolumeMain,
            "卷线",
            "Beginning");

        WorkAllocationOptions options = new();
        WorkAllocationPlan plan = WorkAllocation.Allocate([setup, reveal, spine], options);

        Assert.True(WorkAllocation.Weight(setup, options) > 0);
        Assert.True(WorkAllocation.Weight(reveal, options) > 0);
        Assert.Equal(0, WorkAllocation.Weight(spine, options));

        IReadOnlyList<WorkChapterQuota> quotas = [.. plan.Volumes.SelectMany(volume => volume.Quotas)];

        Assert.True(quotas.Single(quota => quota.PlotId == setup.Id).Chapters > 0);
        Assert.True(quotas.Single(quota => quota.PlotId == reveal.Id).Chapters > 0);
        Assert.Equal(0, quotas.Single(quota => quota.PlotId == spine.Id).Chapters);
    }

    [Fact]
    public void ChapterQuotasSplitEachVolumeByWeightAndTheSkeletonEventsTakeNone()
    {
        WorkAllocationOptions options = new();
        IReadOnlyList<WorkPlotEvent> events = Book();
        WorkAllocationPlan plan = WorkAllocation.Allocate(events, options);

        Dictionary<string, WorkPlotEvent> byId = events.ToDictionary(plot => plot.Id, StringComparer.Ordinal);

        foreach (WorkVolumePlan volume in plan.Volumes)
        {
            Assert.Equal(volume.Chapters, volume.Quotas.Sum(quota => quota.Chapters));
            Assert.Equal(volume.Plots.Count, volume.Quotas.Count);

            foreach (WorkChapterQuota quota in volume.Quotas)
            {
                int weight = WorkAllocation.Weight(byId[quota.PlotId], options);

                if (weight == 0)
                {
                    Assert.Equal(0, quota.Chapters);

                    continue;
                }

                Assert.True(quota.Chapters >= 1, $"{quota.PlotId} 分到 {quota.Chapters} 章");
            }
        }
    }

    [Fact]
    public void TheSameInputAlwaysComesOutTheSameWay()
    {
        WorkAllocationPlan first = WorkAllocation.Allocate(Book());
        WorkAllocationPlan second = WorkAllocation.Allocate(Book());

        Assert.Equal(first.TotalVolumes, second.TotalVolumes);
        Assert.Equal(first.TotalChapters, second.TotalChapters);
        Assert.Equal(Shape(first), Shape(second));
    }

    private static IReadOnlyList<string> Rules(WorkAllocationPlan plan)
    {
        return [.. plan.Faults.Select(issue => issue.RuleKey)];
    }

    private static string Keys(WorkAllocationPlan plan)
    {
        return string.Join(" / ", Rules(plan));
    }

    private static IReadOnlyList<string> Shape(WorkAllocationPlan plan)
    {
        return
        [
            .. plan.Volumes.Select(volume => string.Join(
                "|",
                volume.Number,
                volume.StartChapter,
                volume.EndChapter,
                string.Join(",", volume.Plots),
                string.Join(",", volume.Quotas.Select(quota => quota.PlotId + ":" + quota.Chapters))))
        ];
    }

    [Fact]
    public void TuningTheTargetLengthMovesTheVolumeCountAndNothingElseInTheCode()
    {
        WorkAllocationPlan wide = WorkAllocation.Allocate(Book(), new WorkAllocationOptions { ChaptersPerVolume = 60 });
        WorkAllocationPlan narrow = WorkAllocation.Allocate(Book(), new WorkAllocationOptions { ChaptersPerVolume = 20 });

        Assert.Equal(wide.TotalChapters, narrow.TotalChapters);
        Assert.True(narrow.TotalVolumes > wide.TotalVolumes);
    }

    [Fact]
    public void AskingForATotalChapterCountOverridesWhatThePlotsWouldHaveAddedUpTo()
    {
        WorkAllocationPlan auto = WorkAllocation.Allocate(Book());
        WorkAllocationPlan asked = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 90 });

        Assert.True(asked.IsUsable, Keys(asked));
        Assert.NotEqual(auto.TotalChapters, asked.TotalChapters);
        Assert.Equal(90, asked.TotalChapters);
        Assert.Equal(90, asked.Volumes.Sum(volume => volume.Chapters));
        Assert.Equal(90, asked.Volumes[^1].EndChapter);
    }

    [Fact]
    public void AskingOnlyForChaptersDerivesOneVolumeForNinetyChaptersAtTheNewDefault()
    {
        WorkAllocationPlan asked = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 90 });

        Assert.Equal(1, asked.TotalVolumes);
        Assert.Single(asked.Volumes);

        Assert.Equal(
            asked.TotalVolumes,
            (int)Math.Ceiling(90.0 / WorkAllocationOptions.DefaultChaptersPerVolume));
    }

    [Fact]
    public void AskingForBothCountsTakesBothAndStillRunsOnWithoutAGap()
    {
        WorkAllocationPlan asked = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 100, AskedVolumes = 5 });

        Assert.True(asked.IsUsable, Keys(asked));
        Assert.Equal(100, asked.TotalChapters);
        Assert.Equal(5, asked.TotalVolumes);
        Assert.Equal(1, asked.Volumes[0].StartChapter);
        Assert.Equal(100, asked.Volumes[^1].EndChapter);

        for (int index = 1; index < asked.Volumes.Count; index++)
        {
            Assert.Equal(asked.Volumes[index - 1].EndChapter + 1, asked.Volumes[index].StartChapter);
        }
    }

    [Fact]
    public void AskingForMoreVolumesThanChaptersGetsTrimmedBackAndSaidOutLoud()
    {
        WorkAllocationPlan asked = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = 3, AskedVolumes = 9 });

        Assert.Contains(WorkLedgerRules.AllocationTooManyVolumes, Rules(asked));
        Assert.Equal(3, asked.TotalVolumes);
        Assert.Equal(3, asked.TotalChapters);
        Assert.DoesNotContain(WorkLedgerRules.AllocationChapterMismatch, Rules(asked));
    }

    [Fact]
    public void AskingForNothingLeavesTheAutomaticCountsExactlyWhereTheyWere()
    {
        WorkAllocationPlan bare = WorkAllocation.Allocate(Book());
        WorkAllocationPlan blank = WorkAllocation.Allocate(
            Book(),
            new WorkAllocationOptions { AskedChapters = null, AskedVolumes = null });

        Assert.Equal(bare.TotalChapters, blank.TotalChapters);
        Assert.Equal(bare.TotalVolumes, blank.TotalVolumes);
        Assert.Equal(Shape(bare), Shape(blank));
    }

    [Fact]
    public void TheVolumeLengthsAlwaysAddUpToTheTotalNoMatterWhatWasAskedFor()
    {
        foreach (int chapters in (int[])[1, 2, 3, 5, 8, 13, 40, 41, 97, 220])
        {
            WorkAllocationPlan asked = WorkAllocation.Allocate(
                Book(),
                new WorkAllocationOptions { AskedChapters = chapters });

            Assert.Equal(chapters, asked.Volumes.Sum(volume => volume.Chapters));
            Assert.Equal(chapters, asked.Volumes[^1].EndChapter);
            Assert.DoesNotContain(WorkLedgerRules.AllocationChapterMismatch, Rules(asked));
        }
    }

    [Fact]
    public void TheBaselineBookComesOutAtTwoVolumesAndTwoHundredAndTwentyChapters()
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(Book());

        Assert.True(plan.IsUsable, Keys(plan));
        Assert.Equal(47, Book().Count);
        Assert.Equal(2, plan.TotalVolumes);
        Assert.Equal(220, plan.TotalChapters);
        Assert.Equal(plan.TotalVolumes, plan.Volumes.Count);
        Assert.Equal(plan.TotalChapters, plan.Volumes.Sum(volume => volume.Chapters));
        Assert.Equal(plan.TotalVolumes, (int)Math.Ceiling(
            (double)plan.TotalChapters / WorkAllocationOptions.DefaultChaptersPerVolume));
        Assert.Equal(1, plan.Volumes[0].StartChapter);
        Assert.Equal(plan.TotalChapters, plan.Volumes[^1].EndChapter);
    }

    [Fact]
    public async Task ThePlanTheOutlineCarriesIsTheSamePlanTheCodeWorkedOut()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkAllocationPlan plan = WorkAllocation.Allocate(Book());
        fixture.SetScale(work.Id, plan);

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjection.Describe(plan)))
        {
            fields[key] = value;
        }

        WorkIndexEntry outline = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.OutlineKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(work.Id, WorkDomains.OutlineKey, outline.Id, fields, null, null, Token);

        WorkAllocationPlan read = WorkAllocationPlan.Read(
            await fixture.Entries.ReadAsync(work.Id, WorkDomains.OutlineKey, outline.Id, Token));

        Assert.True(read.IsUsable);
        Assert.Equal(plan.TotalVolumes, read.TotalVolumes);
        Assert.Equal(plan.TotalChapters, read.TotalChapters);
        Assert.Equal(
            plan.Volumes.Select(volume => volume.StartChapter),
            read.Volumes.Select(volume => volume.StartChapter));
        Assert.Equal(
            plan.Volumes.Select(volume => volume.EndChapter),
            read.Volumes.Select(volume => volume.EndChapter));
        Assert.Equal(
            plan.Volumes.Select(volume => volume.Plots.Count),
            read.Volumes.Select(volume => volume.Plots.Count));
        Assert.Equal(
            plan.Volumes.SelectMany(volume => volume.Quotas),
            read.Volumes.SelectMany(volume => volume.Quotas));
    }

    [Fact]
    public async Task NothingBuildsShellEntriesAheadOfTheAgents()
    {
        Assert.DoesNotContain(
            typeof(WorkStructure).GetMethods(),
            method => method.Name.Contains("Scaffold", StringComparison.Ordinal));

        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        IReadOnlyDictionary<string, IReadOnlyList<WorkIndexEntry>> snapshot =
            await fixture.Structure.SnapshotAsync(work.Id, Token);

        Assert.Empty(snapshot[WorkDomains.VolumeKey]);
        Assert.Empty(snapshot[WorkDomains.ChapterKey]);
        Assert.Empty(snapshot[WorkDomains.BlueprintKey]);
    }

    [Fact]
    public async Task AnUnusablePlanLeavesTheOutlineWithoutAnyStructure()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkAllocationPlan plan = WorkAllocation.Allocate([]);

        Assert.False(plan.IsUsable);
        Assert.DoesNotContain(
            WorkPlaceholders.Structure(WorkInjection.Describe(plan)),
            pair => pair.Key == WorkAllocationPlan.VolumesField);

        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey));
    }

    private static IReadOnlyList<WorkPlotEvent> EvenStages()
    {
        List<WorkPlotEvent> events = [];
        int id = 1;

        foreach (string stage in WorkAllocation.Stages)
        {
            for (int index = 0; index < 6; index++)
            {
                events.Add(new WorkPlotEvent($"Plot-{id++:D4}", WorkPlotFields.MainPlot, "主线", stage)
                {
                    Steps = 4
                });
            }

            for (int index = 0; index < 12; index++)
            {
                events.Add(new WorkPlotEvent(
                    $"Plot-{id++:D4}",
                    index % 2 == 0 ? WorkPlotFields.SidePlot : WorkPlotFields.Transition,
                    index % 3 == 0 ? "甲线" : "乙线",
                    stage)
                {
                    Steps = 3
                });
            }
        }

        return events;
    }

    private static IReadOnlyList<WorkPlotEvent> Book()
    {
        List<WorkPlotEvent> events = [];
        int number = 0;

        void Add(string type, string storyline, string stage, int count)
        {
            for (int index = 0; index < count; index++)
            {
                events.Add(new WorkPlotEvent(
                    WorkIdentity.Compose(WorkDomains.PlotKey, ++number),
                    type,
                    storyline,
                    stage));
            }
        }

        Add(WorkPlotFields.VolumeMain, "卷线", "Beginning", 1);
        Add(WorkPlotFields.MainPlot, "主线", "Beginning", 3);
        Add(WorkPlotFields.SidePlot, "支线甲", "Beginning", 2);
        Add(WorkPlotFields.Transition, "过渡", "Beginning", 2);

        Add(WorkPlotFields.VolumeMain, "卷线", "Rising", 3);
        Add(WorkPlotFields.MainPlot, "主线", "Rising", 8);
        Add(WorkPlotFields.SidePlot, "支线甲", "Rising", 5);
        Add(WorkPlotFields.SidePlot, "支线乙", "Rising", 4);
        Add(WorkPlotFields.Transition, "过渡", "Rising", 4);

        Add(WorkPlotFields.VolumeMain, "卷线", "Climax", 1);
        Add(WorkPlotFields.MainPlot, "主线", "Climax", 4);
        Add(WorkPlotFields.SidePlot, "支线乙", "Climax", 3);
        Add(WorkPlotFields.Transition, "过渡", "Climax", 1);

        Add(WorkPlotFields.VolumeMain, "卷线", "Ending", 1);
        Add(WorkPlotFields.MainPlot, "主线", "Ending", 3);
        Add(WorkPlotFields.SidePlot, "支线甲", "Ending", 1);
        Add(WorkPlotFields.Transition, "过渡", "Ending", 1);

        return events;
    }
}
