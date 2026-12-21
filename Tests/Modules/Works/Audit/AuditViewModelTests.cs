using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public class AuditViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task WithoutASweepThePageSaysSoAndListsNothing()
    {
        using WorksFixture fixture = new();

        AuditViewModel viewModel = fixture.ViewModelAudit();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Findings);
        Assert.Equal(WorksPackageText.StatusAuditNever, viewModel.Status);
    }

    [Fact]
    public async Task SweepingListsTheFindingsAndLeavingOneMarksItWithoutDroppingIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        AuditViewModel viewModel = fixture.ViewModelAudit();

        await viewModel.SweepCommand.ExecuteAsync(null);

        AuditFindingRow row = Assert.Single(viewModel.Findings);

        Assert.Equal(book.SecondId, row.Chapter);
        Assert.False(row.Ignored);
        Assert.Contains(book.SecondId, row.Message, StringComparison.Ordinal);
        Assert.Equal(
            WorksPackageText.StatusAuditDone(WorkAllocation.Count(2), WorkAllocation.Count(1)),
            viewModel.Status);

        viewModel.SelectedFinding = row;

        await viewModel.IgnoreCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(viewModel.Findings).Ignored);

        viewModel.SelectedFinding = viewModel.Findings[0];

        await viewModel.RestoreCommand.ExecuteAsync(null);

        Assert.False(Assert.Single(viewModel.Findings).Ignored);
    }

    [Fact]
    public async Task ThePageComesBackToTheLastSweepAfterItIsReopened()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.ViewModelAudit().SweepCommand.ExecuteAsync(null);

        AuditViewModel reopened = fixture.ViewModelAudit();

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Single(reopened.Findings);
        Assert.Contains(book.SecondId, Assert.Single(reopened.Findings).Chapter, StringComparison.Ordinal);
        Assert.NotEqual(WorksPackageText.StatusAuditNever, reopened.Run);
    }

    [Fact]
    public async Task AFindingWhoseChapterWasDeletedDropsOffThePageWithoutRewritingTheRecord()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.ViewModelAudit().SweepCommand.ExecuteAsync(null);

        Assert.True(await fixture.Removals.RemoveAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.SecondId,
            Token));

        AuditViewModel reopened = fixture.ViewModelAudit();

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Empty(reopened.Findings);
        Assert.Equal(
            WorksPackageText.StatusAuditDangling(WorkAllocation.Count(1)),
            reopened.Status);

        Assert.Single(fixture.Audits.Latest(book.WorkId)!.Issues);
    }

    [Fact]
    public async Task LoadingFillsTheBoundFindingsFromTheInterfaceThread()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.ViewModelAudit().SweepCommand.ExecuteAsync(null);

        AuditViewModel reopened = fixture.ViewModelAudit();

        await UIThread.RunAsync(async () =>
        {
            IReadOnlyList<ICollectionView> bound = UIThread.Watch(reopened.Findings);

            await reopened.LoadCommand.ExecuteAsync(null);

            Assert.Single(bound);
        });

        Assert.Equal(book.SecondId, Assert.Single(reopened.Findings).Chapter);
    }

    [Fact]
    public async Task OpeningAFindingBringsUpTheChapterItPointsAt()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            Book book = await SeedAsync(fixture);

            AuditViewModel viewModel = fixture.ViewModelAudit();

            await viewModel.SweepCommand.ExecuteAsync(null);

            viewModel.SelectedFinding = Assert.Single(viewModel.Findings);

            await viewModel.OpenCommand.ExecuteAsync(null);

            Assert.Contains(
                fixture.Documents.Tabs,
                tab => tab.Id == ProsePages.TabId(book.WorkId, book.SecondId));
        });
    }

    private sealed record Book(string WorkId, string VolumeId, string FirstId, string SecondId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        fixture.Manuscript.TryWrite(work.Id, first.Id, "山门前的雪停了，他抬头看向石阶尽头。");
        fixture.Manuscript.TryWrite(work.Id, second.Id, "客栈的灯芯爆了一下，桌上的茶已经凉透。");

        WorkEntityRow secret = fixture.Entities.Append(
            work.Id,
            WorkLedger.SecretKind,
            "旧年的约定",
            first.Id,
            WorkEntityOrigin.Declared);

        Commit(fixture, work.Id, volume.Id, first.Id, secret.Id, "Revealed");
        Commit(fixture, work.Id, volume.Id, second.Id, secret.Id, "Hidden");

        return new Book(work.Id, volume.Id, first.Id, second.Id);
    }

    private static void Commit(
        WorksFixture fixture,
        string workId,
        string volumeId,
        string chapterId,
        string secretId,
        string status)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields["Secret"] = WorkPlaceholders.Word(secretId);
        entry.Fields["Status"] = WorkPlaceholders.Word(status);

        fixture.Ledger.Commit(
            workId,
            volumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.SecretsKey] = [entry]
            });
    }
}
