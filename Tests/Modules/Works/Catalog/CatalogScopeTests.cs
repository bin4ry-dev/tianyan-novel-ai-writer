using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class CatalogScopeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConceptShowsNothingUntilAWorkIsExpanded()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Empty(viewModel.Roots);
        Assert.Equal(string.Empty, viewModel.ActiveTitle);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);

        ((WorkNode)viewModel.Roots[0]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Equal(2, viewModel.Roots.Count);
        Assert.NotEqual(string.Empty, viewModel.ActiveTitle);
    }

    [Fact]
    public async Task ExpandingAWorkIsWhatActivatesItAndTheHeaderFollows()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        WorkNode first = (WorkNode)viewModel.Roots[0];
        WorkNode second = (WorkNode)viewModel.Roots[1];

        first.IsExpanded = true;

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
        Assert.Equal(first.Title, viewModel.ActiveTitle);

        second.IsExpanded = true;

        Assert.Equal("Work-0002", fixture.Scope.ActiveWorkId);
        Assert.Equal(second.Title, viewModel.ActiveTitle);
    }

    [Fact]
    public async Task SwitchingWorksInTheManuscriptTreeAsksWithTheSameDialogAsTheConversationTree()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        WorkNode first = (WorkNode)viewModel.Roots[0];
        WorkNode second = (WorkNode)viewModel.Roots[1];

        first.IsExpanded = true;

        await (viewModel.ActivateCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Empty(fixture.Confirm.Asked);

        fixture.Confirm.Answer = false;

        second.IsExpanded = true;

        ConfirmRequest asked = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(WorksText.MenuSwitchWork, asked.Title);
        Assert.Equal(WorksText.MessageSwitchWork(second.Title), asked.Message);
        Assert.Equal(FormText.Cancel, asked.CancelLabel);
        Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);
        Assert.False(second.IsExpanded);
        Assert.True(first.IsExpanded);

        fixture.Confirm.Answer = true;

        second.IsExpanded = true;

        await (viewModel.ActivateCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(2, fixture.Confirm.Asked.Count);
        Assert.Equal(second.Id, fixture.Scope.ActiveWorkId);
        Assert.True(second.IsExpanded);
        Assert.False(first.IsExpanded);
    }

    [Fact]
    public async Task AWorkThatIsStillRunningCannotBeSwitchedAwayFromInTheManuscriptTree()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        WorkNode first = (WorkNode)viewModel.Roots[0];
        WorkNode second = (WorkNode)viewModel.Roots[1];

        first.IsExpanded = true;

        await (viewModel.ActivateCommand.ExecutionTask ?? Task.CompletedTask);

        using (fixture.Scope.Hold(first.Id))
        {
            second.IsExpanded = true;
        }

        ConfirmRequest told = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(WorksText.StatusWorkBusyTitle, told.Title);
        Assert.False(told.ShowsCancelButton);
        Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);
        Assert.False(second.IsExpanded);
    }

    [Fact]
    public async Task AFolderWithoutItsInformationFileIsNeitherActivatedOnOpeningNorByExpanding()
    {
        using WorksFixture fixture = new();

        Directory.CreateDirectory(fixture.Layout.ConversationDirectory("Work-0001"));

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode orphan = Assert.IsType<WorkNode>(Assert.Single(viewModel.Roots));

        Assert.True(orphan.Orphaned);
        Assert.Null(fixture.Scope.ActiveWorkId);

        orphan.IsExpanded = true;

        Assert.Equal(WorksText.StatusWorkOrphanedTitle, Assert.Single(fixture.Confirm.Asked).Title);
        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.False(orphan.IsExpanded);
        Assert.False(File.Exists(fixture.Layout.ConversationIndexFile("Work-0001")));
    }

    [Fact]
    public async Task OpeningSkipsAMissingWorkAndActivatesTheFirstIntactOne()
    {
        using WorksFixture fixture = new();

        Directory.CreateDirectory(fixture.Layout.ConversationDirectory("Work-0001"));

        WorkItem intact = await fixture.CreateAsync(Token);

        fixture.Activation.Remember("Work-0001", "残留");

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(intact.Id, fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public async Task RenamingAMissingWorkInTheTreeRestoresItSoItCanBeOpened()
    {
        using WorksFixture fixture = new();

        Directory.CreateDirectory(fixture.Layout.ConversationDirectory("Work-0001"));

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SelectedNode = viewModel.Roots[0];
        fixture.Input.Answer = "找回来的";

        await viewModel.RenameCommand.ExecuteAsync(null);

        WorkNode restored = Assert.IsType<WorkNode>(Assert.Single(viewModel.Roots));

        Assert.False(restored.Orphaned);
        Assert.Equal("找回来的", restored.Title);

        restored.IsExpanded = true;

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public async Task RestoringOneTreeAcrossAnAwaitCannotSuppressAnotherWorkActivation()
    {
        using WorksFixture fixture = new();
        WorkItem one = await fixture.CreateAsync(Token);
        WorkItem two = await fixture.CreateAsync(Token);
        CatalogViewModel viewModel = fixture.ViewModel();
        await viewModel.LoadCommand.ExecuteAsync(null);

        if (viewModel.ActivateCommand.ExecutionTask is { } following)
        {
            await following;
        }

        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        CatalogTree tree = (CatalogTree)typeof(CatalogViewModel).GetFields(flags)
            .Single(field => field.FieldType == typeof(CatalogTree)).GetValue(viewModel)!;
        var activate = (Func<WorkNode, bool>)typeof(CatalogTree).GetMethods(flags)
            .Single(method => method.ReturnType == typeof(bool) && method.GetParameters() is [{ ParameterType: var type }] && type == typeof(WorkNode))
            .CreateDelegate(typeof(Func<WorkNode, bool>), tree);
        TaskCompletionSource<IReadOnlyList<ITreeNode>> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        WorkNode first = new(one, (_, _) => ready.Task, activate);
        WorkNode second = new(two, (_, _) => Task.FromResult<IReadOnlyList<ITreeNode>>([]), activate);
        typeof(CatalogTree).GetFields(flags).Single(field => field.FieldType == typeof(IReadOnlyList<WorkNode>))
            .SetValue(tree, new WorkNode[] { first, second });
        first.IsExpanded = true;
        Task restoring = tree.RegrowAsync(one.Id, Token);

        try
        {
            second.IsExpanded = true;
            Assert.Equal(two.Id, fixture.Scope.ActiveWorkId);
            Assert.False(first.IsExpanded);
            Assert.True(second.IsExpanded);
            Assert.False(tree.IsRestoring);
        }
        finally
        {
            ready.TrySetResult([]);
            await restoring;

            if (viewModel.ActivateCommand.ExecutionTask is { } pending)
            {
                await pending;
            }
        }

        Assert.Equal(two.Id, fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public async Task OnlyOneWorkStaysExpandedAndTheOthersGiveBackTheirSubtree()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        WorkNode first = (WorkNode)viewModel.Roots[0];
        WorkNode second = (WorkNode)viewModel.Roots[1];
        WorkNode third = (WorkNode)viewModel.Roots[2];

        first.IsExpanded = true;

        await first.EnsureChildrenAsync(Token);

        second.IsExpanded = true;

        Assert.False(first.IsExpanded);
        Assert.False(third.IsExpanded);
        Assert.True(second.IsExpanded);
        Assert.Empty(first.Children);
    }

    [Fact]
    public async Task SwitchingWorksSwapsTheWholeConceptTree()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        await fixture.Structure.CreateAsync("Work-0001", WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);

        ((WorkNode)viewModel.Roots[0]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Single(Characters(viewModel).Children[0].Children);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);

        ((WorkNode)viewModel.Roots[1]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Empty(Characters(viewModel).Children[0].Children);
        Assert.All(Characters(viewModel).Children, node => Assert.Empty(node.Children));
    }

    [Fact]
    public async Task ReExpandingTheSameWorkDoesNotRebuildAnything()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        WorkNode work = (WorkNode)viewModel.Roots[0];

        work.IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        ITreeNode branch = viewModel.Roots[0];

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Manuscript);

        Assert.False(fixture.Scope.Activate(work.Id, work.Title));

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Same(branch, viewModel.Roots[0]);
    }

    [Fact]
    public async Task OpeningActivatesTheWorkThatWasActiveLastTimeAndExpandsOnlyIt()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        Assert.Null(fixture.Scope.ActiveWorkId);

        fixture.Activation.Remember("Work-0002", "星海");

        CatalogViewModel reopened = fixture.ViewModel();

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0002", fixture.Scope.ActiveWorkId);
        Assert.False(((WorkNode)reopened.Roots[0]).IsExpanded);
        Assert.True(((WorkNode)reopened.Roots[1]).IsExpanded);
        Assert.NotEqual(string.Empty, reopened.ActiveTitle);
    }

    [Fact]
    public async Task OpeningWithNothingRememberedFallsBackToTheFirstWork()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        CatalogViewModel reopened = fixture.ViewModel();

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
        Assert.True(((WorkNode)reopened.Roots[0]).IsExpanded);
    }

    [Fact]
    public async Task ARememberedWorkThatIsGoneFallsBackToTheFirstOneAndIsRecorded()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        fixture.Activation.Remember("Work-0404", "已删");

        CatalogViewModel reopened = fixture.ViewModel();

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
        Assert.Equal("Work-0001", await fixture.Activation.RememberedAsync(Token));
    }

    [Fact]
    public async Task TheRestoredWorkOpensOneLevelAndLeavesItsVolumesFolded()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        Assert.True(fixture.Planning.Ask("Work-0001", genreKey: "Dushi", totalChapters: 500).Confirmed);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            "Work-0001",
            WorkDomains.VolumeKey,
            token: Token))!;

        await fixture.Structure.CreateAsync(
            "Work-0001",
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token);

        CatalogViewModel reopened = fixture.ViewModel();

        await reopened.LoadCommand.ExecuteAsync(null);

        WorkNode work = (WorkNode)reopened.Roots[0];

        Assert.True(work.IsExpanded);
        Assert.All(work.Children, node => Assert.False(node.IsExpanded));
        Assert.Single(work.Children);
    }

    [Fact]
    public async Task DeletingTheActiveWorkHandsTheActivationToWhatIsLeft()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        ((WorkNode)viewModel.Roots[1]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);

        Assert.Equal("Work-0002", fixture.Scope.ActiveWorkId);

        viewModel.SelectedNode = viewModel.Roots[1];
        fixture.Confirm.Answer = true;

        await viewModel.DeleteCommand.ExecuteAsync(null);
        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
    }

    [Fact]
    public void AFreshScopeHasNoActiveWork()
    {
        WorkScope scope = new();

        Assert.Null(scope.ActiveWorkId);
        Assert.Equal(string.Empty, scope.ActiveTitle);

        scope.Clear();

        Assert.Null(scope.ActiveWorkId);
    }

    [Fact]
    public void TheScopeTellsItsListenersOnlyWhenTheWorkActuallyChanges()
    {
        WorkScope scope = new();

        int changes = 0;

        scope.OnChanged(_ => changes++);

        Assert.True(scope.Activate("Work-0001", "神秘"));
        Assert.Equal(1, changes);

        Assert.False(scope.Activate("Work-0001", "神秘"));
        Assert.Equal(1, changes);

        Assert.True(scope.Activate("Work-0002", "星海"));
        Assert.Equal(2, changes);

        scope.Clear();

        Assert.Equal(3, changes);
    }

    [Fact]
    public void AListenerThatGaveBackItsTicketHearsNothingMore()
    {
        WorkScope scope = new();

        int changes = 0;
        int retitles = 0;

        IDisposable changed = scope.OnChanged(_ => changes++);
        IDisposable retitled = scope.OnRetitled((_, _) => retitles++);

        scope.Activate("Work-0001", "神秘");
        scope.Retitle("Work-0001", "星海");

        Assert.Equal(1, changes);
        Assert.Equal(1, retitles);

        changed.Dispose();
        retitled.Dispose();

        scope.Activate("Work-0002", "沉钟");
        scope.Retitle("Work-0002", "长夜");

        Assert.Equal(1, changes);
        Assert.Equal(1, retitles);

        Assert.Equal("Work-0002", scope.ActiveWorkId);
    }

    [Fact]
    public void RetitlingOnlyTouchesTheActiveWork()
    {
        WorkScope scope = new();

        scope.Activate("Work-0001", "神秘");

        scope.Retitle("Work-0002", "别的");

        Assert.Equal("神秘", scope.ActiveTitle);

        scope.Retitle("Work-0001", "星海");

        Assert.Equal("星海", scope.ActiveTitle);
    }

    [Fact]
    public async Task AReloadKeepsTheActivationAndRebuildsTheConceptTreeExactlyOnce()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        ((WorkNode)viewModel.Roots[0]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);
        await fixture.Structure.CreateAsync("Work-0001", WorkDomains.CharacterKey, categoryKey: "Protagonist", token: Token);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0001", fixture.Scope.ActiveWorkId);
        Assert.True(((WorkNode)viewModel.Roots[0]).IsExpanded);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Single(Characters(viewModel).Children[0].Children);
    }

    [Fact]
    public async Task ReloadingTwiceInARowLeavesTheSameActivationAndNoDuplicateTree()
    {
        using WorksFixture fixture = new();

        CatalogViewModel viewModel = fixture.ViewModel();

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);
        await viewModel.NewWorkCommand.ExecuteAsync(null);

        ((WorkNode)viewModel.Roots[1]).IsExpanded = true;

        await viewModel.ActivateCommand.ExecuteAsync(null);
        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal("Work-0002", fixture.Scope.ActiveWorkId);
        Assert.False(((WorkNode)viewModel.Roots[0]).IsExpanded);
        Assert.True(((WorkNode)viewModel.Roots[1]).IsExpanded);

        viewModel.SelectedMode = WorkModes.Find(WorkTreeMode.Concept);

        Assert.Equal(2, viewModel.Roots.Count);
    }

    private static WorkDomainNode Characters(CatalogViewModel viewModel)
    {
        return viewModel.Roots
            .SelectMany(branch => branch.Children)
            .OfType<WorkDomainNode>()
            .Single(domain => domain.Key == WorkDomains.CharacterKey);
    }
}
