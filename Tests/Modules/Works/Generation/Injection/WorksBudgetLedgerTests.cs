using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksBudgetLedgerTests
{
    private const string Hero = "Character-0001";

    private const string Stranger = "Character-0002";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void AnEntityThisChapterDoesNotTouchGetsOneLineWhileTheCastKeepsItsRecentChapters()
    {
        List<WorkLedgerEntry> rows = [];

        for (int number = 1; number <= 80; number++)
        {
            rows.Add(Row(number, ("Character", Hero), ("Mood", "心绪" + number)));
            rows.Add(Row(number, ("Character", Stranger), ("Mood", "旁观" + number)));
        }

        string ledger = Region(Render(Source(81, (WorkLedger.CharacterStatesKey, [.. rows]))).Baseline);
        int floor = 81 - WorkLedgerThresholds.LedgerRecentChapters + 1;

        Assert.Equal(1, Marked(ledger, Stranger));
        Assert.Contains("旁观80", ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("旁观79", ledger, StringComparison.Ordinal);

        Assert.Equal(1 + (80 - floor + 1), Marked(ledger, Hero));
        Assert.Contains("心绪" + floor, ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("心绪" + (floor - 1), ledger, StringComparison.Ordinal);
        Assert.Contains(Labels().LedgerRecent!, ledger, StringComparison.Ordinal);
    }

    [Fact]
    public void ACriticalTurnOutsideTheWindowStaysPinnedWhileAnOrdinaryOneDropsOut()
    {
        List<WorkLedgerEntry> rows =
        [
            Row(5, ("Character", Hero), (WorkLedger.KeyEventField, "破境筑基"), (WorkLedger.ImportanceField, "Critical")),
            Row(6, ("Character", Hero), (WorkLedger.KeyEventField, "平常一日"), (WorkLedger.ImportanceField, "Normal"))
        ];

        for (int number = 60; number <= 70; number++)
        {
            rows.Add(Row(number, ("Character", Hero), ("Mood", "心绪" + number)));
        }

        string ledger = Region(Render(Source(71, (WorkLedger.CharacterStatesKey, [.. rows]))).Baseline);

        Assert.Contains("破境筑基", ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("平常一日", ledger, StringComparison.Ordinal);
        Assert.Contains("心绪60", ledger, StringComparison.Ordinal);
    }

    [Fact]
    public void PlotPointsKeepTheirRecentChaptersAndTheTimelineAlwaysKeepsItsLatestRow()
    {
        List<WorkLedgerEntry> plots = [];

        for (int number = 1; number <= 80; number++)
        {
            plots.Add(Row(number, ("Context", "节点" + number)));
        }

        string ledger = Region(Render(Source(
            81,
            (WorkLedger.PlotPointsKey, [.. plots]),
            (WorkLedger.TimelineKey, [Row(3, ("Period", "开元三年"))]))).Baseline);

        int floor = 81 - WorkLedgerThresholds.LedgerRecentChapters + 1;

        Assert.Contains("节点" + floor, ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("节点" + (floor - 1), ledger, StringComparison.Ordinal);
        Assert.Contains("开元三年", ledger, StringComparison.Ordinal);
    }

    [Fact]
    public void AResolvedConflictKeepsOnlyItsOutcomeAndAnOpenPledgeKeepsItsTerms()
    {
        string ledger = Region(Render(Source(
            21,
            (WorkLedger.ConflictsKey,
            [
                Row(2, ("Conflict", "Plot-0001"), ("Status", "Active"), ("Event", "初次交锋")),
                Row(9, ("Conflict", "Plot-0001"), ("Status", "Resolved"), ("Event", "握手言和"))
            ]),
            (WorkLedger.PledgesKey,
            [
                Row(3, ("Pledge", "Pledge-0001"), ("Status", "Active"), ("Condition", "护送到城"), (WorkLedger.DueField, 30))
            ]))).Baseline);

        Assert.Contains("Status=Resolved", ledger, StringComparison.Ordinal);
        Assert.Contains("握手言和", ledger, StringComparison.Ordinal);
        Assert.DoesNotContain("初次交锋", ledger, StringComparison.Ordinal);
        Assert.Contains("Condition=护送到城", ledger, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.DueField + "=30", ledger, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverdueForeshadowStillSaysWhatItIsAndWhenItWasDueOnOneLine()
    {
        string ledger = Region(Render(Source(
            15,
            (WorkLedger.ForeshadowingsKey,
            [
                Row(3, ("Foreshadow", "Plot-0001"), (WorkLedger.ActionField, WorkLedger.Setup), (WorkLedger.DueField, 12)),
                Row(13, ("Foreshadow", "Plot-0001"), (WorkLedger.OverdueField, WorkLedger.Late))
            ]))).Baseline);

        string line = Assert.Single(ledger.Split('\n'), text => text.Contains("（Plot-0001）", StringComparison.Ordinal));

        Assert.Contains(WorkLedger.ActionField + "=" + WorkLedger.Setup, line, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.DueField + "=12", line, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.OverdueField + "=" + WorkLedger.Late, line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APatchThatOnlyNamesThePlaceNoLongerWipesTheStatusTheChapterBeforeDeclared()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> chapters = [];

        for (int index = 0; index < 3; index++)
        {
            chapters.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!.Id);
        }

        string place = fixture.Structure.Declare(work.Id, WorkDomains.PlaceKey, "青石巷")!.Id;

        await fixture.PackAsync(work.Id, Token);

        fixture.Dispatch.Run(work.Id, chapters[0], Changes(WorkLedger.PlaceStatesKey, Row(0, ("Place", place), ("Status", "被封锁"))));
        fixture.Dispatch.Run(work.Id, chapters[1], Changes(WorkLedger.PlaceStatesKey, Row(0, ("Place", place))));

        Assert.Equal(
            chapters[1],
            Assert.Single(fixture.Ledger.State(work.Id, WorkLedger.PlaceStatesKey).History).Chapter);

        AgentPreparation prepared = await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapters[2],
                Arguments = Arguments(
                    (WorkArguments.Query, "写这一章"),
                    (WorkArguments.Proceed, true))
            },
            Token);

        Assert.Null(WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice));
        Assert.Contains("被封锁", Region(prepared.Injection.Baseline), StringComparison.Ordinal);
    }

    private static AgentInjection Render(WorkBudgetSource source)
    {
        return new WorkBudget(new WorkSchemas(new RecordingLogger<WorkSchemas>())).Render(source, WorkBudgetPlan.Unbounded);
    }

    private static WorkSchemaInjection Labels()
    {
        return new WorkSchemas(new RecordingLogger<WorkSchemas>()).Labels;
    }

    private static WorkBudgetSource Source(int chapter, params (string Partition, IReadOnlyList<WorkLedgerEntry> Rows)[] parts)
    {
        Dictionary<string, WorkLedgerState> ledger = new(StringComparer.Ordinal);

        foreach ((string partition, IReadOnlyList<WorkLedgerEntry> rows) in parts)
        {
            ledger[partition] = new WorkLedgerState { History = rows };
        }

        return new WorkBudgetSource
        {
            Chapter = WorkIdentity.Compose(WorkDomains.ChapterKey, chapter),
            Title = "第" + chapter + "章",
            Cast = [Hero],
            Names = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Hero] = "林昭",
                [Stranger] = "沈默"
            },
            Ledger = ledger
        };
    }

    private static string Region(string baseline)
    {
        WorkSchemaInjection labels = Labels();
        string[] lines = [.. baseline.Split('\n').Select(line => line.TrimEnd('\r'))];
        int start = Array.FindIndex(lines, line => line == labels.Ledger);
        int end = Array.FindIndex(
            lines,
            Math.Max(0, start),
            line => line == labels.Names || line == labels.Partitions);

        Assert.True(start >= 0, "基线里没有事实账本段");

        return string.Join('\n', lines[start..(end < 0 ? lines.Length : end)]);
    }

    private static int Marked(string body, string entityId)
    {
        return body.Split('\n').Count(line => line.Contains("（" + entityId + "）", StringComparison.Ordinal));
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Changes(string partitionKey, WorkLedgerEntry row)
    {
        return new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal) { [partitionKey] = [row] };
    }

    private static WorkLedgerEntry Row(int chapter, params (string Key, object Value)[] cells)
    {
        WorkLedgerEntry entry = new() { Chapter = chapter > 0 ? WorkIdentity.Compose(WorkDomains.ChapterKey, chapter) : string.Empty };

        foreach ((string key, object value) in cells)
        {
            entry.Fields[key] = value switch
            {
                int number => WorkPlaceholders.Number(number),
                string[] words => WorkPlaceholders.Words(words),
                _ => WorkPlaceholders.Word(value.ToString()!)
            };
        }

        return entry;
    }

    private static JsonElement Arguments(params (string Key, object Value)[] pairs)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach ((string key, object value) in pairs)
            {
                writer.WritePropertyName(key);

                if (value is bool flag)
                {
                    writer.WriteBooleanValue(flag);
                }
                else
                {
                    writer.WriteStringValue(value.ToString());
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
