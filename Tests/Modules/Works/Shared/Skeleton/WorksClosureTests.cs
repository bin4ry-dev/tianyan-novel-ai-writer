using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksClosureTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheScaleTableReachesEveryPlaceThatUsedToAskForANumber()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);
        fixture.Planning.Ask(work.Id);

        Assert.True(fixture.Scale.Chapters(work.Id) > 0, "总章没进规模表");
        Assert.True(fixture.Scale.Volumes(work.Id) > 0, "总卷没进规模表");

        foreach (string domainKey in WorkScale.Entities)
        {
            Assert.True(
                fixture.Scale.Wanted(work.Id, domainKey) > 0,
                $"{domainKey} 的推荐条数没进规模表");
        }

        Assert.Equal(
            fixture.Scale.Chapters(work.Id),
            fixture.Scale.Wanted(work.Id, WorkDomains.ChapterKey));

        WorkAllocationOptions framed = WorkAllocation.Framed(fixture.Scale.Read(work.Id)!.GroupKey);

        Assert.Equal(
            WorkScaleTable.Weights(WorkScaleTable.Group("Xuanhuan")),
            framed.Weights);
    }

    [Fact]
    public async Task TheOwningPlotWrittenAtSlotTimeIsTheSameOneTheRosterReadsBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        string hero = fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "主角")!.Id;
        string plot = fixture.Structure.Declare(work.Id, WorkDomains.PlotKey, "这条剧情")!.Id;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot,
            Only("Characters", JsonArray(hero)),
            token: Token);

        fixture.SetScale(work.Id, new WorkAllocationPlan(1, 100, [new WorkVolumePlan(1, 1, 100, [plot], [new WorkChapterQuota(plot, 100)])]));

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

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            Only(WorkChapterFields.OwningPlotField, JsonValue(plot)),
            token: Token);

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        Assert.Contains(
            hero,
            references.Roster(work.Id, chapter.Id).Wanted(WorkDomains.CharacterKey));
    }

    [Fact]
    public void TheQuotaStringSurvivesAFullRoundTripIncludingTheTransitionChapters()
    {
        WorkChapterQuota[] quotas =
        [
            new WorkChapterQuota("Plot-0001", 4),
            new WorkChapterQuota("Plot-0002", 3)
        ];

        string packed = WorkAllocationPlan.Quota(quotas, 5);

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal)
        {
            [WorkAllocationPlan.VolumesField] = JsonValue(1),
            [WorkAllocationPlan.ChaptersField] = JsonValue(12),
            [WorkAllocationPlan.RowsField] = Rows(packed)
        };

        WorkAllocationPlan read = WorkAllocationPlan.Read(fields);
        WorkVolumePlan volume = Assert.Single(read.Volumes);

        Assert.Equal(5, volume.Spare);
        Assert.Equal(7, volume.Settled);
        Assert.Equal(
            quotas.Select(quota => (quota.PlotId, quota.Chapters)),
            volume.Quotas.Select(quota => (quota.PlotId, quota.Chapters)));

        Assert.DoesNotContain(
            WorkAllocationPlan.SpareKey,
            volume.Quotas.Select(quota => quota.PlotId));
    }

    [Fact]
    public void EveryRuleKeyTheCodeRaisesIsDeclaredInTheRuleTable()
    {
        string[] raised =
        [
            WorkLedgerRules.ScaleUnplanned,
            WorkLedgerRules.ScaleUnframed,
            WorkLedgerRules.ScaleShortfall,
            WorkLedgerRules.PackagePlotUnplaced,
            WorkLedgerRules.PackageEntityUnused,
            WorkLedgerRules.ReferenceOffStage
        ];

        foreach (string key in raised)
        {
            WorkLedgerRule? rule = WorkLedgerRules.Find(key);

            Assert.NotNull(rule);

            AgentIssue issue = WorkLedgerRules.Issue(key, "甲", "1", "2", "3");

            Assert.NotEqual(key, WorkLedgerRules.Message(issue));
            Assert.False(string.IsNullOrWhiteSpace(WorkLedgerRules.Message(issue)), key);
        }
    }

    [Fact]
    public void TheWiredInFallbackIsExactlyTheMainstreamGroupSoThereIsNoSecondSource()
    {
        WorkScaleGroup mainstream = WorkScaleTable.Group(null);
        IReadOnlyDictionary<string, double> shares = WorkScaleTable.Shares(mainstream);

        foreach (string stage in WorkAllocation.Stages)
        {
            Assert.Equal(shares[stage], WorkAllocation.StageShares[stage], 6);
        }

        Assert.Equal(
            mainstream.Weights!.OrderBy(pair => pair.Key, StringComparer.Ordinal),
            WorkAllocation.Weights.OrderBy(pair => pair.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void TheOnlyThingThatBlocksPackagingIsAPlotWithNowhereToLive()
    {
        Assert.True(WorkLedgerRules.Blocks(WorkLedgerRules.PackagePlotUnplaced));

        Assert.All(
            new[]
            {
                WorkLedgerRules.PackageEntityUnused,
                WorkLedgerRules.ScaleShortfall,
                WorkLedgerRules.ScaleUnplanned,
                WorkLedgerRules.ScaleUnframed,
                WorkLedgerRules.ReferenceOffStage
            },
            key => Assert.False(WorkLedgerRules.Blocks(key), key));
    }

    [Fact]
    public async Task TheSealReportSaysSoWhenTheFrameCheckCouldNotRun()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(
            fixture.Seal.Before(work.Id, WorkDomains.OutlineKey).Unplanned,
            "没有规模表时该显式说明框架检查没做");

        fixture.Planner.Answer = new PlannerAnswer("Dushi", 500, true);
        fixture.Planning.Ask(work.Id);

        Assert.False(fixture.Seal.Before(work.Id, WorkDomains.OutlineKey).Unplanned);
    }

    [Fact]
    public async Task TheEntityShortfallOnlyRemindsAndNeverStopsTheSealFromConverging()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 800, true);
        fixture.Planning.Ask(work.Id);

        WorkSealReport report = fixture.Seal.Before(work.Id, WorkDomains.PlotKey);

        Assert.NotEmpty(report.Shortfalls);
        Assert.True(report.IsEmpty, "实体条数差距只提醒，不该让封口判成未收敛");
    }

    private static Dictionary<string, JsonElement> Only(string key, JsonElement value)
    {
        return new Dictionary<string, JsonElement>(StringComparer.Ordinal) { [key] = value };
    }

    private static JsonElement JsonValue(string value)
    {
        return global::TY.Framework.Common.Helpers.Json.JsonValues.Of(value);
    }

    private static JsonElement JsonValue(int value)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteNumberValue(value);
        }

        return global::TY.Framework.Common.Helpers.Json.JsonValues.Parse(buffer);
    }

    private static JsonElement JsonArray(params string[] values)
    {
        return global::TY.Framework.Common.Helpers.Json.JsonValues.Of(values);
    }

    private static JsonElement Rows(string packed)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStartObject();
            writer.WriteNumber("Number", 1);
            writer.WriteNumber("StartChapter", 1);
            writer.WriteNumber("EndChapter", 12);
            writer.WriteStartArray("Plots");
            writer.WriteStringValue("Plot-0001");
            writer.WriteStringValue("Plot-0002");
            writer.WriteEndArray();
            writer.WriteString("ChapterQuota", packed);
            writer.WriteEndObject();
            writer.WriteEndArray();
        }

        return global::TY.Framework.Common.Helpers.Json.JsonValues.Parse(buffer);
    }
}
