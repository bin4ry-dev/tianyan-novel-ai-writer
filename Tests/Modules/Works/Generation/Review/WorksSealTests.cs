using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSealTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ABlankReverseRowIsFoundAndTheFilledOneIsNot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "师徒", "周正教他规矩"));

        WorkBlankRow blank = Assert.Single(fixture.Seal.Blanks(work.Id));

        Assert.Equal(WorkDomains.CharacterKey, blank.DomainKey);
        Assert.Equal(zhou, blank.EntryId);
        Assert.Equal("Relations", blank.FieldKey);
        Assert.Equal(yang, blank.TargetId);
        Assert.Equal("杨间", blank.TargetTitle);

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"));

        Assert.Empty(fixture.Seal.Blanks(work.Id));
    }

    [Fact]
    public async Task AFactionCellWithoutAWordInTheRelationNotesIsFound()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string left = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");
        string right = await Entry(fixture, work.Id, WorkDomains.FactionKey, "七层楼");

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.FactionKey,
            left,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Competitors"] = JsonValues.Of([right]),
                ["RelationNotes"] = JsonValues.Of("和七层楼互相要用又互相看不起")
            },
            token: Token);

        WorkBlankRow blank = Assert.Single(fixture.Seal.Blanks(work.Id));

        Assert.Equal(right, blank.EntryId);
        Assert.Equal("RelationNotes", blank.FieldKey);
        Assert.Equal(left, blank.TargetId);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.FactionKey,
            right,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["RelationNotes"] = JsonValues.Of("静默处封区要征用楼里的土蜡")
            },
            token: Token);

        Assert.Empty(fixture.Seal.Blanks(work.Id));
    }

    [Fact]
    public async Task AnEntityInNoPlotIsUncoveredUnlessItIsAnExtraOrMarkedBackground()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string used = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string idle = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        string extra = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "路人甲", WorkSeal.ExtraCategory);
        string faction = await Entry(fixture, work.Id, WorkDomains.FactionKey, "静默处");

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            "Rising",
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = JsonValues.Of([used])
            },
            token: Token);

        IReadOnlyList<WorkUncovered> uncovered = fixture.Seal.Uncovered(work.Id);

        Assert.Equal([idle, faction], uncovered.Select(row => row.EntryId));
        Assert.DoesNotContain(extra, uncovered.Select(row => row.EntryId));

        fixture.Storage.Mutate(work.Id, WorkDomains.CharacterKey, entries =>
        {
            entries.First(entry => entry.Id == idle).Background = true;

            return true;
        });

        Assert.Equal([faction], fixture.Seal.Uncovered(work.Id).Select(row => row.EntryId));
    }

    [Fact]
    public async Task OnlyContentChangesBumpTheRevision()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        int before = Revision(fixture, work.Id, WorkDomains.CharacterKey, zhou);

        await Relate(fixture, work.Id, yang, (zhou, "师徒", "周正教他规矩"));

        Assert.Equal(before, Revision(fixture, work.Id, WorkDomains.CharacterKey, zhou));
        Assert.True(Revision(fixture, work.Id, WorkDomains.CharacterKey, yang) > before);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            zhou,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Appearance"] = JsonValues.Of("背有点驼，穿深灰外勤夹克")
            },
            token: Token);

        Assert.True(Revision(fixture, work.Id, WorkDomains.CharacterKey, zhou) > before);
    }

    [Fact]
    public async Task AnUpstreamWrittenAfterTheDownstreamSettledIsReportedLagging()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.WorldKey, "旧规则");
        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        fixture.Watermarks.SettleAll(work.Id);

        Assert.Empty(fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey));

        string added = await Entry(fixture, work.Id, WorkDomains.WorldKey, "新规则");

        WorkLagging lagging = Assert.Single(
            fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey),
            row => row.UpstreamKey == WorkDomains.WorldKey);

        Assert.Equal([added], lagging.EntryIds);

        fixture.Watermarks.SettleAll(work.Id);

        Assert.Empty(fixture.Watermarks.Lagging(work.Id, WorkDomains.CharacterKey));
    }

    [Fact]
    public async Task TheSealBuildsOneCallPerLaggingDomainAndOnePerBlankOwner()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "师徒", "周正教他规矩"));

        WorkSealReport report = fixture.Seal.Before(work.Id, WorkDomains.PlotKey);

        Assert.NotEmpty(report.Blanks);
        Assert.Empty(report.Uncovered);

        IReadOnlyList<WorkSealCall> calls = WorkSealing.Calls(report);

        WorkSealCall filling = Assert.Single(
            calls,
            call => WorkSealing.Patching(call.Arguments));

        Assert.Equal(WorkDomains.CharacterKey, filling.DomainKey);
        Assert.Equal(WorkSealKind.Filling, filling.Kind);
        Assert.True(filling.Arguments.TryGetProperty(WorkArguments.Blanks, out JsonElement blanks));
        Assert.Equal(1, blanks.GetArrayLength());
        Assert.False(filling.Arguments.TryGetProperty(WorkArguments.Count, out _));
        Assert.False(filling.Arguments.TryGetProperty(WorkArguments.Query, out _));
        Assert.Equal([zhou], filling.Touched);
        Assert.Equal(["Relations"], filling.Fields);
    }

    [Fact]
    public async Task TheSealReportsUncoveredOnlyBeforeTheOutline()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        Assert.Empty(fixture.Seal.Before(work.Id, WorkDomains.PlotKey).Uncovered);
        Assert.NotEmpty(fixture.Seal.Before(work.Id, WorkDomains.OutlineKey).Uncovered);
        Assert.True(fixture.Seal.Before(work.Id, WorkDomains.CharacterKey).IsEmpty);
    }

    [Fact]
    public async Task APlotPoolTheFrameCannotTakeIsReportedBlockedAndKeepsTheSealFromConverging()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await fixture.AllocateAsync(work.Id, 8, Token);

        Assert.Empty(fixture.Seal.Blocked(work.Id));
        Assert.True(fixture.Seal.Before(work.Id, WorkDomains.OutlineKey).Blocked.Count == 0);

        IReadOnlyList<WorkIndexEntry> plots = fixture.Storage.Entries(work.Id, WorkDomains.PlotKey);

        WorkIndexEntry[] paired =
        [
            .. plots
                .GroupBy(entry => entry.CategoryKey, StringComparer.Ordinal)
                .First(group => group.Count() > 1)
                .Take(2)
        ];

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            paired[0].Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Prerequisites"] = JsonValues.Of([paired[1].Id])
            },
            token: Token);

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            paired[1].Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Prerequisites"] = JsonValues.Of([paired[0].Id])
            },
            token: Token);

        IReadOnlyList<AgentIssue> blocked = fixture.Seal.Blocked(work.Id);

        Assert.NotEmpty(blocked);
        Assert.All(blocked, issue => Assert.True(WorkLedgerRules.Blocks(issue.RuleKey)));
        Assert.All(blocked, issue => Assert.NotEqual(issue.RuleKey, WorkLedgerRules.Message(issue)));

        WorkSealReport report = fixture.Seal.Before(work.Id, WorkDomains.OutlineKey);

        Assert.NotEmpty(report.Blocked);
        Assert.False(report.IsEmpty);

        Assert.Empty(fixture.Seal.Before(work.Id, WorkDomains.PlotKey).Blocked);
    }

    [Fact]
    public async Task ABlockedFrameNeverTurnsIntoARepairCallBecauseNoModelCanFixIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");

        WorkSealReport report = new([], [], []) { Blocked = [WorkLedgerRules.Issue(WorkLedgerRules.AllocationNoPlots)] };

        Assert.False(report.IsEmpty);
        Assert.Empty(WorkSealing.Calls(report));
    }

    [Fact]
    public async Task AWantedCharacterBecomesARealEntryLinkedBackIntoThePlotAndTheRequestIsCleared()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            "Rising",
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkPlotFields.Wanted] = Asked(("周长老", "师门长老", "把主角逐出师门的人"))
            },
            token: Token);

        WorkWanted wanted = Wanted(fixture);

        Assert.Equal("周长老", Assert.Single(wanted.Asked(work.Id)).Name);

        WorkWantedResult built = await wanted.BuildAsync(work.Id, Token);

        Assert.Equal(1, built.Built);
        Assert.Equal(1, built.Linked);

        WorkIndexEntry created = Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        Assert.Equal("周长老", created.Title);

        IReadOnlyDictionary<string, JsonElement> fields = fixture.Entries.Read(
            work.Id,
            WorkDomains.CharacterKey,
            created.Id);

        Assert.Equal("师门长老", fields["Identity"].GetString());

        IReadOnlyDictionary<string, JsonElement> after = fixture.Entries.Read(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id);

        Assert.Equal([created.Id], WorkMerge.Words(after["Characters"]));
        Assert.Empty(after[WorkPlotFields.Wanted].EnumerateArray());
        Assert.Empty(wanted.Asked(work.Id));
    }

    [Fact]
    public async Task AWantedCharacterWhoAlreadyHasAnEntryIsLinkedInsteadOfBuiltTwice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周长老");

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            "Rising",
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkPlotFields.Wanted] = Asked(
                    ("周长老", "师门长老", "已经有条目了"),
                    ("方镜", "旧案同僚", "还没有条目"))
            },
            token: Token);

        WorkWantedResult built = await Wanted(fixture).BuildAsync(work.Id, Token);

        Assert.Equal(1, built.Built);

        IReadOnlyList<WorkIndexEntry> characters = fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(2, characters.Count);
        Assert.Single(characters, entry => entry.Title == "周长老");

        string fang = characters.Single(entry => entry.Title == "方镜").Id;

        IReadOnlyDictionary<string, JsonElement> after = fixture.Entries.Read(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id);

        Assert.Equal([zhou, fang], WorkMerge.Words(after["Characters"]));
    }

    [Fact]
    public async Task AWantedRowWithNoNameIsIgnoredSoABlankTableNeverBuildsAnything()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            "Rising",
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkPlotFields.Wanted] = Asked((string.Empty, "没名字", "不该建"), ("   ", string.Empty, string.Empty))
            },
            token: Token);

        Assert.Empty(Wanted(fixture).Asked(work.Id));
        Assert.True((await Wanted(fixture).BuildAsync(work.Id, Token)).IsEmpty);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
    }

    private static WorkWanted Wanted(WorksFixture fixture)
    {
        return new WorkWanted(
            fixture.Storage,
            fixture.Structure,
            fixture.Entries,
            new RecordingLogger<WorkWanted>());
    }

    private static JsonElement Asked(params (string Name, string Standing, string Note)[] rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach ((string name, string standing, string note) in rows)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkPlotFields.WantedName, name);
                writer.WriteString(WorkPlotFields.WantedStanding, standing);
                writer.WriteString(WorkPlotFields.WantedNote, note);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    [Fact]
    public async Task APatchCallFillsOnlyTheAskedCellsAndKeepsTheRestOfTheRow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");
        string fang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "方镜");

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"), (fang, "旧案", "三年前那场工单"));

        await Relate(
            fixture,
            work.Id,
            yang,
            (zhou, string.Empty, string.Empty),
            (string.Empty, string.Empty, string.Empty));

        Assert.Equal([zhou, string.Empty], Targets(fixture, work.Id, yang));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            new WorkEntryDraft(
                yang,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    ["Relations"] = Rows((zhou, "师徒／引路人", "周正是第一个肯教他规矩的人"))
                })
            {
                Patch = true
            },
            Token);

        List<JsonElement> rows =
        [
            .. fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang)["Relations"].EnumerateArray()
        ];

        Assert.Equal(2, rows.Count);
        Assert.Equal(zhou, rows[0].GetProperty("Target").GetString());
        Assert.Equal("师徒／引路人", rows[0].GetProperty("Type").GetString());
        Assert.Equal("周正是第一个肯教他规矩的人", rows[0].GetProperty("Note").GetString());
        Assert.Equal(string.Empty, rows[1].GetProperty("Type").GetString());
    }

    [Fact]
    public async Task APatchCallNeverRenamesTheEntryAndNeverSpreadsADeletion()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "杨间");
        string zhou = await Entry(fixture, work.Id, WorkDomains.CharacterKey, "周正");

        await Relate(fixture, work.Id, zhou, (yang, "师徒", "他把杨间当最后一个能带出去的人"));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            new WorkEntryDraft(
                yang,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["Relations"] = Rows() })
            {
                Title = "改不掉的名字",
                Patch = true
            },
            Token);

        Assert.Equal("杨间", fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)
            .First(entry => entry.Id == yang).Title);

        Assert.Equal([yang], Targets(fixture, work.Id, zhou));
    }

    private static async Task<string> Entry(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string title,
        string? categoryKey = null)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            domainKey,
            null,
            categoryKey,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            domainKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            title,
            categoryKey,
            Token);

        return entry.Id;
    }

    private static async Task Relate(
        WorksFixture fixture,
        string workId,
        string holderId,
        params (string Target, string Type, string Note)[] rows)
    {
        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.CharacterKey,
            holderId,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["Relations"] = Rows(rows) },
            token: Token);
    }

    private static JsonElement Rows(params (string Target, string Type, string Note)[] rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach ((string target, string type, string note) in rows)
            {
                writer.WriteStartObject();
                writer.WriteString("Target", target);
                writer.WriteString("Type", type);
                writer.WriteString("Emotion", string.Empty);
                writer.WriteString("Note", note);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static int Revision(WorksFixture fixture, string workId, string domainKey, string entryId)
    {
        return fixture.Storage.Entries(workId, domainKey).First(entry => entry.Id == entryId).Revision;
    }

    private static IReadOnlyList<string> Targets(WorksFixture fixture, string workId, string entryId)
    {
        IReadOnlyDictionary<string, JsonElement> fields = fixture.Entries.Read(
            workId,
            WorkDomains.CharacterKey,
            entryId);

        if (!fields.TryGetValue("Relations", out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(row => row.ValueKind == JsonValueKind.Object && row.TryGetProperty("Target", out _))
                .Select(row => row.GetProperty("Target").GetString() ?? string.Empty)
        ];
    }
}
