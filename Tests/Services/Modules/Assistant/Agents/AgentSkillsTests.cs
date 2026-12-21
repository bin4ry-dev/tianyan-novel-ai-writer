using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentSkillsTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    private static System.Threading.CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void AKeyBecomesAKebabCaseNameTheSpecificationAccepts()
    {
        Assert.Equal("user-0001", AgentSkills.Named("User-0001"));
        Assert.Equal("main", AgentSkills.Named("Main"));
        Assert.Equal("polish-pass", AgentSkills.Named("Polish_Pass"));

        Assert.True(AgentSkillFrontmatter.ValidateName(AgentSkills.Named("User-0001"), out _));
        Assert.False(AgentSkillFrontmatter.ValidateName("User-0001", out _));
    }

    [Fact]
    public async Task APackOfYourOwnTurnsIntoOneOfficialSkill()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.SeedPromptAsync(PromptScopes.Polish, "润色的手法");

        SkillPack pack = await fixture.Packs.CreateAsync("我的润色包", PromptScopes.Polish);

        IReadOnlyList<AgentSkill> skills = await fixture.Skills.ReadAsync(Token);

        AgentSkill skill = Assert.Single(skills);

        Assert.Equal(AgentSkills.Named(pack.Key), skill.Frontmatter.Name);
        Assert.Equal("我的润色包", skill.Frontmatter.Description);

        string content = await skill.GetContentAsync(Token);

        Assert.Contains("润色", content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSkillBodyIsThatPacksOwnPromptsWithoutTheGlobalPreamble()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.SeedPromptAsync(PromptScopes.Generate, "生成的手法");

        SkillPack pack = await fixture.Packs.CreateAsync("我的生成包", PromptScopes.Generate);

        await fixture.Session.LoadAsync();

        SkillItem item = fixture.Session.Items.Single(row => row.Key == pack.Key);

        Assert.NotEqual(string.Empty, item.Plan.Body);
        Assert.EndsWith(item.Plan.Body, item.Plan.Instructions, StringComparison.Ordinal);

        AgentSkill skill = Assert.Single(await fixture.Skills.ReadAsync(Token));

        string content = await skill.GetContentAsync(Token);

        Assert.Contains(item.Plan.Body, content, StringComparison.Ordinal);
        Assert.Contains(skill.Frontmatter.Name, content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADisabledPackNeverBecomesASkill()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.SeedPromptAsync(PromptScopes.Polish, "润色的手法");

        SkillPack pack = await fixture.Packs.CreateAsync("我的润色包", PromptScopes.Polish);

        Assert.NotEmpty(await fixture.Skills.ReadAsync(Token));

        Assert.Null(fixture.Skills.Create(pack with { IsEnabled = false }, Runnable()));
        Assert.Null(fixture.Skills.Create(pack, Runnable() with { Missing = ["缺一档提示词"] }));
        Assert.Null(fixture.Skills.Create(pack, Runnable() with { Body = string.Empty }));
    }

    [Fact]
    public void LoadingAndReadingNeedNoConfirmationButRunningAScriptStillDoes()
    {
        AgentSkillsProviderOptions options = AgentSkills.Options();

        Assert.True(options.DisableLoadSkillApproval);
        Assert.True(options.DisableReadSkillResourceApproval);
        Assert.False(options.DisableRunSkillScriptApproval);
    }

    [Fact]
    public async Task WithNoPackAtAllTheMainAgentGetsNoSkillsProvider()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        Assert.Null(await fixture.Skills.ProviderAsync(Token));

        fixture.Scripted.Says("好的");

        await Collect(fixture);

        string prompt = fixture.Scripted.Prompts[0];

        Assert.DoesNotContain(AgentSkillsProvider.LoadSkillToolName, prompt, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSystemPromptOnlyAdvertisesTheSkillAndKeepsTheBodyOutOfIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.SeedPromptAsync(PromptScopes.Polish, "润色的手法");

        SkillPack pack = await fixture.Packs.CreateAsync("我的润色包", PromptScopes.Polish);

        await fixture.Session.LoadAsync();

        string body = fixture.Session.Items.Single(row => row.Key == pack.Key).Plan.Body;

        fixture.Scripted.Says("好的");

        await Collect(fixture);

        string prompt = fixture.Scripted.Prompts[0];

        Assert.Contains(AgentSkills.Named(pack.Key), prompt, StringComparison.Ordinal);
        Assert.Contains("我的润色包", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(body, prompt, StringComparison.Ordinal);

        Assert.Contains(
            fixture.Scripted.Options[0]?.Tools ?? [],
            tool => tool.Name == AgentSkillsProvider.LoadSkillToolName);
    }

    [Fact]
    public async Task LoadingTheSkillIsWhatBringsTheBodyIn()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.SeedPromptAsync(PromptScopes.Generate, "生成的手法");

        SkillPack pack = await fixture.Packs.CreateAsync("我的生成包", PromptScopes.Generate);

        await fixture.Session.LoadAsync();

        string body = fixture.Session.Items.Single(row => row.Key == pack.Key).Plan.Body;

        fixture.Scripted.Says("好的");

        await Collect(fixture);

        string opening = body.Split('\n')[0].Trim();

        Assert.NotEqual(string.Empty, opening);
        Assert.DoesNotContain(opening, fixture.Scripted.Prompts[0], StringComparison.Ordinal);

        AITool offered = Assert.Single(
            fixture.Scripted.Options[0]?.Tools ?? [],
            tool => tool.Name == AgentSkillsProvider.LoadSkillToolName);

        AIFunction load = Assert.IsAssignableFrom<AIFunction>(offered);

        object? loaded = await load.InvokeAsync(
            new AIFunctionArguments { ["skillName"] = AgentSkills.Named(pack.Key) },
            Token);

        Assert.Contains(opening, loaded?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADomainAgentRebuildsAfterAPromptChanges()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        IAgentDomain domain = fixture.Domains.All[0];

        AgentHandle? first = await fixture.Group.DomainAsync(domain, WorkId, null, Token);

        Assert.NotNull(first);

        await fixture.SeedPromptAsync(domain.Key, "样例手法");

        AgentHandle? second = await fixture.Group.DomainAsync(domain, WorkId, null, Token);

        Assert.NotNull(second);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task BackgroundSkillReadsNeverPublishIntoTheBoundCollectionAndSeePromptUpdates()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        await fixture.SeedPromptAsync(PromptScopes.Polish, "第一版技能正文");
        await fixture.Packs.CreateAsync("只读技能包", PromptScopes.Polish);
        int changes = 0;
        fixture.Session.Items.CollectionChanged += (_, _) => System.Threading.Interlocked.Increment(ref changes);

        IReadOnlyList<AgentSkill> first = await Task.Run(async () => await fixture.Skills.ReadAsync(Token), Token);

        Assert.Equal(0, changes);
        Assert.Empty(fixture.Session.Items);
        Assert.Contains("第一版技能正文", await Assert.Single(first).GetContentAsync(Token), StringComparison.Ordinal);

        await fixture.SeedPromptAsync(PromptScopes.Polish, "第二版热更新正文");
        IReadOnlyList<AgentSkill> second = await Task.Run(async () => await fixture.Skills.ReadAsync(Token), Token);

        Assert.Equal(0, changes);
        Assert.Contains("第二版热更新正文", await Assert.Single(second).GetContentAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SkillDataReuseDetectsSameLengthSameTimestampPromptReplacement()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        PromptRecord prompt = await fixture.SeedPromptAsync(PromptScopes.Polish, "甲版技能正文");
        await fixture.Packs.CreateAsync("只读技能包", PromptScopes.Polish);
        string first = await Assert.Single(await fixture.Skills.ReadAsync(Token)).GetContentAsync(Token);
        string file = System.IO.Path.Combine(fixture.Prompts.RootPath, prompt.Key + ".json");
        DateTime written = System.IO.File.GetLastWriteTimeUtc(file);
        string before = await System.IO.File.ReadAllTextAsync(file, Token);
        string after = before.Replace("甲版技能正文", "乙版技能正文", StringComparison.Ordinal);
        Assert.NotEqual(before, after);
        Assert.Equal(before.Length, after.Length);
        await System.IO.File.WriteAllTextAsync(file, after, Token);
        System.IO.File.SetLastWriteTimeUtc(file, written);

        string second = await Assert.Single(await fixture.Skills.ReadAsync(Token)).GetContentAsync(Token);

        Assert.Contains("甲版技能正文", first, StringComparison.Ordinal);
        Assert.Contains("乙版技能正文", second, StringComparison.Ordinal);
        Assert.Empty(fixture.Session.Items);
    }

    [Fact]
    public async Task SkillDataReuseDetectsBackupChangesBehindAnUnchangedBrokenMainFile()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        PromptRecord prompt = await fixture.SeedPromptAsync(PromptScopes.Polish, "甲版备份正文");
        await fixture.Packs.CreateAsync("只读技能包", PromptScopes.Polish);
        string file = System.IO.Path.Combine(fixture.Prompts.RootPath, prompt.Key + ".json");
        string backup = file + global::TY.Framework.Common.Helpers.Storage.JsonStore.BackupSuffix;
        string valid = await System.IO.File.ReadAllTextAsync(file, Token);
        await System.IO.File.WriteAllTextAsync(backup, valid, Token);
        await System.IO.File.WriteAllTextAsync(file, "损坏JSON", Token);
        string first = await Assert.Single(await fixture.Skills.ReadAsync(Token)).GetContentAsync(Token);
        DateTime written = System.IO.File.GetLastWriteTimeUtc(backup);
        await System.IO.File.WriteAllTextAsync(backup, valid.Replace("甲版备份正文", "乙版备份正文", StringComparison.Ordinal), Token);
        System.IO.File.SetLastWriteTimeUtc(backup, written);

        string second = await Assert.Single(await fixture.Skills.ReadAsync(Token)).GetContentAsync(Token);

        Assert.Contains("甲版备份正文", first, StringComparison.Ordinal);
        Assert.Contains("乙版备份正文", second, StringComparison.Ordinal);
        Assert.Empty(fixture.Session.Items);
    }

    [Fact(Explicit = true)]
    public async Task ReportBackgroundSkillReadingAgainstTheWarmSession()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        await fixture.SeedPromptAsync(PromptScopes.Polish, "完整技能正文");
        await fixture.Packs.CreateAsync("我的技能", PromptScopes.Polish);
        await fixture.Session.LoadAsync();
        global::TY.Tests.Framework.Common.ProbeReport report = new("技能纯数据读取");

        for (int round = 0; round < report.Repeat + 3; round++)
        {
            report.Warming = round < 3;
            List<AgentSkill> before = await report.MeasureAsync("B20 原热会话路径", async () =>
            {
                await fixture.Session.LoadAsync();

                return fixture.Session.Items.Select(item => fixture.Skills.Create(item.Pack, item.Plan)).OfType<AgentSkill>().ToList();
            });
            IReadOnlyList<AgentSkill> after = await report.MeasureAsync("B20 后台纯数据路径", async () => await fixture.Skills.ReadAsync(Token));
            Assert.Equal(await before[0].GetContentAsync(Token), await after[0].GetContentAsync(Token));
            report.Output("B20 完整技能", await after[0].GetContentAsync(Token));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task TheEmptySkillFastPathDoesNotHideLaterCreationOrDeletion()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        Assert.Empty(await fixture.Skills.ReadAsync(Token));
        await fixture.SeedPromptAsync(PromptScopes.Polish, "新增技能正文");
        SkillPack pack = await fixture.Packs.CreateAsync("后来新增", PromptScopes.Polish);
        Assert.Single(await fixture.Skills.ReadAsync(Token));
        Assert.True(await fixture.Packs.TryDeleteAsync(pack.Key));
        Assert.Empty(await fixture.Skills.ReadAsync(Token));
        await fixture.Packs.CreateAsync("再次新增", PromptScopes.Polish);
        Assert.Single(await fixture.Skills.ReadAsync(Token));
        Assert.Empty(fixture.Session.Items);
    }

    private static SkillPlan Runnable()
    {
        return new SkillPlan { Key = "X", Instructions = "全局\n\n正文", Body = "正文" };
    }

    private static async Task<List<GenerationUpdate>> Collect(AgentsFixture fixture)
    {
        List<GenerationUpdate> updates = [];

        GenerationRequest request = new(WorkId, SessionKey, new GenerationTurn.Message("润色这一章")) { OperationId = GenerationOperation.Create() };

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        return updates;
    }
}
