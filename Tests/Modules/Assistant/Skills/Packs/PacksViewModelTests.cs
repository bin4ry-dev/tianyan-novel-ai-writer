using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.UI.Collections;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class PacksViewModelTests
{
    [Fact]
    public void TheConstructorTouchesNoDisk()
    {
        using SkillsFixture fixture = new();

        int reads = fixture.Store.Reads.Count;

        PacksViewModel viewModel = fixture.Packs();

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Empty(viewModel.Packs.View.Page);
        Assert.Null(viewModel.Selected);
    }

    [Fact]
    public async Task LoadingShowsAnEmptyBuiltInSetBecauseNoPackShipsAnyMore()
    {
        using SkillsFixture fixture = new();

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Packs.IsOwned);
        Assert.True(viewModel.Packs.View.IsTwoColumns);
        Assert.Equal(0, viewModel.Packs.View.Total);
        Assert.Equal(SkillsText.ListNoneBuiltIn, viewModel.Packs.Hint);
        Assert.Contains(SkillsText.LabelBuiltIn, viewModel.Packs.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EveryPackOfYourOwnReportsItselfRunnable()
    {
        using SkillsFixture fixture = new();

        await fixture.SeedAsync(PromptScopes.Polish, "润色的手法");
        await fixture.SeedAsync(PromptScopes.Generate, "生成的手法");

        await fixture.Library.CreateAsync("我的润色包", PromptScopes.Polish);
        await fixture.Library.CreateAsync("我的生成包", PromptScopes.Generate);

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Session.Items.Count);
        Assert.All(viewModel.Session.Items, item => Assert.True(item.Plan.IsRunnable, item.Key + " 装不起来"));
        Assert.All(viewModel.Session.Items, item => Assert.Contains(
            SkillsText.StatusRunnable,
            item.Badges,
            StringComparison.Ordinal));
    }

    [Fact]
    public async Task SwitchingShowsTheOwnedSetAndFlipsTheButtonBack()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包", PromptScopes.Generate);

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        Assert.True(viewModel.Packs.IsOwned);
        Assert.Equal(1, viewModel.Packs.View.Total);
        Assert.Contains(SkillsText.LabelUser, viewModel.Packs.Title, StringComparison.Ordinal);
        Assert.Contains(SkillsText.LabelBuiltIn, viewModel.Packs.SwitchAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChoosingACategoryFiltersTheSharedPagerToThatCategory()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的生成包", PromptScopes.Generate);
        await fixture.Library.CreateAsync("我的润色包", PromptScopes.Polish);

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        PagedView<SkillItem> view = viewModel.Packs.View;

        Assert.Equal(PromptScopes.Generate, viewModel.Packs.SelectedCategory.Key);
        Assert.Equal(1, view.Total);
        Assert.All(view.Page, item => Assert.Equal(PromptScopes.Generate, item.Pack.PromptScope));

        viewModel.Packs.SelectedCategory =
            viewModel.Packs.Categories.First(category => category.Key == PromptScopes.Polish);

        Assert.Same(view, viewModel.Packs.View);
        Assert.Equal(1, view.Total);
        Assert.All(view.Page, item => Assert.Equal(PromptScopes.Polish, item.Pack.PromptScope));
    }

    [Fact]
    public async Task DeleteStaysGreyedOutOnTheBuiltInSetAndWorksOnTheOwnedOne()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包", PromptScopes.Generate);

        PacksViewModel viewModel = fixture.Packs();

        fixture.Confirm.Answer = true;

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Packs.View.Page);
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        viewModel.SwitchCommand.Execute(null);
        viewModel.Selected = viewModel.Packs.View.Page.First();

        Assert.True(viewModel.DeleteCommand.CanExecute(null));

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Equal(SkillsText.StatusDeleted, viewModel.Status);
        Assert.Equal(0, viewModel.Packs.View.Total);
    }

    [Fact]
    public async Task PickingARowShowsTheInstructionsItAssembles()
    {
        using SkillsFixture fixture = new();

        await fixture.SeedAsync(PromptScopes.Polish, "润色的手法");

        SkillPack own = await fixture.Library.CreateAsync("我的润色包", PromptScopes.Polish);

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, viewModel.Preview);

        viewModel.SwitchCommand.Execute(null);

        viewModel.Packs.SelectedCategory =
            viewModel.Packs.Categories.First(category => category.Key == PromptScopes.Polish);

        SkillItem picked = viewModel.Packs.View.Page.First(item => item.Key == own.Key);

        viewModel.Selected = picked;

        Assert.Equal(picked.Plan.Instructions, viewModel.Preview);
        Assert.NotEqual(string.Empty, viewModel.Preview);
    }

    [Fact]
    public async Task SearchingNarrowsTheListAndSaysSoWhenNothingMatches()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的润色包", PromptScopes.Generate);
        await fixture.Library.CreateAsync("我的生成包", PromptScopes.Generate);

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        Assert.Equal(2, viewModel.Packs.View.Total);

        viewModel.Packs.View.Filter = "润色";

        Assert.Equal(1, viewModel.Packs.View.Total);

        viewModel.Packs.View.Filter = "不存在的技能包";

        Assert.Equal(0, viewModel.Packs.View.Total);
        Assert.Equal(CollectionsText.NoMatch, viewModel.Packs.Hint);
    }

    [Fact]
    public async Task TheLayoutButtonSwitchesTheListBetweenTwoAndOneColumn()
    {
        using SkillsFixture fixture = new();

        PacksViewModel viewModel = fixture.Packs();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Packs.View.Columns);

        viewModel.Packs.View.ToggleLayoutCommand.Execute(null);

        Assert.Equal(1, viewModel.Packs.View.Columns);
        Assert.Equal(PagedView<SkillItem>.SingleColumnPageSize, viewModel.Packs.View.PageSize);

        viewModel.Packs.View.ToggleLayoutCommand.Execute(null);

        Assert.Equal(2, viewModel.Packs.View.Columns);
    }
}
