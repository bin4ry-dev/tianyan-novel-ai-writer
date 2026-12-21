using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksIssuesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeletingAChapterTakesItsIssuesWithItEvenTheOnesTheReaderSilenced()
    {
        using WorksFixture fixture = new();

        Shelf shelf = await SeedAsync(fixture);

        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            [WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, "玄铁剑")]);
        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Sibling,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭")]);

        Assert.True(fixture.Issues.Ignore(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            WorkLedgerRules.EntityMissing,
            true));

        await fixture.Removals.RemoveAsync(shelf.WorkId, WorkDomains.ChapterKey, shelf.Chapter, Token);

        WorkIssueRow kept = Assert.Single(fixture.Issues.Rows(shelf.WorkId, shelf.FirstVolume));

        Assert.Equal(shelf.Sibling, kept.Chapter);
        Assert.Equal(0, fixture.Issues.Align(shelf.WorkId));
    }

    [Fact]
    public async Task RecoveringALegacyMovedChapterCarriesItsIssuesAndWhatTheReaderSilenced()
    {
        using WorksFixture fixture = new();

        Shelf shelf = await SeedAsync(fixture);

        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            [WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, "玄铁剑")]);

        Assert.True(fixture.Issues.Ignore(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            WorkLedgerRules.EntityMissing,
            true));

        fixture.Storage.Mutate(shelf.WorkId, WorkDomains.ChapterKey, rows =>
        {
            rows.Single(row => row.Id == shelf.Chapter).ParentId = shelf.SecondVolume;

            return true;
        });
        Assert.Equal(1, fixture.Issues.Relocate(shelf.WorkId, shelf.Chapter, shelf.SecondVolume));

        Assert.Empty(fixture.Issues.Rows(shelf.WorkId, shelf.FirstVolume));
        Assert.False(File.Exists(fixture.Layout.IssueFile(shelf.WorkId, shelf.FirstVolume)));

        WorkIssueRow moved = Assert.Single(fixture.Issues.Rows(shelf.WorkId, shelf.SecondVolume));

        Assert.Equal(shelf.Chapter, moved.Chapter);
        Assert.Equal(nameof(AgentIssueState.Ignored), moved.State);
    }

    [Fact]
    public async Task TheRepairMovesIssuesFiledUnderTheWrongVolumeAndDropsTheOnesOfAGoneChapter()
    {
        using WorksFixture fixture = new();

        Shelf shelf = await SeedAsync(fixture);

        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            [WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, "玄铁剑")]);
        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            "Chapter-0404",
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭")]);

        fixture.Storage.Mutate(
            shelf.WorkId,
            WorkDomains.ChapterKey,
            entries =>
            {
                entries.First(entry => entry.Id == shelf.Chapter).ParentId = shelf.SecondVolume;

                return true;
            });

        Assert.Equal(2, fixture.Issues.Align(shelf.WorkId));

        Assert.Empty(fixture.Issues.Rows(shelf.WorkId, shelf.FirstVolume));
        Assert.Equal(shelf.Chapter, Assert.Single(fixture.Issues.Rows(shelf.WorkId, shelf.SecondVolume)).Chapter);
        Assert.Equal(0, fixture.Issues.Align(shelf.WorkId));
    }

    [Fact]
    public async Task DiscardingAVolumeLeavesNoBackupBehindToComeBack()
    {
        using WorksFixture fixture = new();

        Shelf shelf = await SeedAsync(fixture);

        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Chapter,
            [WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, "玄铁剑")]);
        fixture.Issues.Report(
            shelf.WorkId,
            shelf.FirstVolume,
            shelf.Sibling,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭")]);

        string path = fixture.Layout.IssueFile(shelf.WorkId, shelf.FirstVolume);

        File.Delete(path);

        Assert.True(File.Exists(path + JsonStore.BackupSuffix));
        Assert.NotEmpty(fixture.Issues.Rows(shelf.WorkId, shelf.FirstVolume));

        Assert.True(fixture.Issues.Discard(shelf.WorkId, shelf.FirstVolume));

        Assert.False(File.Exists(path + JsonStore.BackupSuffix));
        Assert.Empty(fixture.Issues.Rows(shelf.WorkId, shelf.FirstVolume));
    }

    private sealed record Shelf(string WorkId, string FirstVolume, string SecondVolume, string Chapter, string Sibling);

    private static async Task<Shelf> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry first = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            first.Id,
            null,
            Token))!;

        WorkIndexEntry sibling = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            first.Id,
            null,
            Token))!;

        return new Shelf(work.Id, first.Id, second.Id, chapter.Id, sibling.Id);
    }
}
