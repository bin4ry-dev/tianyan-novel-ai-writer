using System;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class WorkbenchViewModelTests
{
    [Fact]
    public void TheFormStartsEmptyAndTouchesNoDisk()
    {
        using SkillsFixture fixture = new();

        int reads = fixture.Store.Reads.Count;

        WorkbenchViewModel viewModel = fixture.Workbench();

        Assert.Equal(reads, fixture.Store.Reads.Count);
        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Children);
        Assert.Equal(PromptScopes.Polish, viewModel.Scope?.Key);
    }

    [Fact]
    public async Task LoadingLeavesTheFormEmptyBecauseThisPageOnlyCreates()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包");

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.NotEmpty(viewModel.Session.Items);
        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Children);
    }

    [Fact]
    public void ThePromptChoicesAreTheSameTwoBucketsAsThePromptEditor()
    {
        using SkillsFixture fixture = new();

        WorkbenchViewModel viewModel = fixture.Workbench();

        Assert.Equal(
            [PromptScopeText.Describe(PromptScopes.Polish), PromptScopeText.Describe(PromptScopes.Generate)],
            viewModel.Session.Scopes.Select(choice => choice.Title).ToArray());
    }

    [Fact]
    public async Task ThePreviewAssemblesWhatTheFormCurrentlySays()
    {
        using SkillsFixture fixture = new();

        await fixture.SeedAsync(PromptScopes.Polish, "润色的手法");
        await fixture.SeedAsync(PromptScopes.Generate, "生成的手法");

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Contains("润色的手法", viewModel.Preview, StringComparison.Ordinal);
        Assert.Equal(SkillsText.StatusRunnable, viewModel.Summary);

        viewModel.Scope = viewModel.Session.Scopes.First(choice => choice.Key == PromptScopes.Generate);

        Assert.Contains("生成的手法", viewModel.Preview, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOrchestrationThatNeedsChildrenSaysSoUntilTheyAreNamed()
    {
        using SkillsFixture fixture = new();

        await fixture.SeedAsync(PromptScopes.Polish, "润色的手法");

        SkillPack first = await fixture.Library.CreateAsync("子包甲");
        SkillPack second = await fixture.Library.CreateAsync("子包乙");

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Orchestration = viewModel.Session.Orchestrations
            .First(choice => choice.Key == nameof(SkillOrchestration.Tools));

        Assert.Equal(SkillsText.StatusMissing(SkillsText.FieldChildren), viewModel.Summary);

        viewModel.Children = first.Key + ", " + second.Key;

        Assert.Equal(SkillsText.StatusRunnable, viewModel.Summary);
    }

    [Fact]
    public async Task SavingAddsOnePackOfYourOwnWithEverythingTheFormSays()
    {
        using SkillsFixture fixture = new();

        await fixture.SeedAsync(PromptScopes.Polish, "润色的手法");

        SkillPack first = await fixture.Library.CreateAsync("子包甲");
        SkillPack second = await fixture.Library.CreateAsync("子包乙");

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "我的润色包";
        viewModel.Scope = viewModel.Session.Scopes.First(choice => choice.Key == PromptScopes.Polish);
        viewModel.Purpose = viewModel.Session.Purposes.First(choice => choice.Key == nameof(ModelPurpose.Chat));
        viewModel.Orchestration = viewModel.Session.Orchestrations
            .First(choice => choice.Key == nameof(SkillOrchestration.Tools));
        viewModel.Output = viewModel.Session.Outputs.First(choice => choice.Key == nameof(SkillOutput.Text));
        viewModel.Children = first.Key + ", " + second.Key;

        await viewModel.SaveCommand.ExecuteAsync(null);

        SkillItem added = viewModel.Session.Owned.Single(item => item.Title == "我的润色包");

        Assert.Equal(PromptScopes.Polish, added.Pack.PromptScope);
        Assert.Equal(SkillOrchestration.Tools, added.Pack.Orchestration);
        Assert.Equal([first.Key, second.Key], added.Pack.Children);
        Assert.True(added.Plan.IsRunnable);
        Assert.Equal(SkillsText.StatusSaved, viewModel.Status);
    }

    [Fact]
    public async Task SavingTwiceInARowFixesTheSameDraftInsteadOfAddingACopy()
    {
        using SkillsFixture fixture = new();

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "我的技能包";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.Output = viewModel.Session.Outputs.First(choice => choice.Key == nameof(SkillOutput.Structured));

        await viewModel.SaveCommand.ExecuteAsync(null);

        SkillItem only = Assert.Single(viewModel.Session.Owned);

        Assert.Equal(SkillOutput.Structured, only.Pack.Output);
    }

    [Fact]
    public async Task NewPackClearsTheFormSoTheNextSaveAddsAnotherOne()
    {
        using SkillsFixture fixture = new();

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "第一包";

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.CreateCommand.Execute(null);

        Assert.Equal(string.Empty, viewModel.Title);
        Assert.Equal(string.Empty, viewModel.Status);

        viewModel.Title = "第二包";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(2, viewModel.Session.Owned.Count());
    }

    [Fact]
    public async Task AnEmptyNameIsRejectedWithAMessageAndNothingIsWritten()
    {
        using SkillsFixture fixture = new();

        WorkbenchViewModel viewModel = fixture.Workbench();

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Title = "   ";

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(SkillsText.StatusEmptyTitle, viewModel.Status);
        Assert.Empty(viewModel.Session.Owned);
    }
}
