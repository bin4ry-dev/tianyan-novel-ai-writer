using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Prompts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class EditorViewModelTests
{
    [Fact]
    public void TheFormStartsEmptyAndTouchesNoDisk()
    {
        using PromptsFixture fixture = new();

        int reads = fixture.Store.Reads.Count;

        EditorViewModel viewModel = fixture.Editor();

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Body);
        Assert.Equal("Analysis", viewModel.Scope?.Key);
    }

    [Fact]
    public async Task LoadingLeavesTheFormEmptyBecauseThisPageOnlyCreates()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.NotEmpty(viewModel.Session.Items);
        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Body);
    }

    [Fact]
    public void TheScopeChoicesAreTheThirteenDomains()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        Assert.Equal(
            ["Analysis", "Material", "World", "Character", "Faction", "Place", "Plot", "Outline", "Volume", "Chapter", "Blueprint", "Manuscript", "Polish"],
            viewModel.Session.Scopes.Select(choice => choice.Key).ToArray());
    }

    [Fact]
    public async Task SavingAddsOnePromptOfYourOwn()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "我的润色规则";
        viewModel.Body = "把 {{正文}} 改得更顺";
        viewModel.Scope = viewModel.Session.Scopes.First(choice => choice.Key == PromptScopes.Polish);

        await viewModel.SaveCommand.ExecuteAsync(null);

        PromptItem added = Assert.Single(viewModel.Session.Owned);

        Assert.Equal("我的润色规则", added.Title);
        Assert.Equal(PromptScopes.Polish, added.Record.Scope);
        Assert.Equal(PromptsText.StatusSaved, viewModel.Status);
    }

    [Fact]
    public async Task SavingTwiceInARowFixesTheSameDraftInsteadOfAddingACopy()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "我的润色规则";
        viewModel.Body = "第一版";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.Body = "第二版";

        await viewModel.SaveCommand.ExecuteAsync(null);

        PromptItem only = Assert.Single(viewModel.Session.Owned);

        Assert.Equal("第二版", only.Record.Body);
    }

    [Fact]
    public async Task NewPromptClearsTheFormSoTheNextSaveAddsAnotherOne()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "第一条";
        viewModel.Body = "正文一";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.CreateCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Body);
        Assert.Equal(string.Empty, viewModel.Status);

        viewModel.Title = "第二条";
        viewModel.Body = "正文二";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Session.Owned.Count());
    }

    [Fact]
    public async Task EditingTheBodyRefreshesTheVariablesAndThePreview()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Body = "只有 {{一个变量}}";

        Assert.Equal(["一个变量"], viewModel.Variables);
        Assert.Contains(PromptsText.SummaryVariables(1), viewModel.VariablesSummary, StringComparison.Ordinal);
        Assert.DoesNotContain(PromptVariables.Open, viewModel.Preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyNameIsRejectedWithAMessageAndNothingIsWritten()
    {
        using PromptsFixture fixture = new();

        EditorViewModel viewModel = fixture.Editor();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "   ";
        viewModel.Body = "正文";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(PromptsText.StatusEmptyTitle, viewModel.Status);
        Assert.Empty(viewModel.Session.Owned);
    }
}
