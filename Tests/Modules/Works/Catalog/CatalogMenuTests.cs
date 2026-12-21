using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.UI.Menus;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogMenuTests
{
    [Fact]
    public async Task ScaleConfirmationStartsGenerationForTheSelectedWork()
    {
        using WorksFixture fixture = new();
        var token = TestContext.Current.CancellationToken;
        WorkItem work = await fixture.Library.CreateAsync(token);
        List<(string WorkId, bool Planned)> calls = [];
        CatalogViewModel viewModel = fixture.ViewModel((id, planned, _) =>
        {
            calls.Add((id, planned));

            return Task.CompletedTask;
        });
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);
        viewModel.SelectedNode = viewModel.Roots.OfType<WorkNode>().Single(row => row.Id == work.Id);
        fixture.Planner.Answer = new global::TY.Framework.UI.Dialogs.PlannerAnswer("Dushi", 50, true);
        await viewModel.ScaleCommand.ExecuteAsync(null);
        Assert.Equal((work.Id, true), Assert.Single(calls));
        Assert.Equal(work.Id, fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public void TheMenuIsTheNineOwnActionsThenADividerThenTheStandardTwo()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        Assert.Equal(12, viewModel.Menu.Count);
        Assert.Equal(WorksText.MenuNewWork, viewModel.Menu[0].Title);
        Assert.Equal(WorksText.MenuNewChild, viewModel.Menu[1].Title);
        Assert.Equal(WorksText.MenuRename, viewModel.Menu[2].Title);
        Assert.Equal(WorksText.MenuRecategorize, viewModel.Menu[3].Title);
        Assert.Equal(WorksPlanText.MenuScale, viewModel.Menu[4].Title);
        Assert.Equal(WorksText.MenuMoveUp, viewModel.Menu[5].Title);
        Assert.Equal(WorksText.MenuMoveDown, viewModel.Menu[6].Title);
        Assert.Equal(WorksText.MenuDelete, viewModel.Menu[7].Title);
        Assert.Equal(WorksText.MenuExport, viewModel.Menu[8].Title);
        Assert.True(viewModel.Menu[9].IsDivider);
        Assert.Equal(MenuText.CollapseAll, viewModel.Menu[10].Title);
        Assert.Equal(MenuText.Refresh, viewModel.Menu[11].Title);
    }

    [Fact]
    public void EveryEntryCarriesACommandExceptTheCategoryHeaderThatOnlyHoldsItsChildren()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        Assert.All(
            viewModel.Menu.Where(entry => !entry.IsDivider && entry.Title != WorksText.MenuRecategorize),
            entry => Assert.NotNull(entry.Command));

        MenuEntry sorting = viewModel.Menu.Single(entry => entry.Title == WorksText.MenuRecategorize);

        Assert.Null(sorting.Command);
        Assert.False(sorting.IsEnabled);
        Assert.Empty(sorting.Children);
    }

    [Fact]
    public async Task TheCategoryMenuListsEveryClassOfTheDomainAndTicksTheOneTheEntrySitsIn()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        WorkItem work = await fixture.CreateAsync(TestContext.Current.CancellationToken);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            "Major",
            TestContext.Current.CancellationToken))!;

        viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.CharacterKey, entry);

        MenuEntry sorting = viewModel.Menu.Single(item => item.Title == WorksText.MenuRecategorize);

        Assert.True(sorting.IsEnabled);
        Assert.Equal(
            WorkCategories.Fixed(WorkDomains.CharacterKey).Count,
            sorting.Children.Count);

        MenuEntry ticked = Assert.Single(sorting.Children, child => child.IsChecked);

        Assert.Equal("Major", ticked.Parameter);
        Assert.All(sorting.Children, child => Assert.NotNull(child.Command));
    }

    [Fact]
    public async Task PickingAClassFromTheMenuMovesTheEntryUnderItOnDisk()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        WorkItem work = await fixture.CreateAsync(TestContext.Current.CancellationToken);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            "Major",
            TestContext.Current.CancellationToken))!;

        viewModel.SelectedNode = new WorkEntryNode(work.Id, WorkDomains.CharacterKey, entry);

        await viewModel.RecategorizeCommand.ExecuteAsync("Protagonist");

        Assert.Equal(
            "Protagonist",
            Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey)).CategoryKey);
    }

    [Fact]
    public async Task CollapseAllPutsBothTreesBackToTheirRoots()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        work.IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        ITreeNode branch = viewModel.Roots[0];

        branch.IsExpanded = true;
        branch.Children[0].IsExpanded = true;

        viewModel.CollapseAllCommand.Execute(null);

        Assert.False(work.IsExpanded);
        Assert.False(branch.IsExpanded);
        Assert.False(branch.Children[0].IsExpanded);
    }

    [Fact]
    public async Task CollapseAllHandsTheTreeANewListSoTheRowsFlattenAgain()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        IReadOnlyList<ITreeNode> before = viewModel.Roots;

        viewModel.CollapseAllCommand.Execute(null);

        Assert.NotSame(before, viewModel.Roots);
        Assert.Equal(before.Count, viewModel.Roots.Count);
        Assert.Same(before[0], viewModel.Roots[0]);
    }

    [Fact]
    public async Task RefreshInTheMenuIsTheSameLoadThePageUsesOnOpen()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        Assert.Same(viewModel.LoadCommand, viewModel.Menu[11].Command);

        await fixture.CreateAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.IsEmpty);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.IsEmpty);
        Assert.Single(viewModel.Roots);
    }

    [Fact]
    public void CollapseAllSurvivesAnEmptyLibrary()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        viewModel.CollapseAllCommand.Execute(null);

        Assert.Empty(viewModel.Roots);
    }

    [Fact]
    public async Task NewHereOnAVolumeInTheManuscriptTreeMakesTheNextVolumeNotAnInvisibleChapter()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        Assert.True(fixture.Planning.Ask(((WorkNode)viewModel.Roots[0]).Id, genreKey: "Dushi", totalChapters: 500).Confirmed);

        ((WorkNode)viewModel.Roots[0]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedNode = viewModel.Roots[0];

        await viewModel.NewChildCommand.ExecuteAsync(null);

        WorkEntryNode volume = Assert.IsType<WorkEntryNode>(viewModel.SelectedNode);

        await viewModel.NewChildCommand.ExecuteAsync(null);

        WorkEntryNode next = Assert.IsType<WorkEntryNode>(viewModel.SelectedNode);

        Assert.Equal(WorkDomains.VolumeKey, next.DomainKey);
        Assert.NotEqual(volume.Id, next.Id);
        Assert.Empty(fixture.Storage.Entries(volume.WorkId, WorkDomains.ChapterKey));
    }
}
