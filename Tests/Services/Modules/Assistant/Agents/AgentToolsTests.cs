using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentToolsTests
{
    private const string WorkId = "Work-0001";

    [Fact]
    public async Task AMissingRequiredFieldComesBackAsTextAndWritesNothing()
    {
        SampleDomain domain = new();

        DomainFunction function = Function(domain);

        object? result = await function.InvokeAsync(
            new AIFunctionArguments(),
            TestContext.Current.CancellationToken);

        Assert.Equal(RecordingDirectives.MissingPrefix + SampleDomain.QueryField, result);
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task AFilledCallWritesOnceAndHandsBackReferencesOnly()
    {
        SampleDomain domain = new();

        DomainFunction function = Function(domain);

        object? result = await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一个反派法师" },
            TestContext.Current.CancellationToken);

        AgentDomainOutcome outcome = Assert.IsType<AgentDomainOutcome>(result);

        Assert.Equal(outcome.Entries.Count, outcome.Produced);

        AgentEntryRef written = Assert.Single(outcome.Entries);

        Assert.Equal(SampleDomain.DomainKey, written.DomainKey);
        Assert.Single(domain.Writes);

        Assert.All(
            new[] { written.DomainKey, written.EntryId, written.Title },
            value => Assert.True(value.Length <= 32, value));
    }

    [Fact]
    public async Task ADomainThatProducesNothingComesBackAsAFailureNotAnEmptySuccess()
    {
        SampleDomain domain = new();

        DomainFunction function = new(
            domain,
            WorkId,
            new RecordingDomainHost((_, _, _, _) => ValueTask.FromResult<AgentDomainRun?>(null)),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        object? result = await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一个反派法师" },
            TestContext.Current.CancellationToken);

        Assert.Equal(RecordingDirectives.UnfinishedPrefix + SampleDomain.DomainKey, result);
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task TheSchemaCarriesTheArgumentsThroughToTheDomain()
    {
        SampleDomain domain = new();

        DomainFunction function = Function(domain);

        await function.InvokeAsync(
            new AIFunctionArguments
            {
                [SampleDomain.QueryField] = "写一个反派法师",
                [AgentTools.ScopeArgument] = "Volume-0003"
            },
            TestContext.Current.CancellationToken);

        AgentDomainCall call = Assert.Single(domain.Writes);

        Assert.Equal("Volume-0003", call.ScopeId);
        Assert.Equal(WorkId, call.WorkId);
        Assert.Equal(
            "写一个反派法师",
            call.Arguments.GetProperty(SampleDomain.QueryField).GetString());
        Assert.Equal("x", call.Generated.GetProperty(SampleDomain.GeneratedField).GetString());
    }

    [Fact]
    public void TheMainAgentGetsOneToolPerDomainPlusThreeReaders()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        IList<AITool> tools = fixture.Tools.Main(WorkId, new RecordingDomainHost(Runner()), new DomainSink());

        Assert.Equal(5, tools.Count);
        Assert.Equal(2, tools.OfType<ApprovalRequiredAIFunction>().Count());
        Assert.Contains(tools, tool => tool.Name == GenerationTools.List);
        Assert.Contains(tools, tool => tool.Name == GenerationTools.Read);
        Assert.Contains(tools, tool => tool.Name == GenerationTools.Brief);
        Assert.Contains(tools, tool => tool.Name == ComposeFunction.ToolName);
    }

    [Fact]
    public void RequiresMustPointAtRegisteredDomainsAndNeverFormACycle()
    {
        SampleDomain lonely = new();

        Assert.Empty(new AgentDomains([lonely], new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>()).Faults);

        SampleDomain missing = new() { Key = "Chapter", Requires = ["缺席的域"] };

        Assert.NotEmpty(new AgentDomains([missing], new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>()).Faults);

        SampleDomain left = new() { Key = "Chapter", Requires = ["Blueprint"] };
        SampleDomain right = new() { Key = "Blueprint", Requires = ["Chapter"] };

        Assert.NotEmpty(new AgentDomains([left, right], new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>()).Faults);

        SampleDomain root = new() { Key = "Outline" };
        SampleDomain leaf = new() { Key = "Chapter", Requires = ["Outline"] };

        Assert.Empty(new AgentDomains([root, leaf], new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>()).Faults);
    }

    [Fact]
    public void OnlyTheChapterAndBlueprintDomainsCarryTheVolumeScope()
    {
        SampleDomain work = new();
        SampleDomain volume = new() { Key = "Chapter", Scope = AgentScope.Volume };

        Assert.Equal(AgentScope.Work, work.Scope);
        Assert.Equal(AgentScope.Volume, volume.Scope);
    }

    [Fact]
    public void OnlyTheTwoReadersCountAsReadOnly()
    {
        Assert.True(AgentTools.IsReadOnly(GenerationTools.List));
        Assert.True(AgentTools.IsReadOnly(GenerationTools.Read));
        Assert.False(AgentTools.IsReadOnly(SampleDomain.DomainKey));
        Assert.False(AgentTools.IsReadOnly(null));
    }

    [Fact]
    public void BusinessToolsPlugIntoTheMainAgentThroughTheSeam()
    {
        AgentDomains domains = new([new SampleDomain()], NullLogger<AgentDomains>.Instance);

        FakeTool locate = new("LocateBook", true);
        FakeTool fetch = new("FetchBook", false);

        AgentTools tools = new(domains, [locate, fetch], new RecordingDirectives(), new RecordingBrief(), NullLogger<AgentTools>.Instance);

        IList<AITool> built = tools.Main(WorkId, new RecordingDomainHost(Runner()), new DomainSink());

        Assert.Equal(7, built.Count);
        Assert.IsAssignableFrom<DelegatingAIFunction>(built.Single(tool => tool.Name == "LocateBook"));
        Assert.IsType<ApprovalRequiredAIFunction>(built.Single(tool => tool.Name == "FetchBook"));

        Assert.True(tools.ReadOnly("LocateBook"));
        Assert.False(tools.ReadOnly("FetchBook"));
        Assert.True(tools.ReadOnly(GenerationTools.List));
    }

    private sealed class FakeTool(string name, bool readOnly) : IAgentTool
    {
        public string Name => name;

        public string Description => "描述-" + name;

        public JsonElement JsonSchema { get; } =
            JsonDocument.Parse("{\"type\":\"object\"}").RootElement.Clone();

        public bool IsReadOnly => readOnly;

        public ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
        {
            return ValueTask.FromResult<object?>(name + ":" + call.WorkId);
        }
    }

    [Theory]
    [InlineData(GenerationModes.Plan, true)]
    [InlineData(GenerationModes.Step, false)]
    public async Task AToolReplyThatChoosesAModeSwitchesTheRunningTurnAndTheModelOnlySeesTheText(
        string modeKey,
        bool planning)
    {
        AgentDomains domains = new([new SampleDomain()], NullLogger<AgentDomains>.Instance);
        AgentDispatch dispatch = new(domains) { Planning = !planning };
        ModeTool scale = new(new AgentToolReply("规模已定") { ModeKey = modeKey });
        AgentTools tools = new(domains, [scale], new RecordingDirectives(), new RecordingBrief(), NullLogger<AgentTools>.Instance);

        IList<AITool> built = tools.Main(WorkId, new RecordingDomainHost(Runner()), new DomainSink(), dispatch);
        AIFunction function = Assert.IsAssignableFrom<AIFunction>(built.Single(tool => tool.Name == scale.Name));

        object? result = await function.InvokeAsync(new AIFunctionArguments(), TestContext.Current.CancellationToken);

        Assert.Equal("规模已定", result);
        Assert.Equal(planning, dispatch.Planning);
    }

    [Theory]
    [InlineData(GenerationModes.Plan)]
    [InlineData(GenerationModes.Step)]
    public async Task ScaleModeIsSavedInTheSessionAndSurvivesReopening(string mode)
    {
        using AgentsFixture fixture = new(new SampleDomain());
        CancellationToken token = TestContext.Current.CancellationToken;
        GenerationRequest request = new(WorkId, "Conversation-0001", new GenerationTurn.Message("规模"))
        {
            ModeKey = mode == GenerationModes.Plan ? GenerationModes.Step : GenerationModes.Plan
        };
        AgentHandle handle = (await fixture.Group.MainAsync(request, token))!;
        var function = new AgentToolFunction(new ModeTool(new AgentToolReply("已确认") { ModeKey = mode }), WorkId, handle.Dispatch);
        await function.InvokeAsync(new AIFunctionArguments(), token);
        Assert.Equal(mode, await AgentGroup.ModeAsync(handle, token));
        await fixture.Group.SaveAsync(handle, token);
        fixture.Group.Release(WorkId);
        GenerationHistory reopened = await fixture.Runner.HistoryAsync(WorkId, "Conversation-0001", null, token);
        Assert.Equal(mode, reopened.ModeKey);
    }

    private sealed class ModeTool(AgentToolReply reply) : IAgentTool
    {
        public string Name => "PlanScale";

        public string Description => "规模";

        public JsonElement JsonSchema { get; } =
            JsonDocument.Parse("{\"type\":\"object\"}").RootElement.Clone();

        public bool IsReadOnly => false;

        public bool AsksApproval => false;

        public ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
        {
            return ValueTask.FromResult<object?>(reply);
        }
    }

    [Fact]
    public void TheReaderSchemasOfferTheRegisteredDomainKeysAsAnEnum()
    {
        JsonElement schema = AgentTools.Schema([SampleDomain.DomainKey], false, true);

        string[] keys =
        [
            .. schema
                .GetProperty("properties")
                .GetProperty(AgentTools.DomainArgument)
                .GetProperty("enum")
                .EnumerateArray()
                .Select(value => value.GetString() ?? string.Empty)
        ];

        string[] required =
        [
            .. schema.GetProperty("required").EnumerateArray().Select(value => value.GetString() ?? string.Empty)
        ];

        Assert.Equal([SampleDomain.DomainKey], keys);
        Assert.Equal([AgentTools.DomainArgument, AgentTools.EntryArgument], required);
    }

    [Fact]
    public async Task TheReadersGoStraightToTheDomainWithoutAModel()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(SampleDomain.DomainKey, "Sample-0001", "样例条目"));

        AgentDomains domains = new(
            [domain],
            new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>());
        RecordingDirectives directives = new();

        ReaderFunction list = new(domains, directives, WorkId, GenerationTools.List, false);
        ReaderFunction read = new(domains, directives, WorkId, GenerationTools.Read, true);

        object? listed = await list.InvokeAsync(
            new AIFunctionArguments { [AgentTools.DomainArgument] = SampleDomain.DomainKey },
            TestContext.Current.CancellationToken);

        object? one = await read.InvokeAsync(
            new AIFunctionArguments
            {
                [AgentTools.DomainArgument] = SampleDomain.DomainKey,
                [AgentTools.EntryArgument] = "Sample-0001"
            },
            TestContext.Current.CancellationToken);

        Assert.Single(Assert.IsAssignableFrom<IReadOnlyList<AgentEntryRef>>(listed));
        Assert.NotNull(one);
    }

    [Fact]
    public async Task TheListReaderFiltersByCategoryAndCapsThePage()
    {
        SampleDomain domain = new();

        for (int index = 0; index < AgentTools.ListPageSize + 10; index++)
        {
            domain.Entries.Add(new AgentEntryRef(SampleDomain.DomainKey, $"Sample-{index:D4}", $"条目{index}")
            {
                Category = index % 2 == 0 ? "甲" : "乙"
            });
        }

        AgentDomains domains = new(
            [domain],
            new global::TY.Tests.Framework.Common.RecordingLogger<AgentDomains>());
        RecordingDirectives directives = new();

        ReaderFunction list = new(domains, directives, WorkId, GenerationTools.List, false);

        IReadOnlyList<AgentEntryRef> capped = Assert.IsAssignableFrom<IReadOnlyList<AgentEntryRef>>(
            await list.InvokeAsync(
                new AIFunctionArguments { [AgentTools.DomainArgument] = SampleDomain.DomainKey },
                TestContext.Current.CancellationToken));

        Assert.Equal(AgentTools.ListPageSize, capped.Count);

        IReadOnlyList<AgentEntryRef> filtered = Assert.IsAssignableFrom<IReadOnlyList<AgentEntryRef>>(
            await list.InvokeAsync(
                new AIFunctionArguments
                {
                    [AgentTools.DomainArgument] = SampleDomain.DomainKey,
                    [AgentTools.CategoryArgument] = "甲"
                },
                TestContext.Current.CancellationToken));

        Assert.NotEmpty(filtered);
        Assert.All(filtered, entry => Assert.Equal("甲", entry.Category));

        IReadOnlyList<AgentEntryRef> offset = Assert.IsAssignableFrom<IReadOnlyList<AgentEntryRef>>(
            await list.InvokeAsync(
                new AIFunctionArguments
                {
                    [AgentTools.DomainArgument] = SampleDomain.DomainKey,
                    [AgentTools.OffsetArgument] = "5"
                },
                TestContext.Current.CancellationToken));

        Assert.Equal("Sample-0005", offset[0].EntryId);
    }

    [Fact]
    public async Task ThePreparingStepRunsBeforeTheSubAgentAndItsBatchReachesTheCall()
    {
        SampleDomain domain = new() { Batch = 5 };

        DomainFunction function = Function(domain);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "铺一批素材" },
            TestContext.Current.CancellationToken);

        AgentDomainCall prepared = Assert.Single(domain.Prepared);
        AgentDomainCall written = Assert.Single(domain.Writes);

        Assert.Equal(5, prepared.Batch);
        Assert.Equal(5, written.Batch);
    }

    [Fact]
    public async Task AFailedReviewStopsBeforeTheDiskAndItsIssuesStillReachTheSink()
    {
        AgentIssue issue = new("ChangesShapeBroken", AgentIssueSeverity.Error);

        SampleDomain domain = new() { Verdict = new AgentReview(false, [issue]) };

        DomainSink sink = new();
        DomainFunction function = Function(domain, sink);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal(
            [nameof(IAgentDomain.PrepareAsync), nameof(IAgentDomain.ReviewAsync)],
            domain.Steps);

        AgentDomainCall reviewed = Assert.Single(domain.Reviewed);

        Assert.Empty(domain.Writes);
        Assert.Equal(JsonValueKind.Object, reviewed.Generated.ValueKind);

        DomainIssue reported = Assert.Single(sink.Reported());

        Assert.Equal(domain.Key, reported.DomainKey);
        Assert.Equal(issue.RuleKey, reported.Detail.RuleKey);
        Assert.Empty(sink.Reported());
    }

    [Fact]
    public async Task AFailedReviewReportsOnlyTheRulesThatStoppedItAndNotTheOnesAlreadyHandled()
    {
        AgentIssue stopped = new("WordCountOff", AgentIssueSeverity.Error);
        AgentIssue handled = new("EntityAppended", AgentIssueSeverity.Notice);

        SampleDomain domain = new() { Verdict = new AgentReview(false, [handled, stopped]) };

        DomainSink sink = new();
        DomainFunction function = Function(domain, sink);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一章" },
            TestContext.Current.CancellationToken);

        Assert.Empty(domain.Writes);

        DomainIssue reported = Assert.Single(sink.Reported());

        Assert.Equal(stopped.RuleKey, reported.Detail.RuleKey);
    }

    [Fact]
    public async Task WhatTheSubAgentIsThinkingReachesTheMainConversationWhileItIsStillRunning()
    {
        SampleDomain domain = new();

        DomainSink sink = new();
        List<DomainBeat> heard = [];

        sink.Beating += heard.Add;

        DomainFunction function = Function(domain, sink);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写一章" },
            TestContext.Current.CancellationToken);

        DomainBeat beat = Assert.Single(heard, heard => heard.Delta.Length > 0);

        Assert.Equal(domain.Key, beat.DomainKey);
        Assert.Equal("子域正在想", beat.Delta);

        Assert.Single(sink.Drain());
    }

    [Fact]
    public async Task ACleanReviewReportsNothingButStillRuns()
    {
        SampleDomain domain = new();

        DomainSink sink = new();
        DomainFunction function = Function(domain, sink);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "铺一批素材" },
            TestContext.Current.CancellationToken);

        Assert.Single(domain.Reviewed);
        Assert.Empty(sink.Reported());
        Assert.Single(sink.Drain());
    }

    [Fact]
    public async Task APreparationThatCameBackWithANoticeNeverReachesTheModel()
    {
        SampleDomain domain = new() { Notice = "这一章的必发内容超出了模型的上下文" };

        int runs = 0;

        DomainFunction function = new(
            domain,
            WorkId,
            new RecordingDomainHost((_, _, _, _) =>
            {
                runs++;

                return ValueTask.FromResult<AgentDomainRun?>(null);
            }),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        object? result = await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写这一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal(domain.Notice, result);
        Assert.Equal(0, runs);
        Assert.Equal([nameof(IAgentDomain.PrepareAsync)], domain.Steps);
        Assert.Empty(domain.Writes);
        Assert.Empty(domain.Reviewed);
    }

    [Fact]
    public async Task AFailedReviewGoesBackToTheSameAgentWithTheFeedbackAsTheNextMessage()
    {
        AgentIssue issue = new("ChangesShapeBroken", AgentIssueSeverity.Error);

        SampleDomain domain = new() { Retries = 2 };

        domain.Verdicts.Enqueue(new AgentReview(false, [issue]));
        domain.Verdicts.Enqueue(AgentReview.Clean);

        List<AgentDomainCall> asked = [];
        DomainSink sink = new();
        RecordingDomainHost host = new((_, call, _, _) =>
        {
            asked.Add(call);

            return Generated();
        });

        DomainFunction function = new(
            domain,
            WorkId,
            host,
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写这一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal(2, asked.Count);
        Assert.Equal(string.Empty, AgentRetries.Read(asked[0].Arguments));
        Assert.Equal(domain.Prompt, AgentRetries.Read(asked[1].Arguments));
        Assert.Equal([1], host.Forgotten);

        Assert.Equal(
            [
                nameof(IAgentDomain.PrepareAsync),
                nameof(IAgentDomain.ReviewAsync),
                nameof(IAgentDomain.RetryAsync),
                nameof(IAgentDomain.ReviewAsync),
                nameof(IAgentDomain.WriteAsync)
            ],
            domain.Steps);

        Assert.Single(domain.Writes);
        Assert.Empty(sink.Reported());
    }

    [Fact]
    public async Task WhenTheRoundsRunOutNothingGoesToDiskAndTheIssuesAreReported()
    {
        AgentIssue issue = new("ChangesUnknownEntity", AgentIssueSeverity.Error);

        SampleDomain domain = new() { Retries = 2, Verdict = new AgentReview(false, [issue]) };

        int runs = 0;
        DomainSink sink = new();
        RecordingDomainHost host = new((_, _, _, _) =>
        {
            runs++;

            return Generated();
        });

        DomainFunction function = new(
            domain,
            WorkId,
            host,
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写这一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal(3, runs);
        Assert.Equal(3, domain.Reviewed.Count);
        Assert.Equal(2, domain.Prompts.Count);
        Assert.Empty(domain.Writes);
        Assert.Empty(host.Forgotten);
        Assert.Equal([2], host.Discarded);

        DomainIssue reported = Assert.Single(sink.Reported());

        Assert.Equal(issue.RuleKey, reported.Detail.RuleKey);
    }

    [Fact]
    public async Task ADomainThatKeepsItsFailedOutputCollapsesTheRoundsInsteadOfDiscardingThem()
    {
        SampleDomain domain = new()
        {
            Retries = 2,
            Verdict = new AgentReview(false, [new AgentIssue("WordCountOff", AgentIssueSeverity.Error)]),
            Discards = false
        };

        DomainSink sink = new();
        RecordingDomainHost host = new((_, _, _, _) => Generated());

        DomainFunction function = new(
            domain,
            WorkId,
            host,
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写这一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal([2], host.Forgotten);
        Assert.Empty(host.Discarded);
        Assert.Single(domain.Writes);
    }

    [Fact]
    public async Task AReviewThatOffersNoRewritePromptStillTakesTheDraftOutOfTheSession()
    {
        SampleDomain domain = new()
        {
            Retries = 2,
            Verdict = new AgentReview(false, [new AgentIssue("ChangesShapeBroken", AgentIssueSeverity.Error)]),
            Prompt = string.Empty
        };

        int runs = 0;
        DomainSink sink = new();
        RecordingDomainHost host = new((_, _, _, _) =>
        {
            runs++;

            return Generated();
        });

        DomainFunction function = new(
            domain,
            WorkId,
            host,
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "写这一章" },
            TestContext.Current.CancellationToken);

        Assert.Equal(1, runs);
        Assert.Equal([0], host.Discarded);
        Assert.Empty(host.Forgotten);
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task TheOwedChapterIsAlsoHeldBackWhenItsOwnReviewDoesNotPass()
    {
        SampleDomain domain = new()
        {
            Verdict = new AgentReview(false, [new AgentIssue("WordCountOff", AgentIssueSeverity.Error)])
        };

        RecordingDomainHost host = new((_, _, _, _) => Generated());

        AgentDomainCall owed = new(WorkId, domain.Key) { ScopeId = "Chapter-0001" };
        AgentDomainCall asked = new(WorkId, domain.Key) { ScopeId = "Chapter-0002" };

        List<AgentAttempt> settled = [];

        AgentAttempt? attempt = await AgentRewrites.RunAsync(
            domain,
            new AgentPreparation(asked) { Debts = [new AgentPreparation(owed)] },
            host,
            null,
            debt =>
            {
                settled.Add(debt);

                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.NotNull(attempt);
        Assert.False(attempt!.Review.Passed);
        Assert.Empty(settled);
        Assert.Empty(domain.Writes);
    }

    [Fact]
    public async Task TheOwedChapterStillLandsWhenItsOwnReviewPasses()
    {
        SampleDomain domain = new();

        RecordingDomainHost host = new((_, _, _, _) => Generated());

        AgentDomainCall owed = new(WorkId, domain.Key) { ScopeId = "Chapter-0001" };
        AgentDomainCall asked = new(WorkId, domain.Key) { ScopeId = "Chapter-0002" };

        List<AgentAttempt> settled = [];

        await AgentRewrites.RunAsync(
            domain,
            new AgentPreparation(asked) { Debts = [new AgentPreparation(owed)] },
            host,
            null,
            debt =>
            {
                settled.Add(debt);

                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.Single(settled);
        Assert.Equal("Chapter-0001", Assert.Single(domain.Writes).ScopeId);
    }

    [Fact]
    public async Task ADomainThatAsksForNoRetriesRunsExactlyOnceEvenWhenItFails()
    {
        SampleDomain domain = new()
        {
            Verdict = new AgentReview(false, [new AgentIssue("WordCountOff", AgentIssueSeverity.Error)])
        };

        int runs = 0;

        DomainFunction function = new(
            domain,
            WorkId,
            new RecordingDomainHost((_, _, _, _) =>
            {
                runs++;

                return Generated();
            }),
            new DomainSink(),
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);

        await function.InvokeAsync(
            new AIFunctionArguments { [SampleDomain.QueryField] = "铺一批素材" },
            TestContext.Current.CancellationToken);

        Assert.Equal(0, domain.Retries);
        Assert.Equal(1, runs);
        Assert.Empty(domain.Prompts);
        Assert.Empty(domain.Writes);
    }

    private static ValueTask<AgentDomainRun?> Generated()
    {
        using JsonDocument document = JsonDocument.Parse("{\"generated\":\"x\"}");

        return ValueTask.FromResult<AgentDomainRun?>(
            new AgentDomainRun(document.RootElement.Clone(), 120, 30, 128_000));
    }

    private static DomainFunction Function(SampleDomain domain)
    {
        return Function(domain, new DomainSink());
    }

    private static DomainFunction Function(SampleDomain domain, DomainSink sink)
    {
        return new DomainFunction(
            domain,
            WorkId,
            new RecordingDomainHost(Runner()),
            sink,
            new AgentDomains([domain], NullLogger<AgentDomains>.Instance),
            new RecordingDirectives(),
            NullLogger<AgentTools>.Instance);
    }

    private static DomainRunner Runner()
    {
        return (_, _, _, _) =>
        {
            using JsonDocument document = JsonDocument.Parse("{\"generated\":\"x\"}");

            return ValueTask.FromResult<AgentDomainRun?>(
                new AgentDomainRun(document.RootElement.Clone(), 120, 30, 128_000));
        };
    }
}
