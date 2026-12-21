using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksLedgerStoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void IncrementalInspectionMatchesEveryPartitionIncludingDuplicateChaptersAndBackwardSeeks()
    {
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = new(StringComparer.Ordinal);

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            string anchor = WorkLedger.Anchor(partition.Key) ?? "Value";
            trail[partition.Key] = [Row(3, anchor, "a"), Row(1, anchor, "a"), Row(1, anchor, "b"),
                Row(2, anchor, "a"), Row(2, anchor, "a"), Row(4, anchor, ""), Row(1, anchor, "b")];
        }

        var scan = Scanner(trail);
        List<(string Json, IReadOnlyDictionary<string, WorkLedgerState> State)> snapshots = [];

        foreach (int chapter in new[] { 1, 2, 2, 3, 5, 2, 6 })
        {
            var expected = WorkLedgerStore.Upto(trail, Chapter(chapter));
            var actual = scan(Chapter(chapter));
            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
            snapshots.Add((JsonSerializer.Serialize(actual), actual));
        }

        Assert.All(snapshots, snapshot => Assert.Equal(snapshot.Json, JsonSerializer.Serialize(snapshot.State)));
    }

    [Fact]
    public async Task ReplacingAChapterKeepsClearThenWalThenPublishAndReadsEachShardOnce()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        var changes = Changes((WorkLedger.CharacterStatesKey, [Row(1, "Character", "a"), Row(2, "Character", "b")]));
        fixture.Ledger.Commit(work.Id, volume, changes);
        fixture.Store.Reads.Clear();
        fixture.Store.Writes.Clear();
        Replace(fixture.Ledger, work.Id, volume, Chapter(1), Changes((WorkLedger.CharacterStatesKey, [Row(1, "Character", "c")])));
        string shard = fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, volume);
        Assert.Equal(1, fixture.Store.Reads.Count(path => path == shard));
        Assert.Equal([shard, fixture.Layout.WalFile(work.Id), shard], fixture.Store.Writes);
        fixture.Ledger.Forget();
        Assert.Equal(["c", "b"], fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History
            .Select(row => WorkLedgerStore.Text(row, "Character")));
        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));
    }

    [Fact]
    public async Task AReplacementInterruptedAfterWalLeavesReplayableStateWithoutDuplicateRows()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterStatesKey, [Row(1, "Character", "old"), Row(2, "Character", "other")])));
        string wal = fixture.Layout.WalFile(work.Id);
        BrittleStore store = new(fixture.Store);
        WorkLedgerStore ledger = new(fixture.Storage, fixture.Entities, store);
        fixture.Store.AfterWrite = path =>
        {
            if (path == wal)
            {
                store.Reject = _ => true;
            }
        };
        Assert.Throws<IOException>(() => Replace(ledger, work.Id, volume, Chapter(1),
            Changes((WorkLedger.CharacterStatesKey, [Row(1, "Character", "new")]))));
        fixture.Store.AfterWrite = null;
        Assert.True(File.Exists(wal));
        Assert.True(fixture.Ledger.Recover(work.Id));
        Assert.False(fixture.Ledger.Recover(work.Id));
        Assert.Equal(["new", "other"], fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History
            .Select(row => WorkLedgerStore.Text(row, "Character")));
    }

    [Fact(Explicit = true)]
    public async Task ReportIncrementalInspectionAndChapterShardReuse()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("账本巡检与入账");
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = new(StringComparer.Ordinal);

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            trail[partition.Key] = [.. Enumerable.Range(1, 300).Select(index => Row(index,
                WorkLedger.Anchor(partition.Key) ?? "Value", "entity-" + index % 20))];
        }

        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        fixture.Ledger.Commit(work.Id, volume, trail);
        var added = Changes((WorkLedger.CharacterStatesKey, [Row(150, "Character", "new")]),
            (WorkLedger.PlaceStatesKey, [Row(150, "Place", "new")]));

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            var last = report.Measure("C17 300章逐章基线", () =>
            {
                var scan = Scanner(trail);
                IReadOnlyDictionary<string, WorkLedgerState> result = null!;

                for (int chapter = 1; chapter <= 301; chapter++)
                {
                    result = scan(Chapter(chapter));
                }

                return result;
            });
            report.Output("完整折叠结果", JsonSerializer.Serialize(last));
            fixture.Store.Reads.Clear();
            fixture.Store.Writes.Clear();
            report.Measure("C18 一章清理及提交", () =>
            {
                Replace(fixture.Ledger, work.Id, volume, Chapter(150), added);

                return true;
            });
            report.Count("C18 分片读取", fixture.Store.Reads.Count);
            report.Count("C18 写入", fixture.Store.Writes.Count);
            fixture.Ledger.Forget();
            report.Output("完整账本", JsonSerializer.Serialize(fixture.Ledger.Read(work.Id)));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static Func<string, IReadOnlyDictionary<string, WorkLedgerState>> Scanner(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail)
    {
        var method = typeof(WorkLedgerStore).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .SingleOrDefault(method => method.ReturnType == typeof(Func<string, IReadOnlyDictionary<string, WorkLedgerState>>));
        return method is null
            ? chapter => WorkLedgerStore.Upto(trail, chapter)
            : (Func<string, IReadOnlyDictionary<string, WorkLedgerState>>)method.Invoke(null, [trail])!;
    }

    private static void Replace(WorkLedgerStore store, string workId, string volumeId, string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes)
    {
        var method = typeof(WorkLedgerStore).GetMethods().SingleOrDefault(method => method.ReturnType == typeof(void)
            && method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual([
                typeof(string), typeof(string), typeof(string), typeof(IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>>)]));

        if (method is null)
        {
            store.Forget(workId, volumeId, chapterId);
            store.Commit(workId, volumeId, changes);

            return;
        }

        try
        {
            method.Invoke(store, [workId, volumeId, chapterId, changes]);
        }
        catch (System.Reflection.TargetInvocationException failure) when (failure.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure.InnerException).Throw();
            throw;
        }
    }

    [Fact]
    public async Task TheAggregateFollowsTheMergeCellOnEveryPartition()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(2, "Character", "Character-0001"), Row(1, "Character", "Character-0001")]),
            (WorkLedger.PlaceStatesKey, [Row(1, "Place", "Place-0001"), Row(2, "Place", "Place-0001")]),
            (WorkLedger.PropsKey, [Row(1, "Prop", "Prop-0001"), Row(2, "Prop", "Prop-0001")])));

        IReadOnlyDictionary<string, WorkLedgerState> read = fixture.Ledger.Read(work.Id);

        WorkLedgerState accumulated = read[WorkLedger.CharacterStatesKey];

        Assert.Equal(2, accumulated.History.Count);
        Assert.Equal(
            [Chapter(1), Chapter(2)],
            accumulated.History.Select(entry => entry.Chapter));

        WorkLedgerState replaced = read[WorkLedger.PlaceStatesKey];

        Assert.Single(replaced.History);
        Assert.Equal(Chapter(2), replaced.History[0].Chapter);
        Assert.Equal(Chapter(2), replaced.Current["Place-0001"].Chapter);

        WorkLedgerState mixed = read[WorkLedger.PropsKey];

        Assert.Equal(2, mixed.History.Count);
        Assert.Equal(Chapter(2), mixed.Current["Prop-0001"].Chapter);

        Assert.Equal(WorkLedger.Keys.Count, read.Count);
        Assert.All(WorkLedger.Keys, key => Assert.True(read.ContainsKey(key), key));
    }

    [Fact]
    public async Task ReadingIsAlwaysAcrossEveryVolumeNotJustTheLatest()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string first = await VolumeAsync(fixture, work.Id);
        string second = await VolumeAsync(fixture, work.Id);
        string third = await VolumeAsync(fixture, work.Id);

        int chapter = 0;

        foreach (string volume in new[] { first, second, third })
        {
            fixture.Ledger.Commit(work.Id, volume, Changes(
                (WorkLedger.CharacterStatesKey, [Row(++chapter, "Character", "Character-0001")])));
        }

        Assert.Equal(
            3,
            fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History.Count);

        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, second));
    }

    [Fact]
    public async Task TheAggregateCacheIsIncrementalSoTheOtherShardsAreNotReadAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")])));

        _ = fixture.Ledger.Read(work.Id);

        WorkLedgerState untouched = fixture.Ledger.State(work.Id, WorkLedger.SecretsKey);

        fixture.Store.Reads.Clear();

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(2, "Character", "Character-0001")])));

        IReadOnlyDictionary<string, WorkLedgerState> read = fixture.Ledger.Read(work.Id);

        Assert.Equal(2, read[WorkLedger.CharacterStatesKey].History.Count);
        Assert.Same(untouched, read[WorkLedger.SecretsKey]);

        Assert.DoesNotContain(
            fixture.Layout.ShardFile(work.Id, WorkLedger.SecretsKey, volume),
            fixture.Store.Reads);
    }

    [Fact]
    public async Task TheCacheOnlyMovesAfterTheCommitLands()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        BrittleStore brittle = new(fixture.Store);
        WorkLedgerStore ledger = new(fixture.Storage, fixture.Entities, brittle);

        _ = ledger.Read(work.Id);

        brittle.Fail = true;

        Assert.Throws<IOException>(() => ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")]))));

        Assert.Empty(ledger.State(work.Id, WorkLedger.CharacterStatesKey).History);
        Assert.False(File.Exists(fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, volume)));

        brittle.Fail = false;

        ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")])));

        Assert.Single(ledger.State(work.Id, WorkLedger.CharacterStatesKey).History);
    }

    [Fact]
    public async Task TheWalGoesDownFirstAndIsDeletedOnceTheShardsAreThere()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        fixture.Store.Writes.Clear();

        await fixture.Ledger.CommitAsync(
            work.Id,
            volume,
            Changes((WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")])),
            Token);

        string wal = fixture.Layout.WalFile(work.Id);
        string shard = fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, volume);

        Assert.Equal(wal, fixture.Store.Writes[0]);
        Assert.Contains(shard, fixture.Store.Writes);
        Assert.True(
            fixture.Store.Writes.IndexOf(wal) < fixture.Store.Writes.IndexOf(shard),
            string.Join(" / ", fixture.Store.Writes));

        Assert.Contains(wal, fixture.Store.Deletes);
        Assert.False(File.Exists(wal));
    }

    [Fact]
    public async Task AnInterruptedWriteBackIsFinishedWhenTheWorkIsOpenedAndReplayingItTwiceChangesNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        Pending(fixture, work.Id, volume, Row(1, "Character", "Character-0001"));

        fixture.Store.Reads.Clear();

        Assert.True(await fixture.Ledger.RecoverAsync(work.Id, Token));

        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, volume));
        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));
        Assert.False(await fixture.Ledger.RecoverAsync(work.Id, Token));

        Pending(fixture, work.Id, volume, Row(1, "Character", "Character-0001"));

        Assert.True(fixture.Ledger.Recover(work.Id));
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, volume));
    }

    [Fact]
    public async Task OpeningTheWorkInTheCatalogFinishesTheInterruptedWriteBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        Pending(fixture, work.Id, volume, Row(1, "Character", "Character-0001"));

        CatalogViewModel viewModel = fixture.ViewModel();

        fixture.Scope.Activate(work.Id, work.Title);

        await viewModel.ActivateCommand.ExecuteAsync(null);

        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, volume));
    }

    [Fact]
    public async Task OpeningAWorkCostsOneLookAtTheWalAndNeverScansAFolder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Store.Reads.Clear();

        Assert.False(fixture.Ledger.Recover(work.Id));

        Assert.Equal([fixture.Layout.WalFile(work.Id)], fixture.Store.Reads);
    }

    [Fact]
    public async Task TheDisplayNameComesFromTheIndexOrTheRegistryAndTheShardKeepsOnlyIds()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "林昭",
            null,
            Token);

        WorkEntityRow prop = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "玄铁剑",
            Chapter(1),
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.PropsKey, [Row(1, "Prop", prop.Id, ("To", character.Id))])));

        Assert.Equal("林昭", fixture.Ledger.Display(work.Id, character.Id));
        Assert.Equal("玄铁剑", fixture.Ledger.Display(work.Id, prop.Id));

        string shard = fixture.Layout.ShardFile(work.Id, WorkLedger.PropsKey, volume);
        string body = File.ReadAllText(shard);

        Assert.DoesNotContain("林昭", body, StringComparison.Ordinal);
        Assert.DoesNotContain("玄铁剑", body, StringComparison.Ordinal);
        Assert.Contains(prop.Id, body, StringComparison.Ordinal);

        Assert.True(fixture.Entities.Rename(work.Id, prop.Id, "黑剑"));

        Assert.Equal("黑剑", fixture.Ledger.Display(work.Id, prop.Id));
        Assert.Equal(body, File.ReadAllText(shard));
        Assert.Equal(prop.Id, fixture.Entities.Find(work.Id, prop.Id)!.Id);
    }

    [Fact]
    public async Task AnIdNobodyKnowsIsShownAsItselfAndReportedAsANotice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.Equal("Character-0404", fixture.Ledger.Display(work.Id, "Character-0404"));

        AgentIssue issue = Assert.Single(fixture.Ledger.Unknown(work.Id, ["Character-0404", "Character-0404", ""]));

        Assert.Equal(WorkLedgerRules.EntityMissing, issue.RuleKey);
        Assert.Equal(AgentIssueSeverity.Notice, issue.Severity);
        Assert.Equal(["Character-0404"], issue.Arguments);
    }

    [Fact]
    public async Task TheRegistryHandsOutNumbersThatNeverGoBackwards()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkEntityRow first = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "剑",
            Chapter(1),
            WorkEntityOrigin.Declared);

        WorkEntityRow second = fixture.Entities.Append(
            work.Id,
            WorkLedger.SecretKind,
            "身世",
            Chapter(1),
            WorkEntityOrigin.Authored);

        Assert.Equal(WorkIdentity.Compose(WorkLedger.PropKind, 1), first.Id);
        Assert.Equal(WorkIdentity.Compose(WorkLedger.SecretKind, 1), second.Id);

        WorkEntityRow third = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "刀",
            Chapter(2),
            WorkEntityOrigin.Declared);

        Assert.True(fixture.Entities.Remove(work.Id, third.Id));

        WorkEntityRow fourth = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "枪",
            Chapter(3),
            WorkEntityOrigin.Declared);

        Assert.NotEqual(third.Id, fourth.Id);
        Assert.Throws<ArgumentException>(() => fixture.Entities.Append(
            work.Id,
            WorkDomains.CharacterKey,
            "错的类别",
            Chapter(1),
            WorkEntityOrigin.Authored));
    }

    [Fact]
    public async Task MergingTwoEntitiesMovesTheHistoryOntoTheTargetAndDropsTheSource()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        WorkEntityRow target = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "玄铁剑",
            Chapter(1),
            WorkEntityOrigin.Declared);

        WorkEntityRow source = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "那把黑剑",
            Chapter(2),
            WorkEntityOrigin.Declared);

        WorkEntityRow secret = fixture.Entities.Append(
            work.Id,
            WorkLedger.SecretKind,
            "身世",
            Chapter(1),
            WorkEntityOrigin.Declared);

        WorkLedgerEntry knowers = Row(3, "Secret", secret.Id);

        knowers.Fields["Knowers"] = List(["Character-0001", source.Id]);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.PropsKey, [Row(1, "Prop", target.Id), Row(2, "Prop", source.Id)]),
            (WorkLedger.SecretsKey, [knowers])));

        Assert.True(fixture.Ledger.Merge(work.Id, source.Id, target.Id));

        WorkLedgerState props = fixture.Ledger.State(work.Id, WorkLedger.PropsKey);

        Assert.Equal(2, props.History.Count);
        Assert.All(
            props.History,
            entry => Assert.Equal(target.Id, WorkLedgerStore.Text(entry, "Prop")));

        Assert.Null(fixture.Entities.Find(work.Id, source.Id));
        Assert.NotNull(fixture.Entities.Find(work.Id, target.Id));
        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));

        WorkLedgerEntry kept = Assert.Single(fixture.Ledger.State(work.Id, WorkLedger.SecretsKey).History);

        Assert.Equal(
            ["Character-0001", target.Id],
            kept.Fields["Knowers"].EnumerateArray().Select(value => value.GetString()));

        Assert.False(fixture.Ledger.Merge(work.Id, target.Id, target.Id));
        Assert.False(fixture.Ledger.Merge(work.Id, target.Id, secret.Id));
    }

    [Fact]
    public async Task AMergeCutShortIsFinishedOnRecoveryAndTheSourceDoesNotLingerInTheRegister()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        WorkEntityRow target = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "玄铁剑",
            Chapter(1),
            WorkEntityOrigin.Declared);

        WorkEntityRow source = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "那把黑剑",
            Chapter(2),
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.PropsKey, [Row(1, "Prop", target.Id), Row(2, "Prop", source.Id)])));

        string shard = fixture.Layout.ShardFile(work.Id, WorkLedger.PropsKey, volume);

        BrittleStore brittle = new(fixture.Store)
        {
            Reject = path => string.Equals(path, shard, StringComparison.Ordinal)
        };

        WorkLedgerStore cut = new(fixture.Storage, fixture.Entities, brittle);

        Assert.Throws<IOException>(() => cut.Merge(work.Id, source.Id, target.Id));
        Assert.True(File.Exists(fixture.Layout.WalFile(work.Id)));
        Assert.NotNull(fixture.Entities.Find(work.Id, source.Id));

        fixture.Ledger.Forget();

        Assert.True(fixture.Ledger.Recover(work.Id));

        Assert.Null(fixture.Entities.Find(work.Id, source.Id));
        Assert.All(
            fixture.Ledger.State(work.Id, WorkLedger.PropsKey).History,
            entry => Assert.Equal(target.Id, WorkLedgerStore.Text(entry, "Prop")));
        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));
    }

    [Fact]
    public void EveryLedgerPathComesFromTheLayoutAndGuardsItsKeys()
    {
        using WorksFixture fixture = new();

        string ledger = fixture.Layout.LedgerDirectory("Work-0001");

        Assert.StartsWith(fixture.Layout.WorkDirectory("Work-0001"), ledger, StringComparison.Ordinal);
        Assert.StartsWith(fixture.Layout.CacheRoot, fixture.Layout.PackageDirectory("Work-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.EntitiesFile("Work-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.WalFile("Work-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.AuditDirectory("Work-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.IssueFile("Work-0001", "Volume-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.SummaryFile("Work-0001", "Volume-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.MilestoneFile("Work-0001", "Volume-0001"), StringComparison.Ordinal);
        Assert.StartsWith(ledger, fixture.Layout.ArchiveFile("Work-0001", "Volume-0001"), StringComparison.Ordinal);

        Assert.Throws<ArgumentException>(() =>
            fixture.Layout.ShardFile("Work-0001", WorkDomains.CharacterKey, "Volume-0001"));
        Assert.Throws<ArgumentException>(() =>
            fixture.Layout.ShardFile("Work-0001", WorkLedger.PropsKey, "Chapter-0001"));
        Assert.Throws<ArgumentException>(() => fixture.Layout.PackageDirectory("Nope"));
        Assert.Throws<ArgumentException>(() => fixture.Layout.SummaryFile("Work-0001", "Nope"));
    }

    [Fact]
    public async Task DroppingTheIndexCachesDropsTheLedgerCachesWithThem()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")])));

        fixture.Entities.Append(work.Id, WorkLedger.PropKind, "剑", Chapter(1), WorkEntityOrigin.Declared);

        WorkLedgerState before = fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey);

        fixture.Storage.Forget();

        WorkLedgerState after = fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey);

        Assert.NotSame(before, after);
        Assert.Single(after.History);
        Assert.Single(fixture.Entities.All(work.Id));
    }

    [Fact]
    public async Task TwoWriteBacksOnTheSameWorkQueueUpInsteadOfInterleaving()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        Task first = Task.Run(
            () => fixture.Ledger.Commit(work.Id, volume, Changes(
                (WorkLedger.CharacterStatesKey, [Row(1, "Character", "Character-0001")]))),
            Token);

        Task second = Task.Run(
            () => fixture.Ledger.Commit(work.Id, volume, Changes(
                (WorkLedger.CharacterStatesKey, [Row(2, "Character", "Character-0001")]))),
            Token);

        await Task.WhenAll(first, second);

        Assert.Equal(2, fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, volume).Count);
        Assert.False(File.Exists(fixture.Layout.WalFile(work.Id)));

        Assert.Equal(
            [Chapter(1), Chapter(2)],
            fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History.Select(entry => entry.Chapter));
    }

    [Fact]
    public async Task DroppingAChapterTakesItsRecordsInEveryPartitionWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        string first = await ChapterAsync(fixture, work.Id, volume);
        string second = await ChapterAsync(fixture, work.Id, volume);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey,
                [At(first, "Character", "Character-0001"), At(second, "Character", "Character-0001")]),
            (WorkLedger.PropsKey, [At(first, "Prop", "Prop-0001")])));

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.ChapterKey, first, Token));

        Assert.Equal(
            [second],
            fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History.Select(entry => entry.Chapter));

        Assert.Empty(fixture.Ledger.State(work.Id, WorkLedger.PropsKey).History);
        Assert.False(File.Exists(fixture.Layout.ShardFile(work.Id, WorkLedger.PropsKey, volume)));
    }

    [Fact]
    public async Task DroppingAVolumeTakesEveryShardUnderItWithoutTouchingTheOtherVolumes()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string first = await VolumeAsync(fixture, work.Id);
        string second = await VolumeAsync(fixture, work.Id);
        string early = await ChapterAsync(fixture, work.Id, first);
        string late = await ChapterAsync(fixture, work.Id, second);

        fixture.Ledger.Commit(work.Id, first, Changes(
            (WorkLedger.CharacterStatesKey, [At(early, "Character", "Character-0001")])));

        fixture.Ledger.Commit(work.Id, second, Changes(
            (WorkLedger.CharacterStatesKey, [At(late, "Character", "Character-0001")])));

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.VolumeKey, first, Token));

        Assert.False(File.Exists(fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, first)));
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, second));

        Assert.Equal(
            [late],
            fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History.Select(entry => entry.Chapter));
    }

    [Fact]
    public async Task RecoveringALegacyMovedChapterCarriesItsRecordsOver()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string first = await VolumeAsync(fixture, work.Id);
        string second = await VolumeAsync(fixture, work.Id);
        string chapter = await ChapterAsync(fixture, work.Id, first);

        fixture.Ledger.Commit(work.Id, first, Changes(
            (WorkLedger.CharacterStatesKey, [At(chapter, "Character", "Character-0001")]),
            (WorkLedger.PropsKey, [At(chapter, "Prop", "Prop-0001")])));

        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, rows =>
        {
            rows.Single(row => row.Id == chapter).ParentId = second;

            return true;
        });
        Assert.True(fixture.Ledger.Relocate(work.Id, chapter, first, second));

        Assert.False(File.Exists(fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, first)));
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, second));
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.PropsKey, second));

        Assert.Equal(
            [chapter],
            fixture.Ledger.State(work.Id, WorkLedger.PropsKey).History.Select(entry => entry.Chapter));
    }

    [Fact]
    public async Task ReorderingInsideTheSameVolumeLeavesTheShardsAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        string first = await ChapterAsync(fixture, work.Id, volume);
        string second = await ChapterAsync(fixture, work.Id, volume);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.CharacterStatesKey, [At(first, "Character", "Character-0001")])));

        string path = fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, volume);

        fixture.Store.Writes.Clear();

        Assert.False(await fixture.Structure.MoveAsync(
            work.Id,
            WorkDomains.ChapterKey,
            second,
            volume,
            0,
            Token));

        Assert.DoesNotContain(path, fixture.Store.Writes);
        Assert.Single(fixture.Ledger.Shard(work.Id, WorkLedger.CharacterStatesKey, volume));
    }

    [Fact]
    public async Task DroppingTheFirstChapterMovesTheRegistryPointerOnOrDropsTheEntity()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        string first = await ChapterAsync(fixture, work.Id, volume);
        string second = await ChapterAsync(fixture, work.Id, volume);

        WorkEntityRow carried = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "剑",
            first,
            WorkEntityOrigin.Declared);

        WorkEntityRow only = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "钥匙",
            first,
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(work.Id, volume, Changes(
            (WorkLedger.PropsKey,
            [
                At(first, "Prop", carried.Id),
                At(second, "Prop", carried.Id),
                At(first, "Prop", only.Id)
            ])));

        Assert.Equal(2, fixture.Ledger.Records(work.Id, carried.Id));
        Assert.Equal(1, fixture.Ledger.Records(work.Id, only.Id));

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.ChapterKey, first, Token));

        Assert.Equal(second, fixture.Entities.Find(work.Id, carried.Id)!.FirstChapter);
        Assert.Null(fixture.Entities.Find(work.Id, only.Id));
    }

    [Fact]
    public async Task TheTrailKeepsEveryShardRowWhileTheCutOffStopsRightBeforeTheChapter()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volumeId = await VolumeAsync(fixture, work.Id);
        string first = await ChapterAsync(fixture, work.Id, volumeId);
        string second = await ChapterAsync(fixture, work.Id, volumeId);

        fixture.Ledger.Commit(
            work.Id,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PlaceStatesKey] = [At(first, "Place", "Place-0001")]
            });

        fixture.Ledger.Commit(
            work.Id,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PlaceStatesKey] = [At(second, "Place", "Place-0001")]
            });

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = fixture.Ledger.Trail(work.Id);

        Assert.Equal(2, trail[WorkLedger.PlaceStatesKey].Count);
        Assert.Single(fixture.Ledger.State(work.Id, WorkLedger.PlaceStatesKey).History);

        Assert.Equal(
            [second],
            WorkLedgerStore.Declared(trail, second)[WorkLedger.PlaceStatesKey]
                .Select(entry => entry.Chapter));

        WorkLedgerState upto = WorkLedgerStore.Upto(trail, second)[WorkLedger.PlaceStatesKey];

        Assert.Equal([first], upto.History.Select(entry => entry.Chapter));
        Assert.Equal(first, Assert.Single(upto.Current.Values).Chapter);

        Assert.Empty(WorkLedgerStore.Upto(trail, first)[WorkLedger.PlaceStatesKey].History);
        Assert.Empty(WorkLedgerStore.Declared(trail, "Chapter-0404"));
    }

    [Fact]
    public async Task TwoMovesOfTheSameCharacterInOneChapterAreBothKeptInTheOrderTheyWereDeclared()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> moves = Changes(
            (WorkLedger.CharacterPlacesKey,
            [
                Row(1, "Character", "Character-0001", ("To", "Place-0002")),
                Row(1, "Character", "Character-0001", ("To", "Place-0003"))
            ]));

        fixture.Ledger.Commit(work.Id, volume, moves);

        WorkLedgerState state = fixture.Ledger.State(work.Id, WorkLedger.CharacterPlacesKey);

        Assert.Equal(
            ["Place-0002", "Place-0003"],
            state.History.Select(entry => WorkLedgerStore.Text(entry, "To")));
        Assert.Equal("Place-0003", WorkLedgerStore.Text(state.Current["Character-0001"], "To"));

        fixture.Ledger.Commit(work.Id, volume, moves);

        Assert.Equal(2, fixture.Ledger.Shard(work.Id, WorkLedger.CharacterPlacesKey, volume).Count);
        Assert.Equal(2, fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterPlacesKey].Count);
        Assert.Equal(2, fixture.Ledger.State(work.Id, WorkLedger.CharacterPlacesKey).History.Count);
        fixture.Ledger.Forget();
        Assert.Equal(2, fixture.Ledger.State(work.Id, WorkLedger.CharacterPlacesKey).History.Count);
    }

    [Fact]
    public async Task ARepeatedCommitPublishesOnlyNewRowsAndKeepsUnchangedSnapshots()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        WorkLedgerEntry first = Row(1, "Character", "Character-0001", ("To", "Place-0001"));
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterPlacesKey, [first])));
        var old = fixture.Ledger.Trail(work.Id);
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterPlacesKey,
            [first, Row(2, "Character", "Character-0001", ("To", "Place-0002")),
                Row(2, "Character", "Character-0001", ("To", "Place-0003"))])));
        Assert.Single(old[WorkLedger.CharacterPlacesKey]);
        string[] hot = [.. fixture.Ledger.State(work.Id, WorkLedger.CharacterPlacesKey).History
            .Select(entry => WorkLedgerStore.Text(entry, "To"))];
        Assert.Equal(["Place-0001", "Place-0002", "Place-0003"], hot);
        fixture.Ledger.Forget();
        Assert.Equal(hot, fixture.Ledger.State(work.Id, WorkLedger.CharacterPlacesKey).History
            .Select(entry => WorkLedgerStore.Text(entry, "To")));
    }

    private static async Task<string> ChapterAsync(WorksFixture fixture, string workId, string volumeId)
    {
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            null,
            Token))!;

        return chapter.Id;
    }

    private static WorkLedgerEntry At(string chapterId, string anchor, string anchorId)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields[anchor] = WorkPlaceholders.Word(anchorId);

        return entry;
    }

    private static async Task<string> VolumeAsync(WorksFixture fixture, string workId)
    {
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        return volume.Id;
    }

    private static string Chapter(int number)
    {
        return WorkIdentity.Compose(WorkDomains.ChapterKey, number);
    }

    private static WorkLedgerEntry Row(
        int chapter,
        string anchor,
        string anchorId,
        params (string Key, string Value)[] extra)
    {
        WorkLedgerEntry entry = new() { Chapter = Chapter(chapter) };

        entry.Fields[anchor] = WorkPlaceholders.Word(anchorId);

        foreach ((string key, string value) in extra)
        {
            entry.Fields[key] = WorkPlaceholders.Word(value);
        }

        return entry;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TrailAndAggregateReadEachShardOnceAndShareRows(bool trailFirst)
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterStatesKey,
            [Row(1, WorkLedger.CharacterField, "Character-0001")])));
        fixture.Ledger.Forget();
        fixture.Store.Reads.Clear();

        if (trailFirst)
        {
            fixture.Ledger.Trail(work.Id);
            fixture.Ledger.Read(work.Id);
        }
        else
        {
            fixture.Ledger.Read(work.Id);
            fixture.Ledger.Trail(work.Id);
        }

        string path = fixture.Layout.ShardFile(work.Id, WorkLedger.CharacterStatesKey, volume);
        Assert.Single(fixture.Store.Reads, read => read == path);
        Assert.Same(fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey][0],
            fixture.Ledger.Read(work.Id)[WorkLedger.CharacterStatesKey].History[0]);
    }

    [Fact]
    public async Task CommitPublishesNewSnapshotsAndDoesNotChangeTheOldReadersOrKeepTheCallersRows()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterStatesKey,
            [Row(1, WorkLedger.CharacterField, "Character-0001")])));

        var oldTrail = fixture.Ledger.Trail(work.Id);
        var oldAggregate = fixture.Ledger.Read(work.Id);
        WorkLedgerEntry added = Row(2, WorkLedger.CharacterField, "Character-0002");
        fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterStatesKey, [added])));
        added.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word("不能回填");

        Assert.Single(oldTrail[WorkLedger.CharacterStatesKey]);
        Assert.Single(oldAggregate[WorkLedger.CharacterStatesKey].History);
        Assert.Equal(2, fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey].Count);
        Assert.Equal("Character-0002", WorkLedgerStore.Text(fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey][1], WorkLedger.CharacterField));
        Assert.NotSame(oldTrail, fixture.Ledger.Trail(work.Id));
        Assert.NotSame(oldAggregate, fixture.Ledger.Read(work.Id));
    }

    [Fact]
    public async Task PublishedRowsDoNotDependOnTheCallersJsonDocumentLifetime()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        string volume = await VolumeAsync(fixture, work.Id);
        fixture.Ledger.Trail(work.Id);
        fixture.Ledger.Read(work.Id);

        using (JsonDocument document = JsonDocument.Parse("{\"name\":\"Character-0001\"}"))
        {
            WorkLedgerEntry entry = new() { Chapter = Chapter(1) };
            entry.Fields[WorkLedger.CharacterField] = document.RootElement.GetProperty("name");
            fixture.Ledger.Commit(work.Id, volume, Changes((WorkLedger.CharacterStatesKey, [entry])));
        }

        Assert.Equal("Character-0001", WorkLedgerStore.Text(
            Assert.Single(fixture.Ledger.Trail(work.Id)[WorkLedger.CharacterStatesKey]),
            WorkLedger.CharacterField));
        Assert.Equal("Character-0001", WorkLedgerStore.Text(
            Assert.Single(fixture.Ledger.State(work.Id, WorkLedger.CharacterStatesKey).History),
            WorkLedger.CharacterField));
    }

    private static JsonElement List(IReadOnlyList<string> values)
    {
        using JsonDocument document = JsonDocument.Parse(
            "[" + string.Join(",", values.Select(value => "\"" + value + "\"")) + "]");

        return document.RootElement.Clone();
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Changes(
        params (string Partition, IReadOnlyList<WorkLedgerEntry> Entries)[] parts)
    {
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> changes = new(StringComparer.Ordinal);

        foreach ((string partition, IReadOnlyList<WorkLedgerEntry> entries) in parts)
        {
            changes[partition] = entries;
        }

        return changes;
    }

    private static void Pending(WorksFixture fixture, string workId, string volumeId, WorkLedgerEntry entry)
    {
        BrittleStore brittle = new(fixture.Store)
        {
            Reject = path => !string.Equals(path, fixture.Layout.WalFile(workId), StringComparison.Ordinal)
        };

        WorkLedgerStore ledger = new(fixture.Storage, fixture.Entities, brittle);

        Assert.Throws<IOException>(() => ledger.Commit(
            workId,
            volumeId,
            Changes((WorkLedger.CharacterStatesKey, [entry]))));

        Assert.True(File.Exists(fixture.Layout.WalFile(workId)));

        fixture.Ledger.Forget();
    }

    private sealed class BrittleStore : IJsonStore
    {
        private readonly IJsonStore _inner;

        public BrittleStore(IJsonStore inner)
        {
            _inner = inner;
        }

        public bool Fail { get; set; }

        public Func<string, bool>? Reject { get; set; }

        public T? Read<T>(string filePath, JsonTypeInfo<T> typeInfo) where T : class
        {
            return _inner.Read(filePath, typeInfo);
        }

        public void Write<T>(string filePath, T value, JsonTypeInfo<T> typeInfo) where T : class
        {
            if (Fail || Reject?.Invoke(filePath) == true)
            {
                throw new IOException("测试用写入失败");
            }

            _inner.Write(filePath, value, typeInfo);
        }

        public void Delete(string filePath)
        {
            _inner.Delete(filePath);
        }
    }
}
