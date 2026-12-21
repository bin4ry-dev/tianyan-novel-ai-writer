using System.Linq;
using System.Threading.Tasks;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class SkillsSessionTests
{
    [Fact]
    public async Task BothBranchesReadOneList()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包");

        PacksViewModel packs = fixture.Packs();
        WorkbenchViewModel workbench = fixture.Workbench();

        await packs.LoadCommand.ExecuteAsync(null);
        await workbench.LoadCommand.ExecuteAsync(null);

        Assert.Same(packs.Session, workbench.Session);
        Assert.NotEmpty(packs.Session.Items);
        Assert.Empty(packs.Session.BuiltIns);
        Assert.Equal(packs.Session.Items.Count, packs.Session.Owned.Count());
    }

    [Fact]
    public async Task WhatTheWorkbenchSavesShowsUpOnTheOwnedSetOfTheList()
    {
        using SkillsFixture fixture = new();

        PacksViewModel packs = fixture.Packs();
        WorkbenchViewModel workbench = fixture.Workbench();

        await packs.LoadCommand.ExecuteAsync(null);

        workbench.Title = "我的技能包";
        workbench.Scope = workbench.Session.Scopes.First(choice =>
            choice.Key == global::TY.Modules.Assistant.Prompts.PromptScopes.Generate);

        await workbench.SaveCommand.ExecuteAsync(null);

        packs.SwitchCommand.Execute(null);

        Assert.Equal(1, packs.Packs.View.Total);
        Assert.Equal("我的技能包", packs.Packs.View.Page[0].Title);
    }

    [Fact]
    public async Task LoadingAgainKeepsTogglesThatWereNotSavedYet()
    {
        using SkillsFixture fixture = new();

        await fixture.Library.CreateAsync("我的技能包");

        PacksViewModel packs = fixture.Packs();

        await packs.LoadCommand.ExecuteAsync(null);

        packs.SwitchCommand.Execute(null);

        SkillItem first = packs.Packs.View.Page[0];

        first.IsEnabled = false;

        await packs.LoadCommand.ExecuteAsync(null);

        Assert.Same(first, packs.Packs.View.Page[0]);
        Assert.False(packs.Packs.View.Page[0].IsEnabled);
    }

    [Fact]
    public async Task APromptTurnedOffChangesWhatThePacksAssemble()
    {
        using SkillsFixture fixture = new();

        global::TY.Modules.Assistant.Prompts.PromptRecord prompt = await fixture.SeedAsync(
            global::TY.Modules.Assistant.Prompts.PromptScopes.Generate,
            "生成的手法");

        SkillPack own = await fixture.Library.CreateAsync(
            "我的生成包",
            global::TY.Modules.Assistant.Prompts.PromptScopes.Generate);

        PacksViewModel packs = fixture.Packs();

        await packs.LoadCommand.ExecuteAsync(null);

        SkillItem before = packs.Session.Items.First(item => item.Key == own.Key);

        Assert.True(before.Plan.IsRunnable);

        await fixture.PromptOptions.SaveAsync(new global::TY.Modules.Assistant.Prompts.PromptsOptions
        {
            States =
            [
                new global::TY.Modules.Assistant.Prompts.PromptState { Key = prompt.Key, IsEnabled = false }
            ]
        });

        await packs.LoadCommand.ExecuteAsync(null);

        SkillItem after = packs.Session.Items.First(item => item.Key == own.Key);

        Assert.False(after.Plan.IsRunnable);
    }
}
