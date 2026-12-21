using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRosterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheRosterNarrowsToThePeopleThisVolumesPlotsActuallyUse()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        WorkReferenceGroup cast = Cast(fixture, staged, WorkDomains.CharacterKey);

        Assert.Contains(staged.Here, cast.Items.Select(item => item.Id));
        Assert.DoesNotContain(staged.Elsewhere, cast.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task AnEntityInNoPlotAtAllStaysOutOfTheRoster()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        WorkReferenceGroup cast = Cast(fixture, staged, WorkDomains.CharacterKey);

        Assert.DoesNotContain(staged.Loose, cast.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task AnUnpaidForeshadowFromAnEarlierVolumeIsCarriedInAndMarkedOwed()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        WorkReferenceGroup cast = Cast(fixture, staged, WorkDomains.CharacterKey);

        Assert.Contains(staged.Owed, cast.Items.Select(item => item.Id));
        Assert.Contains(staged.Owed, cast.Owed);
        Assert.DoesNotContain(staged.Here, cast.Owed);
    }

    [Fact]
    public async Task ThePaidOffForeshadowIsNotCarriedAnyMore()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        await Write(
            fixture,
            staged.WorkId,
            WorkDomains.PlotKey,
            staged.Reveal,
            ("EventType", WorkPlotFields.ForeshadowReveal),
            ("Prerequisites", staged.OwedPlot));

        WorkReferenceGroup cast = Cast(fixture, staged, WorkDomains.CharacterKey);

        Assert.DoesNotContain(staged.Owed, cast.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task TheOwedMarkReachesTheModelThroughTheRosterJson()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        JsonElement json = WorkReferences.Json(
        [
            Cast(fixture, staged, WorkDomains.CharacterKey)
        ]);

        JsonElement rows = json.GetProperty(WorkDomains.CharacterKey);

        JsonElement owed = rows
            .EnumerateArray()
            .Single(row => row.GetProperty("id").GetString() == staged.Owed);

        Assert.True(owed.GetProperty("owed").GetBoolean());

        JsonElement here = rows
            .EnumerateArray()
            .Single(row => row.GetProperty("id").GetString() == staged.Here);

        Assert.False(here.TryGetProperty("owed", out _));
    }

    [Fact]
    public async Task AChapterWithNoOwningPlotFallsBackToTheWholeBookRoster()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        fixture.SetScale(staged.WorkId, new WorkAllocationPlan(1, 100, [new WorkVolumePlan(1, 1, 100, [], []) { Spare = 100 }]));

        WorkReferenceGroup cast = Cast(fixture, staged, WorkDomains.CharacterKey);

        Assert.Contains(staged.Elsewhere, cast.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task BringingSomeoneOnStageWhoIsNotInAnyPlotOfThisVolumeIsCaught()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        IReadOnlyList<AgentIssue> issues = Review(fixture, staged, staged.Elsewhere);

        AgentIssue caught = Assert.Single(issues);

        Assert.Equal(WorkLedgerRules.ReferenceOffStage, caught.RuleKey);
        Assert.NotEqual(caught.RuleKey, WorkLedgerRules.Message(caught));
    }

    [Fact]
    public async Task UsingSomeoneFromThisVolumesPlotsPassesAndSoDoesTheCarriedOne()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        Assert.Empty(Review(fixture, staged, staged.Here));
        Assert.Empty(Review(fixture, staged, staged.Owed));
    }

    [Fact]
    public async Task AnExtraIsLetThroughWithoutBelongingToAnyPlot()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        Assert.Empty(Review(fixture, staged, staged.Spear));
    }

    [Fact]
    public async Task SeveralChaptersAndFieldsReportEveryStrangerInTheOrderTheyWereWritten()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        string lone = fixture.Structure.Declare(staged.WorkId, WorkDomains.FactionKey, "孤立势力")!.Id;

        WorkCastReview review = new(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            fixture.Storage,
            fixture.Entries,
            new WorkReferences(fixture.Storage, fixture.EntityVectors, fixture.Entries));

        IReadOnlyList<AgentIssue> issues = review.Run(new AgentDomainCall(staged.WorkId, WorkDomains.ChapterKey)
        {
            ScopeId = staged.Volume,
            Generated = Produced(
                ("甲章", new (string, string[])[]
                {
                    ("Characters", new[] { staged.Elsewhere, staged.Here, staged.Spear }),
                    ("Factions", new[] { lone, staged.Backdrop })
                }),
                ("乙章", new (string, string[])[]
                {
                    ("Characters", new[] { staged.Owed, staged.Loose, staged.Elsewhere })
                }))
        });

        (string, string)[] expected =
        [
            ("甲章", "别卷的人"),
            ("甲章", "孤立势力"),
            ("乙章", "谁都没用的人"),
            ("乙章", "别卷的人")
        ];

        Assert.All(issues, issue => Assert.Equal(WorkLedgerRules.ReferenceOffStage, issue.RuleKey));
        Assert.Equal(expected, issues.Select(issue => (issue.Arguments[0], issue.Arguments[1])));
    }

    [Fact]
    public async Task ABackgroundFactionIsLetThroughTheSameWay()
    {
        using WorksFixture fixture = new();

        Staged staged = await StageAsync(fixture);

        Assert.Empty(Review(fixture, staged, staged.Backdrop, "Factions"));
    }

    private static WorkReferenceGroup Cast(WorksFixture fixture, Staged staged, string domainKey)
    {
        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        return references
            .Upto(
                staged.WorkId,
                WorkDomains.BlueprintKey,
                staged.Chapter,
                [],
                string.Empty,
                [])
            .Single(group => group.DomainKey == domainKey);
    }

    private static IReadOnlyList<AgentIssue> Review(
        WorksFixture fixture,
        Staged staged,
        string entryId,
        string field = "Characters")
    {
        WorkCastReview review = new(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            fixture.Storage,
            fixture.Entries,
            new WorkReferences(fixture.Storage, fixture.EntityVectors, fixture.Entries));

        return review.Run(new AgentDomainCall(staged.WorkId, WorkDomains.ChapterKey)
        {
            ScopeId = staged.Volume,
            Generated = Produced(staged.Chapter, field, entryId)
        });
    }

    private static async Task<Staged> StageAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        string here = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "本卷的人")!.Id;
        string elsewhere = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "别卷的人")!.Id;
        string owed = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "挂着账的人")!.Id;
        string loose = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "谁都没用的人")!.Id;

        WorkIndexEntry spear = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "路人甲")!;
        WorkIndexEntry backdrop = fixture.Structure.Declare(work.Id, WorkDomains.FactionKey, "远景势力")!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            spear.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            null,
            WorkSeal.ExtraCategory,
            Token);

        fixture.Storage.Mutate(work.Id, WorkDomains.FactionKey, rows =>
        {
            rows.First(row => row.Id == backdrop.Id).Background = true;

            return true;
        });

        string herePlot = fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "本卷剧情")!.Id;
        string awayPlot = fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "别卷剧情")!.Id;
        string owedPlot = fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "埋着的伏笔")!.Id;
        string revealPlot = fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "回收那一条")!.Id;

        await Write(fixture, work.Id, WorkDomains.PlotKey, herePlot, ("Characters", here));
        await Write(fixture, work.Id, WorkDomains.PlotKey, awayPlot, ("Characters", elsewhere));

        await Write(
            fixture,
            work.Id,
            WorkDomains.PlotKey,
            owedPlot,
            ("EventType", WorkPlotFields.ForeshadowSetup),
            ("Characters", owed));

        fixture.SetScale(work.Id, new WorkAllocationPlan(1, 100, [new WorkVolumePlan(1, 1, 100, [herePlot], [new WorkChapterQuota(herePlot, 100)])]));

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        await Write(fixture, work.Id, WorkDomains.ChapterKey, chapter.Id, (WorkChapterFields.OwningPlotField, herePlot));

        return new Staged(
            work.Id,
            volume.Id,
            chapter.Id,
            here,
            elsewhere,
            owed,
            loose,
            spear.Id,
            backdrop.Id,
            owedPlot,
            revealPlot);
    }

    private static async Task Write(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        params (string Field, string Value)[] pairs)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string field, string value) in pairs)
        {
            fields[field] = field is "Characters" or "Factions" or "Places" or "Prerequisites"
                ? JsonValues.Of(value.Length > 0 ? [value] : [])
                : JsonValues.Of(value);
        }

        await fixture.Entries.WriteAsync(workId, domainKey, entryId, fields, token: Token);
    }

    private static JsonElement Produced(params (string Title, (string Field, string[] Ids)[] Fields)[] chapters)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(WorkArguments.Entries);

            foreach ((string title, (string Field, string[] Ids)[] fields) in chapters)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkArguments.Title, title);

                foreach ((string field, string[] ids) in fields)
                {
                    writer.WriteStartArray(field);

                    foreach (string id in ids)
                    {
                        writer.WriteStringValue(id);
                    }

                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return JsonValues.Parse(buffer);
    }

    private static JsonElement Produced(string chapterId, string field, string entryId)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(WorkArguments.Entries);
            writer.WriteStartObject();
            writer.WriteString(WorkArguments.Entry, chapterId);
            writer.WriteString(WorkArguments.Title, "这一章");
            writer.WriteStartArray(field);
            writer.WriteStringValue(entryId);
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return JsonValues.Parse(buffer);
    }

    private sealed record Staged(
        string WorkId,
        string Volume,
        string Chapter,
        string Here,
        string Elsewhere,
        string Owed,
        string Loose,
        string Spear,
        string Backdrop,
        string OwedPlot,
        string Reveal);
}
