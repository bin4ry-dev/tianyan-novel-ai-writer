using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentDomainRunnerTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task ASubAgentThatGoesSilentIsStoppedAndTheMainModelHearsWhy()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Clients.Idle = Quick();

        fixture.Scripted.HoldCall = 2;

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Thinks("想到一半")
            .Turn()
            .Says("这一步卡住了，换个模型再试");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写一个反派法师"));

        string reason = RecordingDirectives.FaultedPrefix + domain.Key + "|" + fixture.Directives.Feedback(new(GenerationCause.ModelIdleTimeout) { Limit = 1 });

        Assert.Empty(domain.Writes);
        Assert.Single(domain.Prepared);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-write" && tool.Summary == reason);

        Assert.Contains(
            fixture.Scripted.Sent[^1],
            line => line.Contains(reason, StringComparison.Ordinal));

        GenerationUpdate.Working[] beats = [.. updates.OfType<GenerationUpdate.Working>()];

        Assert.Contains(beats, beat => beat.Delta.Contains(RecordingDirectives.WaitingPrefix, StringComparison.Ordinal));
        Assert.Contains(beats, beat => beat.Delta.Contains(RecordingDirectives.StalledPrefix + "1", StringComparison.Ordinal));
        Assert.All(beats, beat => Assert.Equal("call-write", beat.CallId));

        Assert.False(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Cancelled);
    }

    [Fact]
    public async Task ASubAgentStuckBeforeAnyOutputIsNotWaitedOnASecondTimeWithoutStreaming()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Clients.Idle = Quick();

        fixture.Scripted.HoldCall = 2;
        fixture.Scripted.HoldBeforeOutput = true;

        fixture.Scripted
            .Calling("call-write", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "写一个反派法师"
            })
            .Turn()
            .Says("{\"generated\":\"不该出现\"}")
            .Turn()
            .Says("这一步卡住了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("写一个反派法师"));

        Assert.Equal(3, fixture.Scripted.Calls);
        Assert.Empty(domain.Writes);

        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-write"
                && tool.Summary == RecordingDirectives.FaultedPrefix + domain.Key + "|" + fixture.Directives.Feedback(new(GenerationCause.ModelIdleTimeout) { Limit = 1 }));
    }

    private static ModelIdlePolicy Quick()
    {
        return new ModelIdlePolicy(
            TimeSpan.FromMilliseconds(100),
            TimeSpan.FromMilliseconds(600),
            TimeSpan.FromSeconds(10));
    }

    private static GenerationRequest Ask(string body)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body)) { OperationId = GenerationOperation.Create() };
    }

    private static async Task<List<GenerationUpdate>> Collect(AgentsFixture fixture, GenerationRequest request)
    {
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in fixture.Runner
            .RunAsync(request, TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        return updates;
    }
}
