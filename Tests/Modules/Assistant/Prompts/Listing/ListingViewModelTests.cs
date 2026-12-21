using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.UI.Collections;
using global::TY.Modules.Assistant.Prompts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class ListingViewModelTests
{
    [Fact]
    public void TheConstructorTouchesNoDisk()
    {
        using PromptsFixture fixture = new();

        int reads = fixture.Store.Reads.Count;

        ListingViewModel viewModel = fixture.Listing();

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Empty(viewModel.Prompts.View.Page);
        Assert.Null(viewModel.Selected);
    }

    [Fact]
    public async Task LoadingShowsTheBuiltInSetFirstOnePageAtATime()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.False(viewModel.Prompts.IsOwned);
        Assert.Equal(PromptCategories.Creation, viewModel.Prompts.SelectedCategory.Key);
        Assert.Equal(
            fixture.BuiltIns.Entries.Count(entry => PromptCategories.Of(entry.Scope) == PromptCategories.Creation),
            viewModel.Prompts.View.Total);
        Assert.All(viewModel.Prompts.View.Page, item => Assert.True(item.IsBuiltIn));
        Assert.Contains(PromptsText.LabelBuiltIn, viewModel.Prompts.Title, StringComparison.Ordinal);
        Assert.Contains(PromptsText.LabelUser, viewModel.Prompts.SwitchAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SwitchingShowsTheOwnedSetAndFlipsTheButtonBack()
    {
        using PromptsFixture fixture = new();

        await fixture.Library.CreateAsync("我的提示词", PromptScopes.Generate, "正文");

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        Assert.True(viewModel.Prompts.IsOwned);
        Assert.Equal(1, viewModel.Prompts.View.Total);
        Assert.All(viewModel.Prompts.View.Page, item => Assert.False(item.IsBuiltIn));
        Assert.Contains(PromptsText.LabelUser, viewModel.Prompts.Title, StringComparison.Ordinal);
        Assert.Contains(PromptsText.LabelBuiltIn, viewModel.Prompts.SwitchAction, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ChoosingACategoryFiltersTheSharedPagerToThatCategory()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        PagedView<PromptItem> view = viewModel.Prompts.View;

        Assert.Equal(PromptCategories.Creation, viewModel.Prompts.SelectedCategory.Key);
        Assert.DoesNotContain(view.Matched, item => item.Record.Scope is "Manuscript" or "Polish");

        viewModel.Prompts.SelectedCategory =
            viewModel.Prompts.Categories.First(category => category.Key == PromptCategories.Manuscript);

        int manuscripts = fixture.BuiltIns.Entries.Count(
            entry => PromptCategories.Of(entry.Scope) == PromptCategories.Manuscript);

        Assert.Same(view, viewModel.Prompts.View);
        Assert.Equal(manuscripts, view.Total);
        Assert.All(view.Page, item => Assert.Equal("Manuscript", item.Record.Scope));

        viewModel.Prompts.SelectedCategory =
            viewModel.Prompts.Categories.First(category => category.Key == PromptCategories.Polish);

        Assert.Equal(1, view.Total);
        Assert.All(view.Page, item => Assert.Equal("Polish", item.Record.Scope));
    }

    [Fact]
    public async Task DeleteStaysGreyedOutOnTheBuiltInSetAndWorksOnTheOwnedOne()
    {
        using PromptsFixture fixture = new();

        await fixture.Library.CreateAsync("我的提示词", "Character", "正文");

        ListingViewModel viewModel = fixture.Listing();

        fixture.Confirm.Answer = true;

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Selected = viewModel.Prompts.View.Page.First();

        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        viewModel.SwitchCommand.Execute(null);
        viewModel.Selected = viewModel.Prompts.View.Page.First();

        Assert.True(viewModel.DeleteCommand.CanExecute(null));

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(fixture.Confirm.Asked);
        Assert.Equal(PromptsText.StatusDeleted, viewModel.Status);
        Assert.Equal(0, viewModel.Prompts.View.Total);
    }

    [Fact]
    public async Task PickingARowShowsItsWholeBodyInThePreview()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, viewModel.Preview);

        PromptItem picked = viewModel.Prompts.View.Page.First(item => item.Key == "Character");

        viewModel.Selected = picked;

        Assert.Equal(picked.Record.Body, viewModel.Preview);
        Assert.NotEqual(string.Empty, viewModel.Preview);
    }

    [Fact]
    public async Task TogglingEnabledIsStoredWithoutASaveButton()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        PromptItem character = viewModel.Prompts.View.Page.First(item => item.Key == "Character");

        character.IsEnabled = false;

        await viewModel.ToggleCommand.ExecuteAsync(character);

        Assert.False(fixture.Options.Current.IsEnabled("Character"));
        Assert.Equal(PromptsText.StatusSaved, viewModel.Status);
    }

    [Fact]
    public async Task SearchingNarrowsTheListAndSaysSoWhenNothingMatches()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Prompts.View.Filter = "角色";

        Assert.Equal(1, viewModel.Prompts.View.Total);

        viewModel.Prompts.View.Filter = "不存在的提示词";

        Assert.Equal(0, viewModel.Prompts.View.Total);
        Assert.Equal(CollectionsText.NoMatch, viewModel.Prompts.Hint);
    }

    [Fact]
    public async Task AnEmptySetStillCountsItsPagesSoTheStripStaysPut()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        Assert.Equal(0, viewModel.Prompts.View.Total);
        Assert.Equal(1, viewModel.Prompts.View.PageCount);
        Assert.Equal(1, viewModel.Prompts.View.PageNumber);
        Assert.Equal(PromptsText.ListNoneUser, viewModel.Prompts.Hint);
    }

    [Fact]
    public async Task TheLayoutButtonSwitchesTheListBetweenTwoAndOneColumn()
    {
        using PromptsFixture fixture = new();

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(viewModel.Prompts.View.IsTwoColumns);
        Assert.Equal(2, viewModel.Prompts.View.Columns);

        viewModel.Prompts.View.ToggleLayoutCommand.Execute(null);

        Assert.False(viewModel.Prompts.View.IsTwoColumns);
        Assert.Equal(1, viewModel.Prompts.View.Columns);
        Assert.Equal(PagedView<PromptItem>.SingleColumnPageSize, viewModel.Prompts.View.PageSize);

        viewModel.Prompts.View.ToggleLayoutCommand.Execute(null);

        Assert.Equal(2, viewModel.Prompts.View.Columns);
    }

    [Fact]
    public async Task EnablingAUserPromptDisablesTheBuiltInForThatDomain()
    {
        using PromptsFixture fixture = new();

        await fixture.Library.CreateAsync("我的角色手法", "Character", "自己的角色写法");

        ListingViewModel viewModel = fixture.Listing();

        await viewModel.LoadCommand.ExecuteAsync(null);

        PromptItem builtIn = viewModel.Prompts.View.Page.First(item => item.Key == "Character");

        Assert.True(builtIn.IsEnabled);

        viewModel.SwitchCommand.Execute(null);

        PromptItem own = viewModel.Prompts.View.Page.First(item => item.Record.Scope == "Character");

        own.IsEnabled = true;

        await viewModel.ToggleCommand.ExecuteAsync(own);

        Assert.False(fixture.Options.Current.IsEnabled("Character"));
        Assert.True(fixture.Options.Current.Enabled(own.Key, false));
    }

    [Fact]
    public async Task DeletingTheEnabledUserPromptRestoresTheBuiltIn()
    {
        using PromptsFixture fixture = new();

        await fixture.Library.CreateAsync("我的角色手法", "Character", "自己的角色写法");

        ListingViewModel viewModel = fixture.Listing();

        fixture.Confirm.Answer = true;

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.SwitchCommand.Execute(null);

        PromptItem own = viewModel.Prompts.View.Page.First(item => item.Record.Scope == "Character");

        own.IsEnabled = true;

        await viewModel.ToggleCommand.ExecuteAsync(own);

        Assert.False(fixture.Options.Current.IsEnabled("Character"));

        viewModel.Selected = own;

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.True(fixture.Options.Current.IsEnabled("Character"));
    }
}
