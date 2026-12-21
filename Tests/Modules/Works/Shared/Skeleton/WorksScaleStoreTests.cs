using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksScaleStoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThereIsNoScaleTableUntilTheAuthorConfirmsOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.Null(fixture.Scale.Read(work.Id));
        Assert.False(fixture.Scale.Planned(work.Id));
        Assert.False(fixture.Scale.Refused(work.Id));
        Assert.Equal(0, fixture.Scale.Chapters(work.Id));
        Assert.Equal(0, fixture.Scale.Volumes(work.Id));
        Assert.Equal(0, fixture.Scale.Wanted(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task ConfirmingWritesTheTableBesideTheWorkFileAndKeepsOneBackup()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);

        WorkPlanningResult first = fixture.Planning.Ask(work.Id);

        Assert.True(first.Confirmed);
        Assert.True(first.Planned);

        string path = fixture.Layout.ScaleFile(work.Id);

        Assert.True(File.Exists(path));
        Assert.Equal(
            Path.GetDirectoryName(fixture.Layout.WorkFile(work.Id)),
            Path.GetDirectoryName(path));

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 900, true);

        fixture.Planning.Ask(work.Id);

        Assert.True(File.Exists(path + ".bak"));
        Assert.Equal(900, fixture.Scale.Chapters(work.Id));
    }

    [Fact]
    public async Task TheStoredTableAnswersEveryQuestionTheLaterStepsAsk()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);

        fixture.Planning.Ask(work.Id);

        Assert.True(fixture.Scale.Planned(work.Id));
        Assert.Equal(800, fixture.Scale.Chapters(work.Id));
        Assert.True(fixture.Scale.Volumes(work.Id) > 0);
        Assert.Equal(800, fixture.Scale.Wanted(work.Id, WorkDomains.ChapterKey));

        foreach (string domainKey in WorkScale.Entities)
        {
            Assert.True(
                fixture.Scale.Wanted(work.Id, domainKey) > 0,
                $"{domainKey} 应该有推荐条数");
        }

        Assert.True(fixture.Scale.WantedPlots(work.Id, "Rising", WorkPlotFields.MainPlot) > 0);
    }

    [Fact]
    public async Task CancellingRecordsTheRefusalSoTheAutomaticPromptsStopAsking()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Cancels = true;

        WorkPlanningResult settled = fixture.Planning.Ask(work.Id);

        Assert.False(settled.Confirmed);
        Assert.True(fixture.Scale.Refused(work.Id));
        Assert.False(fixture.Scale.Planned(work.Id));
    }

    [Fact]
    public async Task ConfirmingAfterARefusalClearsIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Cancels = true;
        fixture.Planning.Ask(work.Id);

        Assert.True(fixture.Scale.Refused(work.Id));

        fixture.Planner.Cancels = false;
        fixture.Planner.Answer = new PlannerAnswer("Dushi", 500, false);
        fixture.Planning.Ask(work.Id);

        Assert.False(fixture.Scale.Refused(work.Id));
        Assert.True(fixture.Scale.Planned(work.Id));
    }

    [Fact]
    public async Task TheRemindedFlagOnlyFlipsOnce()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.False(fixture.Scale.Reminded(work.Id));

        fixture.Scale.Remind(work.Id);

        Assert.True(fixture.Scale.Reminded(work.Id));

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 500, true);
        fixture.Planning.Ask(work.Id);

        Assert.True(fixture.Scale.Reminded(work.Id), "确认规模不该把提醒过的标记抹掉");
    }

    [Fact]
    public async Task TheDialogIsAskedWithTheGenreTakenFromTheMaterialWhenTheAuthorSaidNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry material = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.MaterialKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.MaterialKey,
            material.Id,
            new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.MaterialGenreField] = WorkPlaceholders.Word("Kongbu")
            },
            token: Token);

        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 600, true);

        fixture.Planning.Ask(work.Id);

        PlannerRequest asked = Assert.Single(fixture.Planner.Asked);

        Assert.Equal("Kongbu", asked.ChoiceKey);
        Assert.Equal(WorkScaleTable.Chapters.Floor, asked.Floor);
        Assert.Equal(WorkScaleTable.Chapters.Ceiling, asked.Ceiling);
        Assert.Equal(26, asked.Choices.Count);
    }

    [Fact]
    public async Task TheDialogShowsEveryRowGroupedAndLetsChaptersAndBlueprintsDriveTheTotal()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);

        fixture.Planning.Ask(work.Id);

        PlannerShaped shaped = Assert.Single(fixture.Planner.Shaped);

        Assert.True(shaped.Feasible);
        Assert.True(shaped.Groups.Count >= 6);

        PlannerRow[] rows = [.. shaped.Groups.SelectMany(group => group.Rows)];

        Assert.True(rows.Single(row => row.Key == WorkDomains.OutlineKey).Locked, "大纲一本只有一份，应该锁住");

        Assert.All(
            new[] { WorkDomains.ChapterKey, WorkDomains.BlueprintKey },
            key =>
            {
                PlannerRow row = rows.Single(candidate => candidate.Key == key);

                Assert.True(row.Editable, $"{key} 应该能改");
                Assert.True(row.Primary, $"{key} 改的就是总章数");
                Assert.Equal(800, row.Value);
            });

        Assert.All(
            WorkScale.Entities,
            key => Assert.True(rows.Single(row => row.Key == key).Editable, $"{key} 应该能改"));

        Assert.All(
            rows.Where(row => row.Editable && !row.Primary),
            row => Assert.NotEqual(string.Empty, row.Summary));

        Assert.All(
            rows.Where(row => row.Key.Contains('.', StringComparison.Ordinal)
                && row.Key.EndsWith(WorkPlotFields.VolumeMain, StringComparison.Ordinal)),
            row => Assert.True(row.Locked, "卷主线一卷一条，不该让作者改"));
    }

    [Fact]
    public void EveryStageGroupLeadsWithALockedTotalThatEqualsItsOwnRows()
    {
        using WorksFixture fixture = new();

        PlannerShaped shaped = fixture.Planning.Shape(
            "Kongbu",
            100,
            new Dictionary<string, int>(StringComparer.Ordinal));

        PlannerGroup[] staged =
        [
            .. shaped.Groups.Where(group => group.Rows.Count > 0
                && WorkAllocation.Stages.Any(stage => group.Rows[0].Key == WorkPlanning.StageTotalKey(stage)))
        ];

        Assert.Equal(WorkAllocation.Stages.Count, staged.Length);

        foreach (PlannerGroup group in staged)
        {
            PlannerRow lead = group.Rows[0];

            Assert.True(lead.Locked);
            Assert.NotEqual(string.Empty, lead.Summary);
            Assert.Equal(
                lead.Value,
                group.Rows
                    .Skip(1)
                    .Where(row => !row.Key.EndsWith(WorkPlotFields.VolumeMain, StringComparison.Ordinal))
                    .Sum(row => row.Value));
        }

        Assert.Equal(20, staged.Sum(group => group.Rows[0].Value));
    }

    [Fact]
    public async Task PlotCountsSavedByTheOldPerTypeRuleAreNotReadBackAsTheAuthorsEdits()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string key = WorkScale.Keyed("Rising", WorkPlotFields.Transition);

        fixture.Planner.Edited = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [key] = 1,
            [WorkScale.Keyed("Rising", WorkPlotFields.SidePlot)] = 1
        };
        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 100, true) { Edited = fixture.Planner.Edited };

        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Equal(WorkScale.PlotsVersion, fixture.Scale.Read(work.Id)!.PlotsVersion);

        fixture.Planner.Answer = null;
        fixture.Planning.Ask(work.Id, totalChapters: 100);

        Assert.Equal(1, fixture.Planner.Asked[^1].InitialEdits.GetValueOrDefault(key));

        WorkScaleRecord stale = fixture.Scale.Read(work.Id)!;

        stale.PlotsVersion = 0;
        fixture.Store.Write(fixture.Layout.ScaleFile(work.Id), stale, WorksFixtureJson.Default.WorkScaleRecord);

        fixture.Planning.Ask(work.Id, totalChapters: 100);

        Assert.DoesNotContain(
            fixture.Planner.Asked[^1].InitialEdits.Keys,
            edited => edited.Contains('.', StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFiftyChapterBookIsSavedAsFiftyChaptersAndFiftyBlueprints()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 50, true);

        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);

        WorkScaleRecord record = fixture.Scale.Read(work.Id)!;

        Assert.Equal(50, record.TotalChapters);
        Assert.Equal(1, record.TotalVolumes);
        Assert.Equal(50, fixture.Scale.Wanted(work.Id, WorkDomains.ChapterKey));
        Assert.Equal(50, fixture.Scale.Wanted(work.Id, WorkDomains.BlueprintKey));

        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 50, true)
        {
            Edited = new Dictionary<string, int>(StringComparer.Ordinal) { [WorkScale.VolumesKey] = 2 }
        };

        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Equal(50, fixture.Scale.Chapters(work.Id));
        Assert.Equal(2, fixture.Scale.Volumes(work.Id));
    }

    [Fact]
    public async Task WithoutAConfirmedTotalTheDialogOpensEmptyAndNothingIsGuessedOrSaved()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkPlanningResult settled = fixture.Planning.Ask(work.Id, genreKey: "Dushi");

        PlannerRequest asked = Assert.Single(fixture.Planner.Asked);
        PlannerShaped shaped = Assert.Single(fixture.Planner.Shaped);

        Assert.Equal(0, asked.Value);
        Assert.False(shaped.Feasible);
        Assert.Empty(shaped.Groups);
        Assert.Equal(WorksPlanText.NoticeScaleChaptersMissing, shaped.Warning);
        Assert.False(settled.Confirmed);
        Assert.Equal(WorksPlanText.NoticeScaleChaptersMissing, settled.Notice);
        Assert.False(fixture.Scale.Planned(work.Id));
    }

    [Fact]
    public async Task MissingGenreNeverFallsBackToAnUnconfirmedGenre()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        fixture.Planner.Answer = new PlannerAnswer(string.Empty, 50, true);
        WorkPlanningResult result = fixture.Planning.Ask(work.Id);
        Assert.False(result.Confirmed);
        Assert.Equal(WorksPlanText.NoticeScaleGenreMissing, result.Notice);
        Assert.False(fixture.Scale.Planned(work.Id));
    }

    [Fact]
    public async Task ExplicitCountsEqualToOldRecommendationsSurviveAChangedTotal()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        fixture.Planner.Answer = new PlannerAnswer("Dushi", 100, true)
        {
            Edited = new Dictionary<string, int> { [WorkDomains.CharacterKey] = 18 }
        };
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        fixture.Planner.Answer = new PlannerAnswer("Dushi", 50, true);
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Equal(18, fixture.Scale.Wanted(work.Id, WorkDomains.CharacterKey));
        Assert.Equal(18, fixture.Planner.Asked[^1].InitialEdits[WorkDomains.CharacterKey]);
    }

    [Fact]
    public async Task ATotalOutsideTheSupportedRangeIsNamedInsteadOfBeingQuietlyClamped()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        int beyond = WorkScaleTable.Chapters.Ceiling + 1;

        fixture.Planner.Answer = new PlannerAnswer("Dushi", beyond, true);

        WorkPlanningResult settled = fixture.Planning.Ask(work.Id, totalChapters: beyond);

        Assert.False(settled.Confirmed);
        Assert.Equal(
            WorksPlanText.NoticeScaleChaptersRange(WorkScaleTable.Chapters.Floor, WorkScaleTable.Chapters.Ceiling),
            settled.Notice);
        Assert.False(fixture.Scale.Planned(work.Id));
    }

    [Fact]
    public async Task ReopeningTheDialogKeepsTheCountsTheAuthorChangedLastTime()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkScaleRow character = WorkScale.Plan(new WorkScaleAsk { GenreKey = "Dushi", TotalChapters = 500 })
            .Rows.Single(row => row.Key == WorkDomains.CharacterKey);

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 500, true)
        {
            Edited = new Dictionary<string, int>(StringComparer.Ordinal) { [WorkDomains.CharacterKey] = character.Ceiling }
        };

        fixture.Planning.Ask(work.Id);

        fixture.Planner.Answer = null;

        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);

        PlannerRequest reopened = fixture.Planner.Asked[^1];

        Assert.Equal(500, reopened.Value);
        Assert.Equal(character.Ceiling, reopened.InitialEdits[WorkDomains.CharacterKey]);
        Assert.Equal(character.Ceiling, fixture.Scale.Wanted(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task ConfirmingAnnouncesWhichGenerationModeTheAuthorPicked()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        List<WorkPlanningConfirmed> heard = [];

        fixture.Planning.Confirmed += heard.Add;

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 120, false);
        fixture.Planning.Ask(work.Id);

        fixture.Planner.Cancels = true;
        fixture.Planner.Answer = null;
        fixture.Planning.Ask(work.Id);

        WorkPlanningConfirmed confirmed = Assert.Single(heard);

        Assert.Equal(work.Id, confirmed.WorkId);
        Assert.False(confirmed.Planned);
    }

    [Fact]
    public async Task ClearingSavedPlotEditsSavesExactlyThePreview()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        string side = WorkScale.Keyed("Rising", WorkPlotFields.SidePlot);
        string main = WorkScale.Keyed("Rising", WorkPlotFields.MainPlot);
        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 100, true)
        {
            Edited = new Dictionary<string, int> { [side] = 4, [main] = 3 }
        };
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        fixture.Planner.Answer = null;
        fixture.Planner.Cleared = [side, main];
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        PlannerShaped preview = fixture.Planner.Shaped[^1];
        Assert.Equal(2, preview.Groups.SelectMany(group => group.Rows).Single(row => row.Key == side).Value);
        Assert.Equal(2, fixture.Scale.WantedPlots(work.Id, "Rising", WorkPlotFields.SidePlot));
        Assert.Equal(5, fixture.Scale.WantedPlots(work.Id, "Rising", WorkPlotFields.MainPlot));
    }

    [Fact]
    public async Task AParentMismatchCannotBeSavedEvenWhenAPlannerReturnsAnAnswer()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        fixture.Planner.Answer = new PlannerAnswer("Kongbu", 100, true)
        {
            Edited = new Dictionary<string, int> { [WorkScale.Keyed("Rising", WorkPlotFields.SidePlot)] = 4 }
        };
        Assert.False(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Null(fixture.Scale.Read(work.Id));
        Assert.Contains("11", fixture.Planner.Shaped[^1].Warning, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEditedRowSurvivesTheRoundTripIntoTheStoredTable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkScalePlan bare = WorkScale.Plan(new WorkScaleAsk
        {
            GenreKey = "Dushi",
            TotalChapters = 500,
            WordsPerChapter = 3500
        });

        WorkScaleRow before = bare.Rows.Single(row => row.Key == WorkDomains.CharacterKey);
        int wanted = before.Ceiling;

        fixture.Planner.Edited = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [WorkDomains.CharacterKey] = wanted
        };

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 500, true)
        {
            Edited = fixture.Planner.Edited
        };

        fixture.Planning.Ask(work.Id);

        Assert.Equal(wanted, fixture.Scale.Wanted(work.Id, WorkDomains.CharacterKey));
    }
}
