using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSessionsTests
{
    private const string WorkId = "Work-0001";

    private const string MainId = "Conversation-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnchangedIndexOperationsPreserveResultsWithoutReplacingTheIndexOrBackup()
    {
        using WorksFixture fixture = new();
        ConversationRow row = await fixture.Sessions.CreateAsync(WorkId, "甲", "厂商", "模型", Token);
        await fixture.Sessions.TouchAsync(WorkId, row.Id, 3, "厂商", "模型", Token);
        string path = fixture.Layout.ConversationIndexFile(WorkId);
        byte[] before = File.ReadAllBytes(path);
        byte[] backup = File.ReadAllBytes(path + ".bak");
        fixture.Store.Writes.Clear();

        Assert.False(await fixture.Sessions.ChooseAsync(WorkId, row.Id, "厂商", "模型", Token));
        Assert.True(await fixture.Sessions.RenameAsync(WorkId, row.Id, "甲", Token));
        Assert.True(await fixture.Sessions.TouchAsync(WorkId, row.Id, 3, "厂商", "模型", Token));
        Assert.False(await fixture.Sessions.TouchAsync(WorkId, "Conversation-0099", 0, "", "", Token));
        Assert.False(await fixture.Sessions.RemoveAsync(WorkId, "Conversation-0099", Token));
        Assert.Empty(fixture.Store.Writes);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(backup, File.ReadAllBytes(path + ".bak"));

        Assert.True(await fixture.Sessions.RenameAsync(WorkId, row.Id, "乙", Token));
        Assert.Single(fixture.Store.Writes);
        Assert.Equal(before, File.ReadAllBytes(path + ".bak"));
        fixture.Sessions.Forget();
        Assert.Equal("乙", Assert.Single(fixture.Sessions.Rows(WorkId)).Title);
    }

    [Fact]
    public async Task AFailedIndexWriteDoesNotPublishTheCandidateAndCanBeRetried()
    {
        using WorksFixture fixture = new();
        ConversationRow row = await fixture.Sessions.CreateAsync(WorkId, "甲", "厂商", "模型", Token);
        fixture.Store.FailWrites = true;

        await Assert.ThrowsAsync<IOException>(() => fixture.Sessions.RenameAsync(WorkId, row.Id, "乙", Token));
        Assert.Equal("甲", Assert.Single(fixture.Sessions.Rows(WorkId)).Title);

        fixture.Store.FailWrites = false;
        Assert.True(await fixture.Sessions.RenameAsync(WorkId, row.Id, "乙", Token));
        fixture.Sessions.Forget();
        Assert.Equal("乙", Assert.Single(fixture.Sessions.Rows(WorkId)).Title);
    }

    [Fact]
    public async Task CompleteSessionStateSurvivesRepeatedWritesAndExternalDamageIsRepaired()
    {
        using WorksFixture fixture = new();
        JsonElement state = Parse("{\"history\":[\"正文\",\"签名\"],\"compaction\":{\"summary\":\"完整摘要\"}}");
        string path = fixture.Layout.SessionFile(WorkId, WorkDomains.CharacterKey);
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, state, Token);
        fixture.Store.Writes.Clear();

        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, state, Token);
        Assert.Single(fixture.Store.Writes);
        Assert.True(File.Exists(path + ".bak"));
        fixture.Store.Writes.Clear();

        File.WriteAllText(path, "坏主文件");
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, state, Token);
        Assert.Single(fixture.Store.Writes);
        Assert.Equal("完整摘要", (await fixture.Sessions.ReadAsync(WorkId, WorkDomains.CharacterKey, null, Token))!.Value
            .GetProperty("compaction").GetProperty("summary").GetString());
        File.Delete(path);
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, state, Token);
        Assert.Equal(2, fixture.Store.Writes.Count);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task SameSizedSessionChangesAndFailedWritesAreNeverMistakenForSavedState()
    {
        using WorksFixture fixture = new();
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"text\":\"甲\",\"signature\":\"A\"}"), Token);
        fixture.Store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => fixture.Sessions.WriteAsync(
            WorkId,
            WorkDomains.CharacterKey,
            null,
            Parse("{\"text\":\"乙\",\"signature\":\"B\"}"),
            Token));
        fixture.Store.FailWrites = false;
        fixture.Store.Writes.Clear();
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"text\":\"乙\",\"signature\":\"B\"}"), Token);
        Assert.Single(fixture.Store.Writes);
        Assert.Equal("B", (await fixture.Sessions.ReadAsync(WorkId, WorkDomains.CharacterKey, null, Token))!.Value.GetProperty("signature").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUnchangedIndexOperationStillRestoresAMissingOrCorruptMainFile(bool missing)
    {
        using WorksFixture fixture = new();
        ConversationRow row = await fixture.Sessions.CreateAsync(WorkId, "甲", "厂商", "模型", Token);
        string path = fixture.Layout.ConversationIndexFile(WorkId);

        if (missing)
        {
            File.Delete(path);
        }
        else
        {
            File.WriteAllText(path, "坏主文件");
        }

        fixture.Store.Writes.Clear();
        Assert.False(await fixture.Sessions.ChooseAsync(WorkId, row.Id, "厂商", "模型", Token));
        Assert.Single(fixture.Store.Writes);
        fixture.Sessions.Forget();
        Assert.Equal("甲", Assert.Single(fixture.Sessions.Rows(WorkId)).Title);
    }

    [Fact(Explicit = true)]
    public async Task ReportSessionAndIndexWriteDeduplication()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("会话保存去重");
        using WorksFixture fixture = new();
        ConversationRow row = await fixture.Sessions.CreateAsync(WorkId, "甲", "厂商", "模型", Token);
        JsonElement first = JsonSerializer.SerializeToElement(new { history = new string('甲', 128000), signature = "A", summary = "完整摘要" });
        JsonElement second = JsonSerializer.SerializeToElement(new { history = new string('乙', 128000), signature = "B", summary = "完整摘要" });

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, first, Token);
            fixture.Store.Writes.Clear();
            await report.MeasureAsync("B3 相同完整会话保存", async () =>
            {
                await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, first, Token);

                return true;
            });
            report.Count("B3 相同状态写入", fixture.Store.Writes.Count);
            fixture.Store.Writes.Clear();
            await report.MeasureAsync("B3 变化完整会话保存", async () =>
            {
                await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, second, Token);

                return true;
            });
            report.Count("B3 变化状态写入", fixture.Store.Writes.Count);
            report.Output("B3 保存完整状态", (await fixture.Sessions.ReadAsync(WorkId, WorkDomains.CharacterKey, null, Token))!.Value.GetRawText());
            fixture.Store.Writes.Clear();
            await report.MeasureAsync("C11 未变化索引操作", async () =>
            {
                for (int index = 0; index < 20; index++)
                {
                    await fixture.Sessions.ChooseAsync(WorkId, row.Id, "厂商", "模型", Token);
                }

                return true;
            });
            report.Count("C11 未变化索引写入", fixture.Store.Writes.Count);
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public void TheConversationDirectorySitsBesideTheWorkFileNotUnderTheDomains()
    {
        using WorksFixture fixture = new();

        string conversation = fixture.Layout.ConversationDirectory(WorkId);

        Assert.Equal(fixture.Layout.WorkDirectory(WorkId), Path.GetDirectoryName(conversation));
        Assert.Equal(WorkLayout.ConversationFolderName, Path.GetFileName(conversation));
        Assert.Equal(
            Path.Combine(conversation, WorkLayout.IndexFileName),
            fixture.Layout.ConversationIndexFile(WorkId));
        Assert.Equal(
            Path.Combine(conversation, WorkLayout.CheckpointFolderName),
            fixture.Layout.CheckpointDirectory(WorkId));
    }

    [Fact]
    public void TheTwoSessionNameShapesNeverCollide()
    {
        using WorksFixture fixture = new();

        Assert.EndsWith(
            MainId + WorkLayout.EntryExtension,
            fixture.Layout.SessionFile(WorkId, MainId),
            StringComparison.Ordinal);

        Assert.EndsWith(
            WorkDomains.CharacterKey + WorkLayout.EntryExtension,
            fixture.Layout.SessionFile(WorkId, WorkDomains.CharacterKey),
            StringComparison.Ordinal);

        Assert.EndsWith(
            WorkDomains.ChapterKey + "-Volume-0003" + WorkLayout.EntryExtension,
            fixture.Layout.SessionFile(WorkId, WorkDomains.ChapterKey, "Volume-0003"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheBareConversationKeyIsRefusedSoNoDomainSessionCanClaimIt()
    {
        using WorksFixture fixture = new();

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.SessionFile(WorkId, WorkDomains.ConversationKey));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.SessionFile(WorkId, "不是域键"));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.SessionFile(WorkId, MainId, "Volume-0003"));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.SessionFile(WorkId, WorkDomains.CharacterKey, "Volume-0003"));

        Assert.Throws<ArgumentException>(
            () => fixture.Layout.SessionFile(WorkId, WorkDomains.ChapterKey, "不是卷"));
    }

    [Fact]
    public async Task ASessionSurvivesTheRoundTripThroughTheStore()
    {
        using WorksFixture fixture = new();

        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"turns\":2}"), Token);

        JsonElement? read = await fixture.Sessions.ReadAsync(WorkId, WorkDomains.CharacterKey, null, Token);

        Assert.NotNull(read);
        Assert.Equal(2, read.Value.GetProperty("turns").GetInt32());
    }

    [Fact]
    public async Task WritingOneSessionLeavesTheOthersUntouched()
    {
        using WorksFixture fixture = new();

        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"a\":1}"), Token);
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.OutlineKey, null, Parse("{\"b\":1}"), Token);

        fixture.Store.Writes.Clear();

        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"a\":2}"), Token);

        string only = Assert.Single(fixture.Store.Writes);

        Assert.EndsWith(
            WorkDomains.CharacterKey + WorkLayout.EntryExtension,
            only,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletedSessionStaysDeletedInsteadOfComingBackFromTheBackup()
    {
        using WorksFixture fixture = new();

        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"a\":1}"), Token);
        await fixture.Sessions.WriteAsync(WorkId, WorkDomains.CharacterKey, null, Parse("{\"a\":2}"), Token);

        string path = fixture.Layout.SessionFile(WorkId, WorkDomains.CharacterKey);

        Assert.True(File.Exists(path + ".bak"));

        await fixture.Sessions.DeleteAsync(WorkId, WorkDomains.CharacterKey, null, Token);

        Assert.False(File.Exists(path));
        Assert.False(File.Exists(path + ".bak"));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Null(await fixture.Sessions.ReadAsync(WorkId, WorkDomains.CharacterKey, null, Token));
    }

    [Fact]
    public async Task TheMainConversationNumberIsNeverHandedOutTwice()
    {
        using WorksFixture fixture = new();

        await fixture.Sessions.CreateAsync(WorkId, "甲", "deepseek", "deepseek-v4-pro", Token);
        await fixture.Sessions.CreateAsync(WorkId, "乙", "deepseek", "deepseek-v4-pro", Token);

        ConversationRow third = await fixture.Sessions.CreateAsync(
            WorkId,
            "丙",
            string.Empty,
            string.Empty,
            Token);

        Assert.Equal("Conversation-0003", third.Id);

        Assert.True(await fixture.Sessions.RemoveAsync(WorkId, third.Id, Token));

        ConversationRow fourth = await fixture.Sessions.CreateAsync(
            WorkId,
            "丁",
            string.Empty,
            string.Empty,
            Token);

        Assert.Equal("Conversation-0004", fourth.Id);
    }

    [Fact]
    public async Task TheConversationListIsReadOffTheCallingThreadAndThenKeptInMemory()
    {
        using WorksFixture fixture = new();

        await fixture.Sessions.CreateAsync(WorkId, "甲", string.Empty, string.Empty, Token);

        fixture.Sessions.Forget();

        int callingThread = Environment.CurrentManagedThreadId;

        fixture.Store.ReadThreads.Clear();

        IReadOnlyList<ConversationRow> rows = Blocking.Result(fixture.Sessions.RowsAsync(WorkId, Token));

        Assert.Single(rows);
        Assert.NotEmpty(fixture.Store.ReadThreads);
        Assert.DoesNotContain(callingThread, fixture.Store.ReadThreads);

        int reads = fixture.Store.Reads.Count;

        Assert.Same(rows, Blocking.Result(fixture.Sessions.RowsAsync(WorkId, Token)));
        Assert.Same(rows, fixture.Sessions.Rows(WorkId));
        Assert.Equal(reads, fixture.Store.Reads.Count);
    }

    [Fact]
    public async Task RemovingAConversationTakesItsSessionFileWithIt()
    {
        using WorksFixture fixture = new();

        ConversationRow row = await fixture.Sessions.CreateAsync(
            WorkId,
            "甲",
            string.Empty,
            string.Empty,
            Token);

        await fixture.Sessions.WriteAsync(WorkId, row.Id, null, Parse("{\"a\":1}"), Token);

        Assert.True(File.Exists(fixture.Layout.SessionFile(WorkId, row.Id)));

        Assert.True(await fixture.Sessions.RemoveAsync(WorkId, row.Id, Token));

        Assert.False(File.Exists(fixture.Layout.SessionFile(WorkId, row.Id)));
        Assert.Empty(fixture.Sessions.Rows(WorkId));
    }

    [Fact]
    public async Task TheConversationRowRemembersTheModelBecauseTheAgentNeedsItBeforeTheSessionLoads()
    {
        using WorksFixture fixture = new();

        ConversationRow row = await fixture.Sessions.CreateAsync(
            WorkId,
            "甲",
            "deepseek",
            "deepseek-v4-pro",
            Token);

        Assert.Equal("deepseek", row.ProviderKey);
        Assert.Equal("deepseek-v4-pro", row.ModelId);

        Assert.True(await fixture.Sessions.TouchAsync(WorkId, row.Id, 4, "zhipu", "glm-5.3", Token));

        ConversationRow stored = Assert.Single(fixture.Sessions.Rows(WorkId));

        Assert.Equal(4, stored.Turns);
        Assert.Equal("zhipu", stored.ProviderKey);
        Assert.Equal("glm-5.3", stored.ModelId);
    }

    [Fact]
    public async Task WhatOneConversationChoseSurvivesTheOtherWritesToTheSameIndex()
    {
        using WorksFixture fixture = new();

        ConversationRow first = await fixture.Sessions.CreateAsync(
            WorkId,
            "甲",
            "deepseek",
            "deepseek-v4-pro",
            Token);

        await fixture.Sessions.ChooseAsync(WorkId, first.Id, "zhipu", "glm-5.3", Token);

        await fixture.Sessions.CreateAsync(WorkId, "乙", "deepseek", "deepseek-v4-pro", Token);
        await fixture.Sessions.RenameAsync(WorkId, first.Id, "改个名", Token);

        fixture.Sessions.Forget();

        ConversationRow reread = fixture.Sessions.Rows(WorkId).Single(row => row.Id == first.Id);

        Assert.Equal("zhipu", reread.ProviderKey);
        Assert.Equal("glm-5.3", reread.ModelId);
        Assert.Equal("改个名", reread.Title);

        ConversationRow other = fixture.Sessions.Rows(WorkId).Single(row => row.Id != first.Id);

        Assert.Equal("deepseek", other.ProviderKey);
        Assert.Equal("deepseek-v4-pro", other.ModelId);
    }

    [Fact]
    public async Task RenamingAConversationLeavesItsSessionFileWhereItWas()
    {
        using WorksFixture fixture = new();

        ConversationRow row = await fixture.Sessions.CreateAsync(
            WorkId,
            "甲",
            string.Empty,
            string.Empty,
            Token);

        await fixture.Sessions.WriteAsync(WorkId, row.Id, null, Parse("{\"a\":1}"), Token);

        string path = fixture.Layout.SessionFile(WorkId, row.Id);
        DateTime written = File.GetLastWriteTimeUtc(path);

        Assert.True(await fixture.Sessions.RenameAsync(WorkId, row.Id, "乙", Token));

        Assert.Equal("乙", Assert.Single(fixture.Sessions.Rows(WorkId)).Title);
        Assert.True(File.Exists(path));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task RenamingTheWorkOrAVolumeLeavesEverySessionFileWhereItWas()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        ConversationRow row = await fixture.Sessions.CreateAsync(
            work.Id,
            "甲",
            string.Empty,
            string.Empty,
            Token);

        await fixture.Sessions.WriteAsync(work.Id, row.Id, null, Parse("{\"a\":1}"), Token);
        await fixture.Sessions.WriteAsync(work.Id, WorkDomains.ChapterKey, volume.Id, Parse("{\"b\":2}"), Token);

        string[] paths =
        [
            fixture.Layout.SessionFile(work.Id, row.Id),
            fixture.Layout.SessionFile(work.Id, WorkDomains.ChapterKey, volume.Id)
        ];

        DateTime[] written = [.. paths.Select(File.GetLastWriteTimeUtc)];

        Assert.True(await fixture.Library.RenameAsync(work.Id, "另一个名字", Token));
        Assert.True(await fixture.Structure.RenameAsync(
            work.Id,
            WorkDomains.VolumeKey,
            volume.Id,
            "第二卷",
            Token));

        for (int index = 0; index < paths.Length; index++)
        {
            Assert.True(File.Exists(paths[index]));
            Assert.Equal(written[index], File.GetLastWriteTimeUtc(paths[index]));
        }
    }

    [Fact]
    public void TheCheckpointDirectoryIsBuiltOnDemandAndCanBeThrownAway()
    {
        using WorksFixture fixture = new();

        string directory = fixture.Checkpoints.Directory(WorkId);

        Assert.True(Directory.Exists(directory));
        Assert.Equal(fixture.Layout.CheckpointDirectory(WorkId), directory);

        File.WriteAllText(Path.Combine(directory, "index.jsonl"), "{}");

        fixture.Checkpoints.Clear(WorkId);

        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task TheDomainSessionListingComesFromTheDomainTableNotFromTheDisk()
    {
        using WorksFixture fixture = new();

        IReadOnlyList<string> keys =
        [
            .. WorkDomains.All
                .Where(row => row.Key != WorkDomains.ConversationKey)
                .Select(row => row.Key)
        ];

        Assert.Equal(13, keys.Count);

        foreach (string key in keys)
        {
            string? scope = key is WorkDomains.ChapterKey or WorkDomains.BlueprintKey
                ? "Volume-0001"
                : null;

            await fixture.Sessions.WriteAsync(WorkId, key, scope, Parse("{\"a\":1}"), Token);
        }

        Assert.Empty(fixture.Sessions.Rows(WorkId));
    }

    [Fact]
    public void AListenerThatGaveBackItsTicketHearsNothingMore()
    {
        using WorksFixture fixture = new();

        List<string> kept = [];
        List<string> dropped = [];

        using IDisposable held = fixture.Sessions.OnLost(kept.Add);

        IDisposable released = fixture.Sessions.OnLost(dropped.Add);

        fixture.Sessions.Lost(WorkDomains.CharacterKey);

        Assert.Equal([WorkDomains.CharacterKey], kept);
        Assert.Equal([WorkDomains.CharacterKey], dropped);

        released.Dispose();
        released.Dispose();

        fixture.Sessions.Lost(WorkDomains.PlotKey);

        Assert.Equal([WorkDomains.CharacterKey, WorkDomains.PlotKey], kept);
        Assert.Equal([WorkDomains.CharacterKey], dropped);
    }

    private static JsonElement Parse(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }
}
