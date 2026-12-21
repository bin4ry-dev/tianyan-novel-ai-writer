using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Prompts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class PromptsSessionTests
{
    [Fact]
    public async Task BothBranchesReadOneList()
    {
        using PromptsFixture fixture = new();

        ListingViewModel listing = fixture.Listing();
        EditorViewModel editor = fixture.Editor();

        await listing.LoadCommand.ExecuteAsync(null);
        await editor.LoadCommand.ExecuteAsync(null);

        Assert.Same(listing.Session, editor.Session);
        Assert.NotEmpty(listing.Session.Items);
        Assert.Equal(listing.Session.Items.Count, listing.Session.BuiltIns.Count());
    }

    [Fact]
    public async Task WhatTheEditorSavesShowsUpOnTheOwnedSetOfTheListing()
    {
        using PromptsFixture fixture = new();

        ListingViewModel listing = fixture.Listing();
        EditorViewModel editor = fixture.Editor();

        await listing.LoadCommand.ExecuteAsync(null);

        editor.Title = "我的提示词";
        editor.Body = "正文";

        await editor.SaveCommand.ExecuteAsync(null);

        listing.SwitchCommand.Execute(null);

        Assert.Equal(1, listing.Prompts.View.Total);
        Assert.Equal("我的提示词", listing.Prompts.View.Page[0].Title);
    }

    [Fact]
    public async Task LoadingAgainKeepsTogglesThatWereNotSavedYet()
    {
        using PromptsFixture fixture = new();

        ListingViewModel listing = fixture.Listing();

        await listing.LoadCommand.ExecuteAsync(null);

        PromptItem first = listing.Prompts.View.Page[0];

        first.IsEnabled = false;

        await listing.LoadCommand.ExecuteAsync(null);

        Assert.Same(first, listing.Prompts.View.Page[0]);
        Assert.False(listing.Prompts.View.Page[0].IsEnabled);
    }

    [Fact]
    public async Task SavingTheStatesLeavesTheStampSoTheNextLoadDoesNotRebuild()
    {
        using PromptsFixture fixture = new();

        ListingViewModel listing = fixture.Listing();

        await listing.LoadCommand.ExecuteAsync(null);

        PromptItem first = listing.Prompts.View.Page[0];

        first.IsEnabled = false;

        await listing.ToggleCommand.ExecuteAsync(first);
        await listing.LoadCommand.ExecuteAsync(null);

        Assert.Same(first, listing.Prompts.View.Page[0]);
        Assert.False(fixture.Options.Current.IsEnabled(first.Key));
    }
}
