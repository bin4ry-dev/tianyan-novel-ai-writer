using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogDropTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DroppingAChapterBesideASiblingIsRefused()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId, WorkEntryNode[] chapters) = await SeedAsync(fixture, 3);

        CatalogDrop drop = new(fixture.Storage, _ => { });

        Assert.Null(drop.Placement(new TreeDropRequest(chapters[2], chapters[0], TreeDropPosition.Before)));
        Assert.Null(drop.Placement(new TreeDropRequest(chapters[2], chapters[0], TreeDropPosition.After)));
    }

    [Fact]
    public async Task DroppingAChapterIntoAVolumeCannotChangeItsNumberOrOwner()
    {
        using WorksFixture fixture = new();

        (string workId, _, WorkEntryNode[] chapters) = await SeedAsync(fixture, 2);

        WorkIndexEntry second = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry moved = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            second.Id,
            null,
            Token))!;

        CatalogDrop drop = new(fixture.Storage, _ => { });

        WorkEntryNode target = new(workId, WorkDomains.VolumeKey, second);
        WorkEntryNode dragged = new(workId, WorkDomains.ChapterKey, moved);

        Assert.Null(drop.Placement(new TreeDropRequest(dragged, target, TreeDropPosition.Into)));
        Assert.Null(drop.Placement(new TreeDropRequest(chapters[0], target, TreeDropPosition.Into)));
    }

    [Fact]
    public async Task ADropIsRefusedAcrossWorksAcrossDomainsAndOntoTheWrongParent()
    {
        using WorksFixture fixture = new();

        (string workId, string volumeId, WorkEntryNode[] chapters) = await SeedAsync(fixture, 2);

        CatalogDrop drop = new(fixture.Storage, _ => { });

        WorkEntryNode elsewhere = new(
            "Work-9999",
            WorkDomains.ChapterKey,
            new WorkIndexEntry { Id = chapters[0].Id, ParentId = volumeId });

        WorkEntryNode other = new(
            workId,
            WorkDomains.BlueprintKey,
            new WorkIndexEntry { Id = "Blueprint-0001", ParentId = volumeId });

        Assert.Null(drop.Placement(new TreeDropRequest(elsewhere, chapters[1], TreeDropPosition.After)));
        Assert.Null(drop.Placement(new TreeDropRequest(other, chapters[1], TreeDropPosition.After)));
        Assert.Null(drop.Placement(new TreeDropRequest(chapters[0], other, TreeDropPosition.Into)));
        Assert.Null(drop.Placement(new TreeDropRequest(chapters[0], chapters[0], TreeDropPosition.After)));
        Assert.False(drop.CanDrop(new TreeDropRequest(elsewhere, chapters[1], TreeDropPosition.After)));
        Assert.False(drop.CanDrop(new TreeDropRequest(chapters[0], chapters[1], TreeDropPosition.After)));
    }

    [Fact]
    public async Task TheFilterOnlyLooksAtWhatIsAlreadyLoadedSoNothingElseIsReadOrExpanded()
    {
        using WorksFixture fixture = new();

        (string workId, _, _) = await SeedAsync(fixture, 3);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        work.IsExpanded = false;
        work.Reset();

        TreeSource source = new();

        source.SetRoots(viewModel.Roots);

        int reads = fixture.Store.Reads.Count;

        viewModel.Filter = WorksText.DefaultChapterName(1);

        Assert.NotNull(viewModel.TreeFilter);

        source.ApplyFilter(viewModel.TreeFilter);

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Empty(source.Rows);

        viewModel.Filter = string.Empty;

        Assert.Null(viewModel.TreeFilter);

        source.ApplyFilter(viewModel.TreeFilter);

        Assert.Single(source.Rows);
        Assert.False(source.Rows[0].IsExpanded);
    }

    [Fact]
    public async Task TheFilterKeepsAWorkWhoseOwnTitleMatches()
    {
        using WorksFixture fixture = new();

        (string workId, _, _) = await SeedAsync(fixture, 1);

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Filter = WorksText.DefaultWorkName(1);

        TreeSource source = new();

        source.SetRoots(viewModel.Roots);
        source.ApplyFilter(viewModel.TreeFilter);

        Assert.Single(source.Rows);

        viewModel.Filter = "对不上的字";

        source.ApplyFilter(viewModel.TreeFilter);

        Assert.Empty(source.Rows);
    }

    private static async Task<(string WorkId, string VolumeId, WorkEntryNode[] Chapters)> SeedAsync(
        WorksFixture fixture,
        int chapters)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        for (int index = 0; index < chapters; index++)
        {
            await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token);
        }

        WorkEntryNode[] nodes =
        [
            .. fixture.Storage
                .Entries(work.Id, WorkDomains.ChapterKey)
                .Where(entry => entry.ParentId == volume.Id)
                .OrderBy(entry => entry.Order)
                .Select(entry => new WorkEntryNode(work.Id, WorkDomains.ChapterKey, entry))
        ];

        return (work.Id, volume.Id, nodes);
    }
}
