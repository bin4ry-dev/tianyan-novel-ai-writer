using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

#pragma warning disable MAAI001
public class AgentCompactionTests
{
    private const string Shared = "照对话原文使用的语言写";

    [Fact]
    public async Task ACompactionRecordsWhenItFiredWhyItFiredTheTokensAndTheElapsedTime()
    {
        RecordingLogger<AgentContext> logger = new();

        AgentCompaction strategy = Strategy(Tight, logger);

        await CompactAsync(strategy, Chat(8));

        Assert.NotNull(strategy.LastTrace);

        AgentCompactionTrace trace = strategy.LastTrace!;

        Assert.Equal(FixedClock.Noon, trace.Started);
        Assert.True(trace.TokensBefore > 0, "压缩前的 token 数没记下来");
        Assert.True(trace.TurnsBefore > 0, "压缩前的轮数没记下来");
        Assert.True(trace.Elapsed >= TimeSpan.Zero, "耗时没记下来");

        string line = Assert.Single(logger.Messages);

        Assert.Contains("摘要压缩触发", line, StringComparison.Ordinal);
        Assert.Contains("12:00:00", line, StringComparison.Ordinal);
        Assert.Contains(trace.TokensBefore.ToString(), line, StringComparison.Ordinal);
        Assert.Contains(trace.TokensAfter.ToString(), line, StringComparison.Ordinal);
        Assert.Contains("耗时", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRecordedReasonTellsTheBudgetBranchApartFromTheTurnsBranch()
    {
        RecordingLogger<AgentContext> budget = new();

        AgentCompaction hitting = Strategy(new AgentCompactionLimits(1, 1, 10_000, 2), budget);

        await CompactAsync(hitting, Chat(4));

        Assert.Equal(AgentCompactionReason.Budget, hitting.LastTrace?.Reason);
        Assert.Contains(
            nameof(AgentCompactionReason.Budget),
            Assert.Single(budget.Messages),
            StringComparison.Ordinal);

        RecordingLogger<AgentContext> rounds = new();

        AgentCompaction counting = Strategy(new AgentCompactionLimits(100_000, 1, 2, 2), rounds);

        await CompactAsync(counting, Chat(8));

        Assert.Equal(AgentCompactionReason.Rounds, counting.LastTrace?.Reason);
        Assert.Contains(
            nameof(AgentCompactionReason.Rounds),
            Assert.Single(rounds.Messages),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASmallHistoryPastTheRoundLimitIsLeftAloneBecauseItNeverTouchesTheBudget()
    {
        RecordingLogger<AgentContext> logger = new();

        AgentCompaction strategy = Strategy(AgentContext.Limits(934_464), logger);

        IReadOnlyList<ChatMessage> compacted = await CompactAsync(strategy, Chat(25));

        Assert.Null(strategy.LastTrace);
        Assert.Empty(logger.Messages);
        Assert.Equal(50, compacted.Count);
    }

    [Fact]
    public async Task AHistoryThatHitsTheBudgetIsStillCompactedAndSaysSo()
    {
        RecordingLogger<AgentContext> logger = new();

        AgentCompaction strategy = Strategy(new AgentCompactionLimits(30, 15, 10_000, 2), logger);

        IReadOnlyList<ChatMessage> compacted = await CompactAsync(strategy, Chat(25));

        Assert.Equal(AgentCompactionReason.Budget, strategy.LastTrace?.Reason);
        Assert.True(compacted.Count < 50, "撞到预算却一条都没摘");
    }

    [Fact]
    public async Task CompactingLeavesFewerTokensBehindThanItStartedWith()
    {
        AgentCompaction strategy = Strategy(new AgentCompactionLimits(30, 15, 10_000, 2));

        await CompactAsync(strategy, Chat(25));

        Assert.NotNull(strategy.LastTrace);

        AgentCompactionTrace trace = strategy.LastTrace!;

        Assert.True(
            trace.TokensAfter < trace.TokensBefore,
            $"压完之后 token 没变少：{trace.TokensBefore} → {trace.TokensAfter}");
    }

    [Fact]
    public async Task TheTurnBranchOnlyFiresOnceTheHistoryIsAlsoPastTheTokenFloor()
    {
        AgentCompactionLimits limits = new(100_000, 60, 2, 2);

        AgentCompaction thin = Strategy(limits);

        await CompactAsync(thin, Chat(6));

        Assert.Null(thin.LastTrace);

        AgentCompaction thick = Strategy(limits);

        await CompactAsync(thick, Chat(40));

        Assert.Equal(AgentCompactionReason.Rounds, thick.LastTrace?.Reason);
    }

    [Fact]
    public void TheLimitsComeOutOfTheBudgetAtTheDeclaredRatios()
    {
        AgentCompactionLimits limits = AgentContext.Limits(100_000);

        Assert.Equal(80_000, limits.Ceiling);
        Assert.Equal(50_000, limits.Floor);
        Assert.Equal(AgentContext.CompactionRounds, limits.Rounds);
        Assert.Equal(AgentContext.PreservedGroups, limits.Preserved);
    }

    [Fact]
    public async Task CompactionStopsAtTheFloorRatherThanRunningDownToThePreservedMinimum()
    {
        AgentCompaction strategy = Strategy(new AgentCompactionLimits(150, 100, 10_000, 2));

        IReadOnlyList<ChatMessage> compacted = await CompactAsync(strategy, Chat(25));

        Assert.NotNull(strategy.LastTrace);
        Assert.True(strategy.LastTrace!.TokensAfter < 150, "压完之后还在上限之上");

        Assert.True(
            compacted.Count >= 20,
            $"停止条件没生效，摘到只剩 {compacted.Count} 条——那是「trigger 的反面」那个默认值的样子");
    }

    [Theory]
    [InlineData(2221)]
    [InlineData(3650)]
    [InlineData(2507)]
    public void TheThreeCompactionsSeenInTheRealLogWouldNoLongerFire(int tokens)
    {
        AgentCompactionLimits limits = AgentContext.Limits(934_464);

        Assert.True(tokens < limits.Ceiling, $"{tokens} 不该够得上预算上限 {limits.Ceiling}");
        Assert.True(tokens < limits.Floor, $"{tokens} 不该够得上轮数那一支的下限 {limits.Floor}");
    }

    [Fact]
    public void AVerySmallBudgetStillLeavesTheFloorBelowTheCeiling()
    {
        AgentCompactionLimits limits = AgentContext.Limits(1);

        Assert.True(limits.Floor < limits.Ceiling, $"下限 {limits.Floor} 不该高过上限 {limits.Ceiling}");
    }

    [Fact]
    public void TheRoundLimitStillHasExactlyOneDefinitionAndTheDomainBudgetIsUnchanged()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        Assert.Equal(20, AgentContext.CompactionRounds);
        Assert.Equal(AgentContext.CompactionRounds, fixture.Context.Domains.Rounds);
        Assert.Equal(AgentContext.CompactionThreshold, fixture.Context.Domains.Threshold);
    }

    [Fact]
    public void EveryAgentGetsItsOwnSummarizationPromptAndNoneOfThemIsTheFrameworkDefault()
    {
        WorkDirectives directives = Directives();

        Dictionary<string, string> prompts = WorkDomains.All.ToDictionary(
            row => row.Key,
            row => directives.Compaction(row.Key),
            StringComparer.Ordinal);

        Assert.Equal(14, prompts.Count);
        Assert.Equal(14, prompts.Values.Distinct(StringComparer.Ordinal).Count());

        foreach ((string key, string prompt) in prompts)
        {
            Assert.NotEqual(SummarizationCompactionStrategy.DefaultSummarizationPrompt, prompt);
            Assert.True(prompt.Length > 0, $"{key} 没有摘要提示词");
        }
    }

    [Fact]
    public void AllFourteenPromptsComeOutOfOneTemplatePlusOneLineEach()
    {
        WorkDirectives directives = Directives();

        foreach (WorkDomainRow row in WorkDomains.All)
        {
            string prompt = directives.Compaction(row.Key);

            Assert.Contains(Shared, prompt, StringComparison.Ordinal);
            Assert.Contains("不许补充、推断或润色", prompt, StringComparison.Ordinal);
            Assert.Contains("一律原样抄写", prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EveryProducedFieldIsNamedInThatDomainsPromptWithItsKeyAndItsMeaning()
    {
        WorkDirectives directives = Directives();

        List<string> unnamed = [];

        foreach (WorkDomainRow row in WorkDomains.All)
        {
            string prompt = directives.Compaction(row.Key);

            foreach (WorkFieldRow field in WorkFields.Filled(row.Key, WorkFieldFill.Generated))
            {
                if (!prompt.Contains(field.Key, StringComparison.Ordinal))
                {
                    unnamed.Add(row.Key + "." + field.Key);
                }

                foreach (WorkFieldRow child in field.Children)
                {
                    if (!prompt.Contains(child.Key, StringComparison.Ordinal))
                    {
                        unnamed.Add(row.Key + "." + field.Key + "." + child.Key);
                    }
                }
            }
        }

        Assert.Empty(unnamed);
    }

    [Fact]
    public void TheFieldRosterCarriesTheSameDescriptionsTheSchemaHandsTheModel()
    {
        WorkSchemas schemas = new(NullLogger<WorkSchemas>.Instance);
        string prompt = new WorkDirectives(schemas).Compaction(WorkDomains.PlotKey);

        JsonElement properties = schemas
            .Output(WorkDomains.PlotKey)
            .GetProperty("properties")
            .GetProperty(WorkArguments.Entries)
            .GetProperty("items")
            .GetProperty("properties");

        foreach (WorkFieldRow field in WorkFields.Filled(WorkDomains.PlotKey, WorkFieldFill.Generated))
        {
            string described = properties
                .GetProperty(field.Key)
                .GetProperty("description")
                .GetString() ?? string.Empty;

            Assert.True(described.Length > 0, field.Key + " 在出参 schema 里没有描述");
            Assert.Contains(described, prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheManuscriptPromptNamesTheTwelveLedgerPartitions()
    {
        string prompt = Directives().Compaction(WorkDomains.ManuscriptKey);

        Assert.Equal(12, WorkLedger.Keys.Count);

        foreach (string partition in WorkLedger.Keys)
        {
            Assert.Contains(partition, prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ADomainWithoutAFieldTableGetsNoRosterRatherThanAnEmptyOne()
    {
        WorkDirectives directives = Directives();

        foreach (string key in new[] { WorkDomains.PolishKey, WorkDomains.ConversationKey })
        {
            Assert.Empty(WorkFields.Filled(key, WorkFieldFill.Generated));

            Assert.DoesNotContain(
                "这个域产出的格子",
                directives.Compaction(key),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void NoPromptPointsAtAFieldThatBelongsToAnotherDomain()
    {
        WorkDirectives directives = Directives();

        Assert.DoesNotContain(
            "伏笔埋设与回收",
            directives.Compaction(WorkDomains.PlotKey),
            StringComparison.Ordinal);

        Assert.Contains(
            "伏笔不在这一档",
            directives.Compaction(WorkDomains.PlotKey),
            StringComparison.Ordinal);

        Assert.Contains(
            "伏笔埋设与回收",
            directives.Compaction(WorkDomains.ChapterKey),
            StringComparison.Ordinal);

        Assert.DoesNotContain(
            "方位",
            directives.Compaction(WorkDomains.PlaceKey),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheSummarizationPromptDoesNotFollowTheInterfaceLanguage()
    {
        CultureInfo original = CultureInfo.CurrentUICulture;

        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");

            WorkDirectives chinese = Directives();

            Dictionary<string, string> first = WorkDomains.All.ToDictionary(
                row => row.Key,
                row => chinese.Compaction(row.Key),
                StringComparer.Ordinal);

            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");

            WorkDirectives english = Directives();

            foreach ((string key, string prompt) in first)
            {
                Assert.Equal(prompt, english.Compaction(key));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
        }
    }

    [Fact]
    public void AnUnknownDomainKeyFallsBackToTheSharedPromptRatherThanAnEmptyString()
    {
        WorkDirectives directives = Directives();

        string fallback = directives.Compaction("NotADomain");

        Assert.Contains(Shared, fallback, StringComparison.Ordinal);
        Assert.Contains("已经定下来的设定与结论", fallback, StringComparison.Ordinal);
        Assert.NotEqual(directives.Compaction(WorkDomains.CharacterKey), fallback);
    }

    [Fact]
    public void EachAgentHandsItsOwnPromptToTheStrategyItBuilds()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        AgentCompaction main = Summarizing(fixture, AgentGroup.MainName);
        AgentCompaction domain = Summarizing(fixture, WorkDomains.CharacterKey);

        Assert.Contains(AgentGroup.MainName, main.Prompt, StringComparison.Ordinal);
        Assert.Contains(WorkDomains.CharacterKey, domain.Prompt, StringComparison.Ordinal);
        Assert.NotEqual(main.Prompt, domain.Prompt);
    }

    [Fact]
    public async Task TheMainAgentAsksForItsOwnKeyAndADomainAgentAsksForTheDomainKey()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await fixture.Group.MainAsync(
            new GenerationRequest("Work-0001", "Conversation-0001", new GenerationTurn.Message("你好")) { OperationId = GenerationOperation.Create() },
            TestContext.Current.CancellationToken);

        Assert.Contains(AgentGroup.MainName, fixture.Directives.Compacted);

        fixture.Directives.Compacted.Clear();

        await fixture.Group.DomainAsync(
            Assert.IsType<SampleDomain>(fixture.Domains.Find(SampleDomain.DomainKey)),
            "Work-0001",
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(SampleDomain.DomainKey, Assert.Single(fixture.Directives.Compacted));
    }

    [Fact]
    public void WithoutAPromptTheFrameworkDefaultIsUsedRatherThanAnEmptySystemMessage()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Directives.Summary = string.Empty;

        Assert.Equal(
            SummarizationCompactionStrategy.DefaultSummarizationPrompt,
            Summarizing(fixture, AgentGroup.MainName).Prompt);
    }

    [Fact]
    public void WithNoModelInThatSlotTheHistoryIsOnlyTruncatedAndNeverSummarized()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Clients.Structured = false;

        CompactionStrategy strategy = fixture.Context.Strategy(
            fixture.Clients.Profile,
            ModelPurpose.Structured,
            WorkDomains.CharacterKey,
            fixture.Resources);

        Assert.IsType<ContextWindowCompactionStrategy>(strategy);

        Assert.Contains(
            "只做截断不做摘要",
            Assert.Single(fixture.Compactions.Messages),
            StringComparison.Ordinal);
    }

    private static AgentCompactionLimits Tight => new(10, 5, 10_000, 2);

    private static WorkDirectives Directives()
    {
        return new WorkDirectives(new WorkSchemas(NullLogger<WorkSchemas>.Instance));
    }

    private static AgentCompaction Summarizing(AgentsFixture fixture, string agentKey)
    {
        CompactionStrategy strategy = fixture.Context.Strategy(
            fixture.Clients.Profile,
            ModelPurpose.Chat,
            agentKey,
            fixture.Resources);

        return Assert.IsType<AgentCompaction>(
            Assert.IsType<PipelineCompactionStrategy>(strategy).Strategies.First());
    }

    private static AgentCompaction Strategy(AgentCompactionLimits limits)
    {
        return Strategy(limits, new RecordingLogger<AgentContext>());
    }

    private static AgentCompaction Strategy(
        AgentCompactionLimits limits,
        RecordingLogger<AgentContext> logger)
    {
        ScriptedChatClient scripted = new();

        scripted.Says("这是摘要");

        return new AgentCompaction(
            scripted,
            "摘要提示词",
            limits,
            AgentGroup.MainName,
            new FixedClock(),
            logger);
    }

    private static async Task<IReadOnlyList<ChatMessage>> CompactAsync(
        CompactionStrategy strategy,
        List<ChatMessage> messages)
    {
        return
        [
            .. await CompactionProvider.CompactAsync(
                strategy,
                messages,
                NullLogger.Instance,
                TestContext.Current.CancellationToken)
        ];
    }

    private static List<ChatMessage> Chat(int turns)
    {
        List<ChatMessage> messages = [];

        for (int turn = 1; turn <= turns; turn++)
        {
            messages.Add(new ChatMessage(ChatRole.User, "第 " + turn + " 轮的问题"));
            messages.Add(new ChatMessage(ChatRole.Assistant, "第 " + turn + " 轮的答复"));
        }

        return messages;
    }
}
#pragma warning restore MAAI001
