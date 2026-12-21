using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentRetentionTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwitchingModesNeverLeavesTheFrameworksOwnNoticeSittingInTheHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("按步骤来").Turn().Says("按计划来");

        await Collect(fixture, Ask("第一问") with { ModeKey = GenerationModes.Step });
        await Collect(fixture, Ask("第二问") with { ModeKey = GenerationModes.Plan });

        IReadOnlyList<GenerationMessage> history =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.DoesNotContain(
            history,
            message => message.Body.Contains("Mode changed", StringComparison.Ordinal));

        Assert.Equal(
            ["第一问", "第二问"],
            history.Where(message => message.Role == GenerationRoles.User).Select(message => message.Body));
    }

    [Fact]
    public async Task TheModeNoticeIsFoldedIntoTheTurnItBelongsToWhenThatTurnIsDeleted()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("按步骤来").Turn().Says("按计划来");

        await Collect(fixture, Ask("第一问") with { ModeKey = GenerationModes.Step });
        await Collect(fixture, Ask("第二问") with { ModeKey = GenerationModes.Plan });

        IReadOnlyList<GenerationMessage> history =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        GenerationMessage second = history.Last(message => message.Role == GenerationRoles.User);

        Assert.True(await fixture.Runner.RemoveAsync(WorkId, SessionKey, null, second.Id, true, Token));

        IReadOnlyList<GenerationMessage> after =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.Equal(
            ["第一问"],
            after.Where(message => message.Role == GenerationRoles.User).Select(message => message.Body));

        Assert.DoesNotContain(after, message => message.Body == "按计划来");
    }

    [Fact]
    public async Task AQuestionCarriesTheIdentityTheInterfaceGaveItRightIntoTheHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("好的");

        await Collect(fixture, Ask("写一个反派法师", "ui-0001"));

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("ui-0001", spoken.Id);
    }

    [Fact]
    public async Task AQuestionStoppedPartWayThroughIsStillRememberedByTheModel()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("刚开口就被叫停");

        await StoppedAsync(fixture, Ask("已经打包过了，现在生成第一章", "ui-stop"));

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("已经打包过了，现在生成第一章", spoken.Body);
        Assert.Equal("ui-stop", spoken.Id);
    }

    [Fact]
    public async Task AQuestionStoppedBeforeTheModelWasEvenReachedIsLeftForTheRecordToPutBack()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("来不及开口");

        using CancellationTokenSource source = new();

        await source.CancelAsync();

        await using IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("还没发出去就停了", "ui-early"), source.Token)
            .GetAsyncEnumerator(source.Token);

        while (await stream.MoveNextAsync())
        {
        }

        Assert.Empty((await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages);
    }

    [Fact]
    public async Task AQuestionAbandonedMidStreamIsStillRememberedByTheModel()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一段").Says("第二段");

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("中途别走", "ui-walk"), Token)
            .GetAsyncEnumerator(Token))
        {
            await stream.MoveNextAsync();
        }

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("中途别走", spoken.Body);
        Assert.Equal("ui-walk", spoken.Id);
    }

    [Fact]
    public async Task AQuestionAbandonedMidStreamLandsOnDiskRatherThanOnlyInMemory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一段").Says("第二段");

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("中途别走也要落盘", "ui-walk-disk"), Token)
            .GetAsyncEnumerator(Token))
        {
            await stream.MoveNextAsync();
        }

        fixture.Group.Forget();

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("中途别走也要落盘", spoken.Body);
        Assert.Equal("ui-walk-disk", spoken.Id);
    }

    [Fact]
    public async Task WhatTheModelAlreadySaidBeforeBeingStoppedStaysInTheHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("已经说出口的这半句").Says("这一句还没来得及说");

        await StoppedAsync(fixture, Ask("说一半就停", "ui-half"));

        fixture.Group.Forget();

        IReadOnlyList<GenerationMessage> history =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.Equal("说一半就停", Assert.Single(
            history,
            message => message.Role == GenerationRoles.User).Body);

        Assert.Contains(
            history,
            message => message.Role == GenerationRoles.Assistant
                && message.Body.Contains("已经说出口的这半句", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AQuestionWhoseTurnBrokeDownIsStillRememberedSoTheRetryAnswersIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.FailStreamingTimes = 1;

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await Collect(fixture, Ask("服务断了也要记住", "ui-fail")));

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("服务断了也要记住", spoken.Body);
        Assert.Equal("ui-fail", spoken.Id);
    }

    [Fact]
    public async Task AStoppedQuestionIsRememberedOnceEvenIfTheSameTurnIsRunAgain()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一次").Turn().Says("第二次");

        await StoppedAsync(fixture, Ask("只记一次", "ui-once"));

        await Collect(fixture, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Resume()) { OperationId = GenerationOperation.Create() });

        IReadOnlyList<GenerationMessage> history =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.Single(history, message => message.Body == "只记一次");
    }

    [Fact]
    public async Task AStoppedQuestionLandsOnDiskRatherThanOnlyInMemory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("刚开口就被叫停");

        await StoppedAsync(fixture, Ask("落盘再说", "ui-disk"));

        fixture.Group.Forget();

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("落盘再说", spoken.Body);
    }

    [Fact]
    public async Task ANudgeStaysOutOfTheHistoryEvenAfterItsWordingChangesWithTheInterfaceLanguage()
    {
        RecordingDirectives directives = new();

        using AgentsFixture fixture = new(directives, new SampleDomain());

        fixture.Scripted.Says("第一答").Turn().Says("接着答");

        await Collect(fixture, Ask("第一问", "ui-1"));
        await Collect(fixture, new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Resume()) { OperationId = GenerationOperation.Create() });

        fixture.Group.Forget();

        directives.Resume = "Carry on and finish this";

        IReadOnlyList<GenerationMessage> history =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.Equal(
            ["ui-1"],
            history.Where(message => message.Role == GenerationRoles.User).Select(message => message.Id));

        Assert.DoesNotContain(history, message => message.Body == RecordingDirectives.ResumeNudge);
    }

    [Fact]
    public async Task ANudgeSavedBeforeItWasMarkedIsMarkedOnTheNextOpenSoALaterLanguageSwitchCannotUnmaskIt()
    {
        RecordingDirectives directives = new();

        using AgentsFixture fixture = new(directives, new SampleDomain());

        fixture.Scripted.Says("第一答");

        await Collect(fixture, Ask("第一问", "ui-1"));

        AgentHandle handle = (await fixture.Group.MainAsync(Ask("第一问"), Token))!;

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        history!.Add(new ChatMessage(ChatRole.User, RecordingDirectives.ResumeNudge) { MessageId = "old-nudge" });

        handle.Session.SetInMemoryChatHistory(history);

        await fixture.Group.SaveAsync(handle, Token);

        fixture.Group.Forget();

        await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token);

        fixture.Group.Forget();

        directives.Resume = "Carry on and finish this";

        IReadOnlyList<GenerationMessage> after =
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages;

        Assert.Equal(
            ["ui-1"],
            after.Where(message => message.Role == GenerationRoles.User).Select(message => message.Id));
    }

    [Fact]
    public async Task AMendedQuestionIsSlottedInFrontOfTheTurnThatCameAfterIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一答").Turn().Says("第三答");

        await Collect(fixture, Ask("第一问", "ui-1"));
        await Collect(fixture, Ask("第三问", "ui-3"));

        GenerationRebuild mended = await fixture.Runner.MendAsync(
            WorkId,
            SessionKey,
            null,
            [new GenerationGap("ui-3", [new GenerationMessage(GenerationRoles.User, "中间那一问") { Id = "ui-2" }])],
            Token);

        Assert.Equal(GenerationRebuildState.Mended, mended.State);

        Assert.Equal(
            ["ui-1", "ui-2", "ui-3"],
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages
                .Where(message => message.Role == GenerationRoles.User)
                .Select(message => message.Id));
    }

    [Fact]
    public async Task AGapWithNowhereToGoIsSkippedRatherThanReportedAsABrokenRebuild()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("第一答");

        await Collect(fixture, Ask("第一问", "ui-1"));

        GenerationRebuild mended = await fixture.Runner.MendAsync(
            WorkId,
            SessionKey,
            null,
            [new GenerationGap("ui-gone", [new GenerationMessage(GenerationRoles.User, "没处放的一问") { Id = "ui-2" }])],
            Token);

        Assert.Equal(GenerationRebuildState.Skipped, mended.State);

        Assert.DoesNotContain(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Body == "没处放的一问");
    }

    [Fact]
    public async Task AToolRoundThatFinishedBeforeTheStopLeavesEveryCallPairedWithItsResult()
    {
        SampleDomain domain = new();

        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "已有条目"));

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-read", GenerationTools.List, new Dictionary<string, object?>
            {
                [AgentTools.DomainArgument] = domain.Key
            })
            .Turn()
            .Says("这个域下已经有一条");

        using CancellationTokenSource source = new();

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(Ask("列一下再停", "ui-round"), source.Token)
            .GetAsyncEnumerator(source.Token))
        {
            while (await stream.MoveNextAsync())
            {
                if (stream.Current is GenerationUpdate.Tool { Name: "", Summary.Length: > 0 })
                {
                    await source.CancelAsync();
                }
            }
        }

        AgentHandle handle = (await fixture.Group.MainAsync(Ask("列一下再停"), Token))!;

        Assert.True(handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));

        Assert.Contains(
            history!,
            message => message.Role == ChatRole.Assistant
                && message.Contents.OfType<FunctionCallContent>().Any(call => call.CallId == "call-read"));

        Assert.Contains(
            history!,
            message => message.Role == ChatRole.Tool
                && message.Contents.OfType<FunctionResultContent>().Any(result => result.CallId == "call-read"));

        Assert.DoesNotContain(
            history!,
            message => message.Role == ChatRole.Assistant
                && message.Contents.OfType<FunctionResultContent>().Any());

        for (int index = 0; index < history!.Count; index++)
        {
            foreach (FunctionCallContent call in history[index].Contents.OfType<FunctionCallContent>())
            {
                Assert.Contains(
                    history.Skip(index + 1).TakeWhile(message => message.Role == ChatRole.Tool),
                    message => message.Contents
                        .OfType<FunctionResultContent>()
                        .Any(result => result.CallId == call.CallId));
            }
        }
    }

    private static async Task StoppedAsync(AgentsFixture fixture, GenerationRequest request)
    {
        using CancellationTokenSource source = new();

        await using IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(request, source.Token)
            .GetAsyncEnumerator(source.Token);

        await stream.MoveNextAsync();

        await source.CancelAsync();

        while (await stream.MoveNextAsync())
        {
        }
    }

    [Fact]
    public async Task AQuestionCarryingOnlyReferencesIsStillVisibleInTheHistory()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("看过了");

        GenerationRequest request = Ask(string.Empty, "ui-refs") with
        {
            References = [new GenerationReference(SampleDomain.DomainKey, "Sample-0001", "第一章")]
        };

        await Collect(fixture, request);

        GenerationMessage spoken = Assert.Single(
            (await fixture.Runner.HistoryAsync(WorkId, SessionKey, null, Token)).Messages,
            message => message.Role == GenerationRoles.User);

        Assert.Equal("第一章", Assert.Single(spoken.Mentions));
    }

    private static GenerationRequest Ask(string body, string id = "")
    {
        return new GenerationRequest(
            WorkId,
            SessionKey,
            new GenerationTurn.Message(body) { Id = id })
        {
            OperationId = GenerationOperation.Create()
        };
    }

    private static async Task<List<GenerationUpdate>> Collect(
        AgentsFixture fixture,
        GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        return updates;
    }
}
