using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogMoveTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task StructuralEntriesKeepTheirOfficialOrderAndParent()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry first = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry second = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, first.Id, token: Token))!;
        WorkIndexEntry next = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, first.Id, token: Token))!;
        WorkIndexEntry blueprint = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.BlueprintKey, first.Id, token: Token))!;

        foreach ((string domain, string id, string? parent) in new[]
        {
            (WorkDomains.VolumeKey, second.Id, (string?)null),
            (WorkDomains.ChapterKey, chapter.Id, second.Id),
            (WorkDomains.BlueprintKey, blueprint.Id, second.Id)
        })
        {
            Assert.False(await fixture.Structure.MoveAsync(work.Id, domain, id, parent, 0, Token));
            Assert.False(await fixture.Structure.ShiftAsync(work.Id, domain, id, -1, Token));
        }

        Assert.Equal([chapter.Id, next.Id], fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Select(row => row.Id));
        Assert.All(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey), row => Assert.Equal(first.Id, row.ParentId));
    }

    [Fact]
    public async Task BothTreesDisableStructuralMoveCommands()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token))!;
        WorkIndexEntry[] chapters = [.. await fixture.Structure.CreateManyAsync(work.Id, WorkDomains.ChapterKey, volume.Id, new string?[4], Token)];
        fixture.Manuscript.TryWrite(work.Id, chapters[1].Id, "正文");
        fixture.Manuscript.TryWrite(work.Id, chapters[3].Id, "正文");
        CatalogViewModel viewModel = fixture.ViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        foreach (WorkTreeMode mode in new[] { WorkTreeMode.Concept, WorkTreeMode.Manuscript })
        {
            viewModel.SelectedMode = WorkModes.Find(mode);

            foreach (WorkIndexEntry chapter in chapters)
            {
                viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.ChapterKey, chapter);
                Assert.False(viewModel.MoveUpCommand.CanExecute(null));
                Assert.False(viewModel.MoveDownCommand.CanExecute(null));
            }
        }

        Assert.Equal(chapters.Select(row => row.Id), fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Select(row => row.Id));
    }

    [Fact]
    public async Task NonStructuralEntriesStillMoveAndStopAtBothEnds()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry[] entries = [.. await fixture.Structure.CreateManyAsync(work.Id, WorkDomains.CharacterKey, null, new string?[3], Token)];
        Assert.False(await fixture.Structure.ShiftAsync(work.Id, WorkDomains.CharacterKey, entries[0].Id, -1, Token));
        Assert.False(await fixture.Structure.ShiftAsync(work.Id, WorkDomains.CharacterKey, entries[2].Id, 1, Token));
        Assert.True(await fixture.Structure.MoveAsync(work.Id, WorkDomains.CharacterKey, entries[2].Id, null, 0, Token));
        Assert.Equal([entries[2].Id, entries[0].Id, entries[1].Id], fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Select(row => row.Id));
        Assert.Equal([0, 1, 2], fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey).Select(row => row.Order));
        Assert.True(await fixture.Structure.ShiftAsync(work.Id, WorkDomains.CharacterKey, entries[0].Id, 1, Token));
        Assert.False(await fixture.Structure.MoveAsync(work.Id, WorkDomains.CharacterKey, "Character-9999", null, 0, Token));
    }
}
