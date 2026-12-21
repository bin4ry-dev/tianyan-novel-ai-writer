using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Modules.Works;

public class LedgerViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RepeatedEquivalentFiltersPreserveCollectionIdentityAndAvoidRedundantNotifications()
    {
        using WorksFixture fixture = new();
        (string workId, _) = await SeedAsync(fixture);
        fixture.Entities.Append(workId, WorkLedger.PropKind, "玄铁剑", "Chapter-0001", WorkEntityOrigin.Declared);
        LedgerViewModel viewModel = Create(fixture);
        await viewModel.LoadCommand.ExecuteAsync(null);
        var collection = viewModel.Entities;
        LedgerEntityRow row = Assert.Single(collection);
        int notifications = 0;
        collection.CollectionChanged += (_, _) => notifications++;
        viewModel.Search = "玄";
        viewModel.Search = "铁";
        viewModel.Search = "剑";
        Assert.Same(collection, viewModel.Entities);
        Assert.Same(row, Assert.Single(viewModel.Entities));
        Assert.Equal(0, notifications);
        viewModel.Search = " 玄";
        Assert.Empty(collection);
        viewModel.Search = "玄";
        Assert.Equal(row, Assert.Single(collection));
    }

    [Fact(Explicit = true)]
    public void ReportEquivalentEntityFiltersWithoutResettingTheCollection()
    {
        ProbeReport report = new("账本实体筛选");
        using WorksFixture fixture = new();
        LedgerViewModel viewModel = Create(fixture);
        LedgerEntityRow[] known = [.. Enumerable.Range(0, 1000).Select(index => new LedgerEntityRow(
            $"Prop-{index:D4}",
            "道具",
            "道具共同名称" + index,
            "Chapter-0001",
            "作者"))];
        typeof(LedgerViewModel).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(field => field.FieldType == typeof(IReadOnlyList<LedgerEntityRow>)).SetValue(viewModel, known);
        int notifications = 0;
        viewModel.Entities.CollectionChanged += (_, _) => notifications++;

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            notifications = 0;
            report.Measure("C25 1000实体100次等价筛选", () =>
            {
                for (int index = 0; index < 100; index++)
                {
                    viewModel.Search = index % 2 == 0 ? "共同" : "名称";
                }

                return true;
            });
            report.Count("集合通知", notifications);
            report.Output("完整结果", string.Join("|", viewModel.Entities.Select(row => row.Id)));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task TheRegistryAndTheStatesLoadForTheOpenWork()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkEntityRow prop = fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [Entry(prop.Id, "Prop", "在鞘中")]
            });

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerEntityRow row = Assert.Single(viewModel.Entities);

        Assert.Equal(prop.Id, row.Id);
        Assert.Equal("玄铁剑", row.Name);
        Assert.Equal(WorksLedgerText.SummaryLedgerDeclared, row.Origin);

        LedgerPartitionRow partition = Assert.Single(viewModel.Partitions);

        Assert.Equal(WorkLedger.PropsKey, partition.Key);
        Assert.False(viewModel.IsLedgerEmpty);
        Assert.False(viewModel.IsRegistryEmpty);

        LedgerRecordRow record = Assert.Single(partition.Records);

        Assert.Equal(prop.Id, record.Entity);
        Assert.Contains("玄铁剑", record.Summary, StringComparison.Ordinal);
        Assert.Contains("在鞘中", record.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APartitionWithoutRecordsNeverGetsABlockOfItsOwn()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Partitions);
        Assert.True(viewModel.IsLedgerEmpty);
        Assert.False(viewModel.IsRegistryEmpty);
    }

    [Fact]
    public async Task AFreshWorkStillGetsBothCellsWithASentenceInEach()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsRegistryEmpty);
        Assert.True(viewModel.IsLedgerEmpty);
        Assert.True(viewModel.IsFaultless);
    }

    [Fact]
    public async Task SiftingDownToNothingSaysTheRegistryIsEmpty()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsRegistryEmpty);

        viewModel.Search = "对不上的词";

        Assert.True(viewModel.IsRegistryEmpty);

        viewModel.Search = string.Empty;

        Assert.False(viewModel.IsRegistryEmpty);
    }

    [Fact]
    public async Task TheSearchBoxSiftsTheRegistryByNameAndById()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        WorkEntityRow sword = fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        fixture.Entities.Append(
            workId,
            WorkLedger.SecretKind,
            "周家血案的真相",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Entities.Count);

        viewModel.Search = "血案";

        Assert.Equal("周家血案的真相", Assert.Single(viewModel.Entities).Name);

        viewModel.Search = sword.Id;

        Assert.Equal(sword.Id, Assert.Single(viewModel.Entities).Id);

        viewModel.Search = string.Empty;

        Assert.Equal(2, viewModel.Entities.Count);
    }

    [Fact]
    public async Task RenamingKeepsTheIdAndDeletingIsRefusedWhileRecordsPointAtIt()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkEntityRow prop = fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "那把黑剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [Entry(prop.Id, "Prop", "在鞘中")]
            });

        LedgerViewModel viewModel = Create(fixture, out RecordingInput input, out RecordingConfirm confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedEntity = viewModel.Entities[0];

        input.Answer = "玄铁剑";

        await viewModel.RenameCommand.ExecuteAsync(null);

        Assert.Equal("玄铁剑", fixture.Entities.Find(workId, prop.Id)!.Name);
        Assert.Contains("玄铁剑", viewModel.Status, StringComparison.Ordinal);

        viewModel.SelectedEntity = viewModel.Entities[0];
        confirm.Answer = true;

        await viewModel.RemoveCommand.ExecuteAsync(null);

        Assert.Equal(WorksLedgerText.StatusLedgerRemoveRefused, viewModel.Status);
        Assert.NotNull(fixture.Entities.Find(workId, prop.Id));
    }

    [Fact]
    public async Task AnAuthoredEntityCanBeCreatedFromThePage()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        LedgerViewModel viewModel = Create(fixture, out RecordingInput input, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        input.Answer = "断水刀";

        await viewModel.CreateCommand.ExecuteAsync(null);

        WorkEntityRow created = Assert.Single(fixture.Entities.All(workId));

        Assert.Equal("断水刀", created.Name);
        Assert.Equal(WorkEntityOrigin.Authored, created.Origin);
        Assert.Equal(WorksLedgerText.SummaryLedgerAuthored, Assert.Single(viewModel.Entities).Origin);
    }

    [Fact]
    public async Task TheDigestGapIsRepairedWhenThePageOpensAndNeverReachesTheProblemCell()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            null,
            Token))!;

        Assert.True(fixture.Manuscript.TryWrite(workId, chapter.Id, "他把刀放回架上，屋里安静下来。"));
        Assert.True(fixture.Manuscript.Mark(workId, chapter.Id, WorkLedgerStanding.Booked));

        Assert.Equal([chapter.Id], fixture.Memory.Absent(workId));

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksLedgerText.StatusLedgerMended(WorkAllocation.Count(1)), viewModel.Status);
        Assert.Empty(fixture.Memory.Absent(workId));
        Assert.Equal(chapter.Id, Assert.Single(fixture.Memory.Digests(workId, volumeId)).Chapter);

        viewModel.Status = string.Empty;

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, viewModel.Status);
    }

    [Fact]
    public async Task TheIndexGapGetsOneRowInTheProblemCellAndItsButtonFillsIt()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            null,
            Token))!;

        Assert.True(fixture.Manuscript.TryWrite(workId, chapter.Id, "他把刀放回架上，屋里安静下来。"));

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerFaultRow row = Single(viewModel, LedgerViewModel.IndexKind);

        Assert.Equal(WorksLedgerText.SectionLedgerIndexes, row.Title);
        Assert.Equal(WorkAllocation.Count(1), row.Count);
        Assert.Contains(chapter.Id, row.Detail, StringComparison.Ordinal);
        Assert.Equal(WorksLedgerText.ButtonLedgerIndex, row.Action);
        Assert.True(row.Stoppable);
        Assert.False(viewModel.IsFaultless);

        await viewModel.MendOneCommand.ExecuteAsync(LedgerViewModel.IndexKind);

        Assert.Equal(WorksLedgerText.StatusLedgerIndexed(WorkAllocation.Count(1)), viewModel.Status);
        Assert.Equal(1, fixture.Vectors.Count(workId));
        Assert.DoesNotContain(
            viewModel.Faults,
            kept => string.Equals(kept.Kind, LedgerViewModel.IndexKind, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AProblemRowShowsUpOnlyWhileItsOwnKindHasSomethingInIt()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            null,
            Token))!;

        Assert.True(fixture.Manuscript.TryWrite(workId, chapter.Id, "他把刀放回架上，屋里安静下来。"));
        Assert.True(fixture.Manuscript.Shake(workId, chapter.Id));

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerFaultRow shaky = Single(viewModel, LedgerViewModel.ShakyKind);

        Assert.Equal(WorksLedgerText.SectionLedgerShaky, shaky.Title);
        Assert.Equal(string.Empty, shaky.Action);
        Assert.False(shaky.Stoppable);

        Assert.Equal(
            WorksLedgerText.SectionLedgerUnbooked,
            Single(viewModel, LedgerViewModel.UnbookedKind).Title);

        Assert.DoesNotContain(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.LooseKind, StringComparison.Ordinal)
                || string.Equals(row.Kind, LedgerViewModel.StaleKind, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACleanBookLeavesTheProblemCellEmpty()
    {
        using WorksFixture fixture = new();

        (string workId, _) = await SeedAsync(fixture);

        fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Faults);
        Assert.True(viewModel.IsFaultless);
    }

    [Fact]
    public async Task TheUnbookedRowCountsFromTheEarliestChapterInReadingOrder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        List<string> written = [];

        for (int volume = 0; volume < 2; volume++)
        {
            WorkIndexEntry shard = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.VolumeKey,
                null,
                null,
                Token))!;

            for (int chapter = 0; chapter < 2; chapter++)
            {
                WorkIndexEntry made = (await fixture.Structure.CreateAsync(
                    work.Id,
                    WorkDomains.ChapterKey,
                    shard.Id,
                    null,
                    Token))!;

                Assert.True(fixture.Manuscript.TryWrite(work.Id, made.Id, "他把刀放回架上。"));

                written.Add(made.Id);
            }
        }

        Assert.True(fixture.Manuscript.Mark(work.Id, written[0], WorkLedgerStanding.Booked));

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerFaultRow row = Single(viewModel, LedgerViewModel.UnbookedKind);

        Assert.Equal(WorkAllocation.Count(3), row.Count);
        Assert.StartsWith(written[1], row.Detail, StringComparison.Ordinal);
        Assert.Equal(
            [written[1], written[2], written[3]],
            row.Detail.Split(" · ").Select(part => part.Split(' ')[0]));
    }

    private static LedgerFaultRow Single(LedgerViewModel viewModel, string kind)
    {
        return Assert.Single(
            viewModel.Faults,
            row => string.Equals(row.Kind, kind, StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutTheBundledModelThePageSaysTheVectorRouteIsOff()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            volumeId,
            null,
            Token))!;

        Assert.True(fixture.Manuscript.TryWrite(workId, chapter.Id, "他把刀放回架上。"));

        LedgerViewModel viewModel = new(
            fixture.Scope,
            fixture.Ledger,
            fixture.Entities,
            fixture.Memory,
            fixture.Issues,
            new WorkVectors(fixture.Storage, new WorkEmbeddingsAbsent(), fixture.Manuscript, fixture.Store),
            new WorkEntityVectors(fixture.Storage, new WorkEmbeddingsAbsent(), fixture.Entries, fixture.Store),
            fixture.Manuscript,
            fixture.Storage,
            fixture.Structure,
            fixture.Runs,
            fixture.Revisions,
            fixture.Input,
            fixture.Confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.DoesNotContain(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.IndexKind, StringComparison.Ordinal));

        await viewModel.MendOneCommand.ExecuteAsync(LedgerViewModel.IndexKind);

        Assert.Equal(WorksLedgerText.StatusLedgerIndexOff, viewModel.Status);
    }

    [Fact]
    public async Task LoadingFillsTheBoundListsFromTheInterfaceThread()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkEntityRow prop = fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [Entry(prop.Id, "Prop", "在鞘中")]
            });

        LedgerViewModel viewModel = Create(fixture);

        await UIThread.RunAsync(async () =>
        {
            IReadOnlyList<ICollectionView> bound = UIThread.Watch(
                viewModel.Entities,
                viewModel.Partitions,
                viewModel.Faults);

            await viewModel.LoadCommand.ExecuteAsync(null);

            viewModel.Search = "玄铁";

            Assert.Equal(3, bound.Count);
        });

        Assert.Equal(prop.Id, Assert.Single(viewModel.Entities).Id);
        Assert.Equal(WorkLedger.PropsKey, Assert.Single(viewModel.Partitions).Key);
    }

    [Fact]
    public async Task EveryPartitionBlockCarriesItsRecordsWithoutASecondDiskRead()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId) = await SeedAsync(fixture);

        WorkEntityRow prop = fixture.Entities.Append(
            workId,
            WorkLedger.PropKind,
            "玄铁剑",
            "Chapter-0001",
            WorkEntityOrigin.Declared);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [Entry(prop.Id, "Prop", "在鞘中")]
            });

        LedgerViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        fixture.Store.Reads.Clear();

        LedgerPartitionRow partition = Assert.Single(viewModel.Partitions);

        Assert.Equal(WorkLedger.PropsKey, partition.Key);
        Assert.Contains("玄铁剑", Assert.Single(partition.Records).Summary, StringComparison.Ordinal);
        Assert.Empty(fixture.Store.Reads);
    }

    private static LedgerViewModel Create(WorksFixture fixture)
    {
        return Create(fixture, out _, out _);
    }

    private static LedgerViewModel Create(
        WorksFixture fixture,
        out RecordingInput input,
        out RecordingConfirm confirm)
    {
        input = new RecordingInput();
        confirm = new RecordingConfirm();

        return new LedgerViewModel(
            fixture.Scope,
            fixture.Ledger,
            fixture.Entities,
            fixture.Memory,
            fixture.Issues,
            fixture.Vectors,
            fixture.EntityVectors,
            fixture.Manuscript,
            fixture.Storage,
            fixture.Structure,
            fixture.Runs,
            fixture.Revisions,
            input,
            confirm);
    }

    private static async Task<(string WorkId, string VolumeId)> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        return (work.Id, volume.Id);
    }

    private static WorkLedgerEntry Entry(string entityId, string anchor, string status)
    {
        WorkLedgerEntry entry = new() { Chapter = "Chapter-0001" };

        entry.Fields[anchor] = WorkPlaceholders.Word(entityId);
        entry.Fields["Status"] = WorkPlaceholders.Word(status);

        return entry;
    }
}
