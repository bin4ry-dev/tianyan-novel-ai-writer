using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.UI.Text;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogRenameTests
{
    [Fact]
    public async Task RenameIsOffWithoutASelectionAndOffOnBranchesDomainsAndCategories()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        viewModel.SelectedNode = null;

        Assert.False(viewModel.RenameCommand.CanExecute(null));

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        ITreeNode branch = viewModel.Roots[0];
        ITreeNode domain = branch.Children[0];

        viewModel.SelectedNode = branch;

        Assert.False(viewModel.RenameCommand.CanExecute(null));

        viewModel.SelectedNode = domain;

        Assert.False(viewModel.RenameCommand.CanExecute(null));

        viewModel.SelectedNode = domain.Children[0];

        Assert.False(viewModel.RenameCommand.CanExecute(null));

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);
        viewModel.SelectedNode = viewModel.Roots[0];

        Assert.True(viewModel.RenameCommand.CanExecute(null));
    }

    [Fact]
    public async Task RenamingAWorkShowsTheCurrentNameKeepsTheDirectoryAndMovesTheHeader()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        WorkNode work = (WorkNode)viewModel.Roots[0];
        string before = work.Title;

        Assert.Equal(before, viewModel.ActiveTitle);

        viewModel.SelectedNode = work;
        fixture.Input.Answer = "神秘";

        await viewModel.RenameCommand.ExecuteAsync(null);

        Assert.Equal(before, Assert.Single(fixture.Input.Asked).Value);
        Assert.Equal(FormText.Name, fixture.Input.Asked[0].Label);
        Assert.Equal("神秘", work.Title);
        Assert.Equal("神秘", viewModel.ActiveTitle);
        Assert.Equal("神秘", (await fixture.Library.ListAsync(TestContext.Current.CancellationToken))[0].Title);
        Assert.Equal("Work-0001", work.Id);
    }

    [Fact]
    public async Task CancellingTheDialogChangesNothing()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        WorkNode work = (WorkNode)viewModel.Roots[0];
        string before = work.Title;

        viewModel.SelectedNode = work;

        fixture.Input.Answer = null;

        await viewModel.RenameCommand.ExecuteAsync(null);

        fixture.Input.Answer = "   ";

        await viewModel.RenameCommand.ExecuteAsync(null);

        Assert.Equal(before, work.Title);
        Assert.Equal(before, (await fixture.Library.ListAsync(TestContext.Current.CancellationToken))[0].Title);
    }

    [Fact]
    public async Task RenamingAChapterMovesItInBothTrees()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        viewModel.SelectedNode = viewModel.Roots[0];

        await viewModel.NewChildCommand.ExecuteAsync(null);

        WorkEntryNode volume = Assert.IsType<WorkEntryNode>(viewModel.SelectedNode);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        WorkDomainNode outlined = Chapters(viewModel);

        viewModel.SelectedNode = outlined.Children[0];

        await viewModel.NewChildCommand.ExecuteAsync(null);

        WorkEntryNode chapter = Assert.IsType<WorkEntryNode>(viewModel.SelectedNode);

        Assert.Equal(WorkDomains.ChapterKey, chapter.DomainKey);
        Assert.Equal(volume.Id, chapter.ParentId);

        fixture.Input.Answer = " 血色黎明 ";

        await viewModel.RenameCommand.ExecuteAsync(null);

        Assert.Equal("血色黎明", chapter.Title);
        Assert.Equal("第1章 血色黎明", chapter.Label);

        fixture.Manuscript.TryWrite(volume.WorkId, chapter.Id, "剑光过后，山门只剩雪。");

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        await work.EnsureChildrenAsync(TestContext.Current.CancellationToken);

        WorkTreeNode inManuscript = (WorkTreeNode)work.Children[0].Children[0];

        Assert.Equal("血色黎明", inManuscript.Title);
        Assert.Equal("第1章 血色黎明", inManuscript.Label);
    }

    private static WorkDomainNode Chapters(CatalogViewModel viewModel)
    {
        return viewModel.Roots
            .SelectMany(branch => branch.Children)
            .OfType<WorkDomainNode>()
            .Single(domain => domain.Key == WorkDomains.ChapterKey);
    }

    [Fact]
    public async Task ARenameStillLandsWhenTheFileWasDeletedBehindOurBack()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        viewModel.SelectedNode = work;

        System.IO.File.Delete(fixture.Layout.WorkFile(work.Id));
        System.IO.File.Delete(fixture.Layout.WorkFile(work.Id) + ".bak");

        fixture.Input.Answer = "神秘";

        await viewModel.RenameCommand.ExecuteAsync(null);

        Assert.Equal("神秘", work.Title);
        Assert.True(System.IO.File.Exists(fixture.Layout.WorkFile(work.Id)));
    }

    [Fact]
    public async Task RenamingAWorkNobodyHasEverReadIsRefusedAndLogged()
    {
        using WorksFixture fixture = new();

        Assert.False(await fixture.Library.RenameAsync("Work-0404", "神秘", TestContext.Current.CancellationToken));
        Assert.Contains(
            fixture.LibraryLog.Messages,
            message => message.Contains("Work-0404", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AWorkDeletedFromDiskDropsOutOfTheTreeAndTakesTheHeaderWithIt()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = await Activated(fixture);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        System.IO.Directory.Delete(fixture.Layout.WorkDirectory(work.Id), true);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Roots);
        Assert.True(viewModel.IsEmpty);
        Assert.Equal(string.Empty, viewModel.ActiveTitle);
    }

    private static async Task<CatalogViewModel> Activated(WorksFixture fixture)
    {
        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        ((WorkNode)viewModel.Roots[0]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        return viewModel;
    }
}
