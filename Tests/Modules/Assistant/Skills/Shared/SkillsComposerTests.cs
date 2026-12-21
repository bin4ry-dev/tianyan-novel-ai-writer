using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class SkillsComposerTests
{
    [Fact]
    public void TheGlobalRulesComeFirstAndTheBucketPromptsAfterThem()
    {
        SkillComposer composer = new(
            "全局总则正文",
            scope => scope == PromptScopes.Polish ? "润色档正文" : string.Empty);

        SkillPack pack = new() { Key = "X", PromptScope = PromptScopes.Polish };
        SkillPlan plan = composer.Compose(pack, [pack]);

        Assert.StartsWith("全局总则正文", plan.Instructions, StringComparison.Ordinal);
        Assert.Contains("润色档正文", plan.Instructions, StringComparison.Ordinal);
        Assert.True(plan.IsRunnable);
    }

    [Fact]
    public void OneBucketBringsEveryPromptFiledUnderIt()
    {
        SkillComposer composer = new(
            string.Empty,
            scope => scope == PromptScopes.Generate ? "角色档正文\n\n正文档正文" : string.Empty);

        SkillPlan plan = composer.Compose(
            new SkillPack { Key = "X", PromptScope = PromptScopes.Generate },
            []);

        Assert.Contains("角色档正文", plan.Instructions, StringComparison.Ordinal);
        Assert.Contains("正文档正文", plan.Instructions, StringComparison.Ordinal);
        Assert.True(plan.IsRunnable);
    }

    [Fact]
    public void AnEmptyBucketMakesThePackUnrunnableInsteadOfSilentlyEmpty()
    {
        using SkillsFixture fixture = new();

        SkillComposer composer = new(string.Empty, _ => string.Empty);

        SkillPlan plan = composer.Compose(
            new SkillPack { Key = "X", PromptScope = PromptScopes.Polish },
            []);

        Assert.False(plan.IsRunnable);
        Assert.Contains(PromptScopeText.Describe(PromptScopes.Polish), plan.Missing);
    }

    [Fact]
    public void AMissingChildIsReportedNotIgnored()
    {
        using SkillsFixture fixture = new();

        SkillPlan plan = fixture.Composer().Compose(
            new SkillPack
            {
                Key = "X",
                PromptScope = PromptScopes.Generate,
                Orchestration = SkillOrchestration.Tools,
                Children = ["缺席的子包"]
            },
            []);

        Assert.False(plan.IsRunnable);
        Assert.Contains("缺席的子包", plan.Missing);
    }

    [Fact]
    public void DisabledChildrenAreDroppedFromThePlan()
    {
        SkillComposer composer = new("总则", _ => "档正文");

        SkillPack first = new() { Key = "A", PromptScope = PromptScopes.Generate };
        SkillPack second = new() { Key = "B", PromptScope = PromptScopes.Generate, IsEnabled = false };

        SkillPack parent = new()
        {
            Key = "X",
            PromptScope = PromptScopes.Generate,
            Orchestration = SkillOrchestration.Tools,
            Children = ["A", "B"]
        };

        SkillPlan plan = composer.Compose(parent, [parent, first, second]);

        Assert.Contains(plan.Children, child => child.Key == "A");
        Assert.DoesNotContain(plan.Children, child => child.Key == "B");
        Assert.True(plan.IsRunnable);
    }

    [Fact]
    public void OneBucketIsAssembledOnceAndHandedToEveryPackThatNamesIt()
    {
        int assembled = 0;

        SkillComposer composer = new(
            "总则",
            _ =>
            {
                assembled++;

                return "这一档的正文";
            });

        SkillPack first = new() { Key = "A", PromptScope = PromptScopes.Generate };
        SkillPack second = new() { Key = "B", PromptScope = PromptScopes.Generate };

        SkillPlan one = composer.Compose(first, [first, second]);
        SkillPlan two = composer.Compose(second, [first, second]);
        SkillPlan again = composer.Compose(first, [first, second]);

        Assert.Equal(1, assembled);
        Assert.Same(one.Instructions, two.Instructions);
        Assert.Same(one.Instructions, again.Instructions);
        Assert.Same(one.Body, two.Body);
    }
}
