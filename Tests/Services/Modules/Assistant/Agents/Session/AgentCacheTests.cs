using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentCacheTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task BrowsingColdHistoriesBuildsNoModelPipelineAndDoesNotKeepHandles()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        for (int index = 0; index < 40; index++)
        {
            GenerationHistory history = await fixture.Runner.HistoryAsync("Work-0001", "Conversation-" + index, null, Token);

            Assert.True(history.Ready);
            Assert.Empty(history.Messages);
        }

        Assert.Equal(0, fixture.Clients.Handouts);
        Assert.Equal(0, fixture.Group.CachedHandles);
    }

    [Fact]
    public async Task InPlaceHistoryChangesRemainVisibleEvenWithTheSameCountAndLastIdentifier()
    {
        using AgentsFixture fixture = new(new SampleDomain());
        GenerationRequest request = Ask("Conversation-mutable");
        AgentHandle handle = (await fixture.Group.MainAsync(request, Token))!;
        ChatMessage reply = new(ChatRole.Assistant, [new TextContent("第一版"), new TextReasoningContent("原思考")])
        {
            MessageId = "same-last-id"
        };
        handle.Session.SetInMemoryChatHistory([reply]);
        GenerationHistory first = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token);

        reply.Contents.OfType<TextContent>().Single().Text = "第二版";
        reply.Contents.OfType<TextReasoningContent>().Single().Text = "修改后的思考";
        reply.AdditionalProperties = new AdditionalPropertiesDictionary { ["ty.thoughtSeconds"] = 42 };
        GenerationHistory second = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token);

        Assert.Equal(first.Messages.Count, second.Messages.Count);
        Assert.Equal(first.Messages[^1].Id, second.Messages[^1].Id);
        Assert.Equal("第二版", second.Messages[^1].Body);
        Assert.Equal("修改后的思考", second.Messages[^1].Reasoning);
        Assert.Equal(42, second.Messages[^1].ThoughtSeconds);
        Assert.Equal("第一版", first.Messages[^1].Body);
    }

    [Fact]
    public async Task OnlyTheRecentSavedIdleHandlesStayAndEvictedHistoryStillReopens()
    {
        using AgentsFixture fixture = new();

        for (int index = 0; index < 30; index++)
        {
            fixture.Scripted.Says("答复" + index).Turn();
            await Run(fixture, Ask("Conversation-" + index));
        }

        Assert.InRange(fixture.Group.CachedHandles, 1, 17);
        int created = fixture.Clients.Handouts;
        GenerationHistory history = await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0", null, Token);

        Assert.Contains(history.Messages, message => message.Body == "答复0");
        Assert.Equal(created, fixture.Clients.Handouts);
    }

    [Fact]
    public async Task AReleaseWaitsForTheWorkLeaseAndNeverDeletesHistory()
    {
        using AgentsFixture fixture = new();
        fixture.Scripted.Says("保留正文");
        await Run(fixture, Ask("Conversation-0001"));

        using (fixture.Group.Hold("Work-0001"))
        {
            fixture.Runner.Release("Work-0001");
            Assert.Equal(1, fixture.Group.CachedHandles);
        }

        Assert.Equal(0, fixture.Group.CachedHandles);
        GenerationHistory history = await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0001", null, Token);
        Assert.Contains(history.Messages, message => message.Body == "保留正文");
    }

    [Fact]
    public async Task APendingApprovalSurvivesWorkReleaseAndRunsOnceWhenAnswered()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);

        fixture.Scripted.Calling("call-write", domain.Key, new Dictionary<string, object?>
        {
            [SampleDomain.QueryField] = "角色"
        }).Turn().Says("{\"generated\":\"甲\"}").Turn().Says("好了");

        List<GenerationUpdate> first = await Run(fixture, Ask("Conversation-0001"));
        GenerationUpdate.Approval approval = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        fixture.Runner.Release("Work-0001");

        Assert.Equal(1, fixture.Group.CachedHandles);
        Assert.Empty(domain.Writes);

        await Run(fixture, Ask("Conversation-0001") with
        {
            Turn = new GenerationTurn.Approval(approval.CallId, true, string.Empty)
        });

        Assert.Single(domain.Writes);
    }

    [Fact]
    public async Task DeletingOneSessionDropsItsPendingHandleWithoutAffectingAnother()
    {
        using AgentsFixture fixture = new();
        fixture.Scripted.Says("甲").Turn().Says("乙");
        await Run(fixture, Ask("Conversation-0001"));
        await Run(fixture, Ask("Conversation-0002"));

        fixture.Runner.Release("Work-0001", "Conversation-0001");

        Assert.Equal(1, fixture.Group.CachedHandles);
        Assert.Contains((await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0002", null, Token)).Messages,
            message => message.Body == "乙");
    }

    [Fact]
    public async Task ColdHistoryKeepsModeCompactionAndTheExactMessagesWithoutChangingTheStoredState()
    {
        using AgentsFixture fixture = new();
        fixture.Scripted.Thinks("保留思考").Says("保留正文");
        GenerationRequest request = Ask("Conversation-0001") with { ModeKey = GenerationModes.Plan };
        await Run(fixture, request);
        GenerationHistory warm = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token);
        string? before = fixture.Sessions.Raw(request.WorkId, request.SessionKey, null);
        fixture.Group.Forget();
        int created = fixture.Clients.Handouts;

        GenerationHistory cold = await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token);

        Assert.Equal(JsonSerializer.Serialize(warm), JsonSerializer.Serialize(cold));
        Assert.Equal(before, fixture.Sessions.Raw(request.WorkId, request.SessionKey, null));
        Assert.Contains(AgentContext.CompactionStateKey, before!);
        Assert.Equal(created, fixture.Clients.Handouts);
        Assert.Equal(0, fixture.Group.CachedHandles);
    }

    [Fact]
    public async Task UnsavedHandlesAreNeverEvictedEvenWhenTheIdleCapacityIsExceeded()
    {
        using AgentsFixture fixture = new();
        AgentHandle handle = (await fixture.Group.MainAsync(Ask("Conversation-unsaved"), Token))!;
        handle.Session.SetInMemoryChatHistory([new ChatMessage(ChatRole.User, "未提交的原文")]);

        for (int index = 0; index < 20; index++)
        {
            fixture.Scripted.Says("答复").Turn();
            await Run(fixture, Ask("Conversation-" + index));
        }

        fixture.Runner.Release("Work-0001");

        Assert.Equal(1, fixture.Group.CachedHandles);
        Assert.Contains((await fixture.Runner.HistoryAsync("Work-0001", "Conversation-unsaved", null, Token)).Messages,
            message => message.Body == "未提交的原文");
    }

    [Fact]
    public async Task AFailedSaveRevokesEvictionEligibilityUntilTheChangedHistoryIsSaved()
    {
        using AgentsFixture fixture = new();
        GenerationRequest request = Ask("Conversation-0001");
        fixture.Scripted.Says("已保存正文");
        await Run(fixture, request);
        AgentHandle handle = (await fixture.Group.MainAsync(request, Token))!;
        handle.Session.SetInMemoryChatHistory([new ChatMessage(ChatRole.User, "失败后仍须保留")]);
        fixture.Sessions.FailWrites = true;

        await Assert.ThrowsAsync<System.IO.IOException>(async () => await fixture.Group.SaveAsync(handle, Token));
        fixture.Runner.Release(request.WorkId);

        Assert.Equal(1, fixture.Group.CachedHandles);
        Assert.Contains((await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token)).Messages,
            message => message.Body == "失败后仍须保留");

        fixture.Sessions.FailWrites = false;
        await fixture.Group.SaveAsync(handle, Token);
        fixture.Runner.Release(request.WorkId);

        Assert.Equal(0, fixture.Group.CachedHandles);
        Assert.Contains((await fixture.Runner.HistoryAsync(request.WorkId, request.SessionKey, null, Token)).Messages,
            message => message.Body == "失败后仍须保留");
    }

    [Fact]
    public async Task AColdPendingApprovalIsSealedWhenTheNextMessageNamesAnotherModel()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        fixture.Scripted.Calling("old-call", domain.Key, new Dictionary<string, object?> { [SampleDomain.QueryField] = "旧请求" })
            .Turn().Says("新的答复");
        await Run(fixture, Ask("Conversation-0001") with { ProviderKey = "alpha", ModelId = "sample-model" });
        fixture.Group.Forget();
        await fixture.Runner.HistoryAsync("Work-0001", "Conversation-0001", null, Token);

        List<GenerationUpdate> updates = await Run(fixture, Ask("Conversation-0001") with
        {
            ProviderKey = "beta",
            ModelId = "sample-model"
        });

        Assert.DoesNotContain(updates, update => update is GenerationUpdate.Approval { CallId: "old-call" });
        Assert.Contains(updates, update => update is GenerationUpdate.Text { Delta: "新的答复" });
        Assert.Empty(domain.Writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALeaseEndingAfterNewHandlesWereCreatedStillHonorsTheEarlierWorkRelease(bool singleSession)
    {
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        using AgentsFixture fixture = new(entered, release);
        fixture.Scripted.Says("后台完成");
        Task<List<GenerationUpdate>> running = Run(fixture, Ask("Conversation-late"));

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), Token), "构建句柄没有进入读取");
            fixture.Runner.Release("Work-0001", singleSession ? "Conversation-late" : null);
        }
        finally
        {
            release.Set();
            await running;
        }

        Assert.Equal(0, fixture.Group.CachedHandles);
    }

    [Fact]
    public async Task DomainTransientStateEndsAtTheOperationBoundaryNotAtEveryAttempt()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        GenerationRequest request = Ask("Conversation-0001");
        fixture.Scripted.Says("第一段").Turn().Says("续写");

        await Run(fixture, request);
        Assert.Empty(domain.Completed);
        await Run(fixture, request with { Turn = new GenerationTurn.Resume() });
        Assert.Empty(domain.Completed);

        await fixture.Runner.ConcludeAsync(request, true, Token);

        Assert.Equal((request.WorkId, request.OperationId), Assert.Single(domain.Completed));
    }

    [Fact]
    public async Task EachDirectChapterEndsItsOwnTransientOperationState()
    {
        SampleDomain domain = new();
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0002", "第二章"));
        using AgentsFixture fixture = new(domain);
        fixture.Scripted.Says("{\"generated\":\"甲\"}").Turn().Says("{\"generated\":\"乙\"}");
        GenerationRequest request = Ask("Sample") with
        {
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001", "Sample-0002"]
        };

        await Run(fixture, request);

        Assert.Equal(
            request.EntryIds.Select(id => (request.WorkId, GenerationOperation.Derive(request.OperationId, id))),
            domain.Completed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledDirectChaptersStillEndTheirTransientState(bool cancelled)
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        SampleDomain domain = new()
        {
            Observed = step =>
            {
                if (cancelled && step == nameof(SampleDomain.PrepareAsync))
                {
                    stop.Cancel();
                }
            },
            Fault = _ => cancelled ? null : new InvalidOperationException("测试用前置失败")
        };
        domain.Entries.Add(new AgentEntryRef(domain.Key, "Sample-0001", "第一章"));
        using AgentsFixture fixture = new(domain);
        GenerationRequest request = Ask("Sample") with
        {
            ModeKey = GenerationModes.Plan,
            TargetKey = domain.Key,
            EntryIds = ["Sample-0001"]
        };

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, stop.Token))
        {
            Assert.NotNull(update);
        }

        Assert.Empty(domain.Writes);
        Assert.Equal((request.WorkId, GenerationOperation.Derive(request.OperationId, "Sample-0001")),
            Assert.Single(domain.Completed));
    }

    private static GenerationRequest Ask(string session)
    {
        return new GenerationRequest("Work-0001", session, new GenerationTurn.Message("问一段"))
        {
            OperationId = GenerationOperation.Create()
        };
    }

    private static async Task<List<GenerationUpdate>> Run(AgentsFixture fixture, GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner.RunAsync(request, Token))
        {
            updates.Add(update);
        }

        return updates;
    }
}
