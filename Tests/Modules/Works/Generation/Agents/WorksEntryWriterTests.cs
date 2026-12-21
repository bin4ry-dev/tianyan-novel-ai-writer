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
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksEntryWriterTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAgentWriteAnnouncesOnceAfterTheEntryContentHasBeenCommitted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;
        List<(string WorkId, string DomainKey, string EntryId, string Appearance)> notices = [];

        fixture.Scope.OnWritten((workId, domainKey, entryIds) =>
        {
            string entryId = Assert.Single(entryIds);
            string appearance = fixture.Entries
                .Read(workId, domainKey, entryId)["Appearance"]
                .GetString() ?? string.Empty;

            notices.Add((workId, domainKey, entryId, appearance));
        });

        using JsonDocument generated = JsonDocument.Parse(
            "{\"entryId\":\"" + entry.Id + "\",\"Appearance\":\"新外貌\"}");

        await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Generated = generated.RootElement.Clone()
            },
            Token);

        Assert.Equal([(work.Id, WorkDomains.CharacterKey, entry.Id, "新外貌")], notices);
    }

    [Fact]
    public async Task AnAgentResultWithoutEntryContentDoesNotAnnounceAWrite()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        int notices = 0;

        fixture.Scope.OnWritten((_, _, _) => notices++);

        using JsonDocument generated = JsonDocument.Parse("{}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Generated = generated.RootElement.Clone()
            },
            Token);

        Assert.Empty(written.Entries);
        Assert.Equal(0, notices);
    }

    [Fact]
    public async Task AnEntryThatCouldNotBeWrittenDoesNotAnnounceAChange()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;
        int notices = 0;

        fixture.Scope.OnWritten((_, _, _) => notices++);
        fixture.Store.FailWrites = true;

        using JsonDocument generated = JsonDocument.Parse(
            "{\"entryId\":\"" + entry.Id + "\",\"Appearance\":\"写入失败\"}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Generated = generated.RootElement.Clone()
            },
            Token);

        Assert.Empty(written.Entries);
        Assert.Equal(0, notices);
    }

    [Fact]
    public async Task ARefreshNotificationFailureDoesNotInterruptTheAgentWrite()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        int additionalListeners = 0;

        fixture.Scope.OnWritten((_, _, _) => throw new InvalidOperationException("测试通知失败"));
        fixture.Scope.OnWritten((_, _, _) => additionalListeners++);

        using JsonDocument generated = JsonDocument.Parse(
            "{\"entryId\":\"" + entry.Id + "\",\"Appearance\":\"已写入\"}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Generated = generated.RootElement.Clone()
            },
            Token);

        Assert.Single(written.Entries);
        Assert.Equal(1, additionalListeners);
        Assert.Equal(
            "已写入",
            fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, entry.Id)["Appearance"].GetString());
    }

    [Fact]
    public async Task AnAgentEditThatDropsARowItReadUnlinksBothSides()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, "杨间");
        string zhou = await Entry(fixture, work.Id, "周正");

        await Relate(fixture, work.Id, yang, (zhou, "周正教他规矩"));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.CharacterKey);

        await domain.ReadAsync(work.Id, yang, Token);
        await domain.WriteAsync(Edited(work.Id, yang, "改过的外貌"), Token);

        Assert.Empty(Targets(fixture, work.Id, yang));
        Assert.Empty(Targets(fixture, work.Id, zhou));
    }

    [Fact]
    public async Task AnAgentEditNeverErasesARowWrittenAfterItRead()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, "杨间");
        string zhou = await Entry(fixture, work.Id, "周正");
        string zhang = await Entry(fixture, work.Id, "张伟");

        await Relate(fixture, work.Id, zhou, (yang, "他把杨间当最后一个能带出去的人"));

        WorkDomainAgent domain = fixture.Domain(WorkDomains.CharacterKey);

        await domain.ReadAsync(work.Id, zhou, Token);

        await Relate(
            fixture,
            work.Id,
            zhou,
            (yang, "他把杨间当最后一个能带出去的人"),
            (zhang, "没收过他三次手机"));

        await domain.WriteAsync(
            Edited(work.Id, zhou, "改过的外貌", (yang, "他把杨间当最后一个能带出去的人")),
            Token);

        JsonElement relations = fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, zhou)["Relations"];

        Assert.Equal([yang, zhang], Targets(fixture, work.Id, zhou));
        Assert.Contains(
            relations.EnumerateArray(),
            row => row.GetProperty("Note").GetString() == "没收过他三次手机");
        Assert.Equal([zhou], Targets(fixture, work.Id, zhang));
    }

    [Fact]
    public async Task AnAgentEditThatNeverReadTheEntryDoesNotSpreadADeletion()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, "杨间");
        string zhou = await Entry(fixture, work.Id, "周正");

        await Relate(fixture, work.Id, zhou, (yang, "他把杨间当最后一个能带出去的人"));

        await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(Edited(work.Id, yang, "改过的外貌"), Token);

        Assert.Equal([zhou], Targets(fixture, work.Id, yang));

        JsonElement kept = Assert.Single(
            fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, zhou)["Relations"].EnumerateArray());

        Assert.Equal("他把杨间当最后一个能带出去的人", kept.GetProperty("Note").GetString());
    }

    [Fact]
    public async Task AModelThatHandsBackMoreThanTheBatchLandsOnlyTheAskedCount()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        using JsonDocument asked = JsonDocument.Parse("{\"query\":\"建两个角色\",\"batch\":2}");
        using JsonDocument handed = JsonDocument.Parse(
            "{\"entries\":["
            + "{\"index\":1,\"title\":\"陆沉\",\"Appearance\":\"瘦高\"},"
            + "{\"index\":2,\"title\":\"温宁\",\"Appearance\":\"戴细框眼镜\"},"
            + "{\"index\":3,\"title\":\"廖九\",\"Appearance\":\"鬓角整齐\"}"
            + "]}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = asked.RootElement.Clone(),
                Generated = handed.RootElement.Clone(),
                Batch = 2
            },
            Token);

        Assert.Equal(["陆沉", "温宁"], written.Entries.Select(entry => entry.Title));
        Assert.Equal(2, fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Count);
    }

    [Fact]
    public async Task AnAlignmentNeverCreatesAnEntryEvenWhenItsIdIsMadeUp()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string yang = await Entry(fixture, work.Id, "杨间");

        using JsonDocument handed = JsonDocument.Parse(
            "{\"entries\":["
            + "{\"entryId\":\"" + yang + "\",\"title\":\"杨间\",\"Appearance\":\"眼下发青\"},"
            + "{\"entryId\":\"Character-0099\",\"title\":\"凭空多出来的人\",\"Appearance\":\"无\"},"
            + "{\"title\":\"没带标识的人\",\"Appearance\":\"无\"}"
            + "]}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.CharacterKey).WriteAsync(
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Revises = true,
                Generated = handed.RootElement.Clone()
            },
            Token);

        Assert.Equal([yang], written.Entries.Select(entry => entry.EntryId));
        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));
        Assert.Equal(
            "眼下发青",
            fixture.Entries.Read(work.Id, WorkDomains.CharacterKey, yang)["Appearance"].GetString());
    }

    [Fact]
    public async Task TwoChaptersClaimingOneIndexAreDroppedInsteadOfSharingAChapterNumber()
    {
        using WorksFixture fixture = new();

        (string workId, AgentDomainCall prepared) = await ChapterSlotsAsync(fixture);
        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(prepared.Arguments);

        AgentDomainCall written = await fixture.Domain(WorkDomains.ChapterKey).WriteAsync(
            prepared with { Generated = Chapters((1, "甲"), (2, "乙"), (2, "丙"), (2, "丁")) },
            Token);

        WorkIndexEntry kept = Assert.Single(fixture.Storage.Entries(workId, WorkDomains.ChapterKey));

        Assert.Equal(kept.Id, Assert.Single(written.Entries).EntryId);
        Assert.Equal(WorkIdentity.Compose(WorkDomains.ChapterKey, slots[0].ChapterNumber), kept.Id);
        Assert.Equal(slots[0].ChapterNumber, kept.Number);
        Assert.Equal("甲", kept.Title);
    }

    [Fact]
    public async Task AChapterNumberTheModelWroteItselfNeverReachesTheDisk()
    {
        using WorksFixture fixture = new();

        (string workId, AgentDomainCall prepared) = await ChapterSlotsAsync(fixture);
        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(prepared.Arguments);

        using JsonDocument generated = JsonDocument.Parse(
            "{\"entries\":["
            + "{\"index\":1,\"title\":\"开局\",\"MainGoal\":\"立足\",\"ChapterNumber\":999},"
            + "{\"index\":42,\"title\":\"越界\",\"MainGoal\":\"多写的一章\",\"ChapterNumber\":998}"
            + "]}");

        await fixture.Domain(WorkDomains.ChapterKey).WriteAsync(
            prepared with { Generated = generated.RootElement.Clone() },
            Token);

        WorkIndexEntry kept = Assert.Single(fixture.Storage.Entries(workId, WorkDomains.ChapterKey));

        Assert.Equal(slots[0].ChapterNumber, kept.Number);
        Assert.Equal(
            slots[0].ChapterNumber,
            fixture.Entries.Read(workId, WorkDomains.ChapterKey, kept.Id)[WorkEntries.ChapterNumberField].GetInt32());
    }

    [Fact]
    public async Task ADeletedChapterIsRefilledUnderItsOwnNumberAndBackInItsPlace()
    {
        using WorksFixture fixture = new();

        (string workId, AgentDomainCall prepared) = await ChapterSlotsAsync(fixture);
        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(prepared.Arguments);
        WorkDomainAgent domain = fixture.Domain(WorkDomains.ChapterKey);

        await domain.WriteAsync(
            prepared with
            {
                Generated = Chapters([.. slots.Select(slot => (slot.Index, "第" + slot.ChapterNumber + "章的纲要"))])
            },
            Token);

        string hole = WorkIdentity.Compose(WorkDomains.ChapterKey, slots[2].ChapterNumber);

        Assert.True(await fixture.Removals.RemoveAsync(workId, WorkDomains.ChapterKey, hole, Token));

        AgentDomainCall again = await PrepareChaptersAsync(fixture, workId, prepared.ScopeId!);
        WorkSlot refill = WorkInjection.Slots(again.Arguments)[0];

        Assert.Equal(slots[2].ChapterNumber, refill.ChapterNumber);

        await domain.WriteAsync(again with { Generated = Chapters((refill.Index, "补上的一章")) }, Token);

        IReadOnlyList<WorkIndexEntry> rows = fixture.Storage.Entries(workId, WorkDomains.ChapterKey);

        Assert.Equal(
            [.. slots.Select(slot => WorkIdentity.Compose(WorkDomains.ChapterKey, slot.ChapterNumber))],
            rows.Select(row => row.Id));
        Assert.Equal(Enumerable.Range(0, slots.Count), rows.Select(row => row.Order));
        Assert.Equal("补上的一章", rows[2].Title);
    }

    private static async Task<(string WorkId, AgentDomainCall Prepared)> ChapterSlotsAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        await fixture.AllocateAsync(work.Id, 20, Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        return (work.Id, await PrepareChaptersAsync(fixture, work.Id, volume.Id));
    }

    private static async Task<AgentDomainCall> PrepareChaptersAsync(
        WorksFixture fixture,
        string workId,
        string volumeId)
    {
        using JsonDocument arguments = JsonDocument.Parse(
            "{\"" + WorkArguments.Query + "\":\"排章节\",\"" + WorkArguments.Proceed + "\":true}");

        return (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            new AgentDomainCall(workId, WorkDomains.ChapterKey)
            {
                ScopeId = volumeId,
                Arguments = arguments.RootElement.Clone(),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;
    }

    private static JsonElement Chapters(params (int Index, string Title)[] rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray(WorkArguments.Entries);

            foreach ((int index, string title) in rows)
            {
                writer.WriteStartObject();
                writer.WriteNumber(WorkArguments.Index, index);
                writer.WriteString(WorkArguments.Title, title);
                writer.WriteString("MainGoal", title + "的主目标");
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return JsonValues.Parse(buffer);
    }

    private static AgentDomainCall Edited(
        string workId,
        string entryId,
        string appearance,
        params (string Target, string Note)[] relations)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(WorkArguments.Entry, entryId);
            writer.WriteString("Appearance", appearance);
            writer.WritePropertyName("Relations");
            Rows(writer, relations);
            writer.WriteEndObject();
        }

        return new AgentDomainCall(workId, WorkDomains.CharacterKey) { Generated = JsonValues.Parse(buffer) };
    }

    private static async Task<string> Entry(WorksFixture fixture, string workId, string title)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.CharacterKey,
            entry.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            title,
            token: Token);

        return entry.Id;
    }

    private static async Task Relate(
        WorksFixture fixture,
        string workId,
        string holderId,
        params (string Target, string Note)[] rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            Rows(writer, rows);
        }

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.CharacterKey,
            holderId,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal) { ["Relations"] = JsonValues.Parse(buffer) },
            token: Token);
    }

    private static void Rows(Utf8JsonWriter writer, IEnumerable<(string Target, string Note)> rows)
    {
        writer.WriteStartArray();

        foreach ((string target, string note) in rows)
        {
            writer.WriteStartObject();
            writer.WriteString("Target", target);
            writer.WriteString("Type", "师徒");
            writer.WriteString("Emotion", string.Empty);
            writer.WriteString("Note", note);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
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
