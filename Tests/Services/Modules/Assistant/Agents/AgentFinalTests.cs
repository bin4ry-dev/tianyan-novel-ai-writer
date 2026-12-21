using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentFinalTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task ADomainThatReportsItIsDoneEndsTheTurnWithoutAskingTheMainModelAgain()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-1", domain.Key, Final("生成一条", true))
            .Turn()
            .Says("{\"generated\":\"甲\"}");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成一条素材"));

        Assert.Single(domain.Writes);
        Assert.Equal(2, fixture.Scripted.Calls);
        Assert.Empty(updates.OfType<GenerationUpdate.Text>());
        Assert.Single(updates.OfType<GenerationUpdate.Domain>());
    }

    [Fact]
    public async Task ADomainThatSaysNothingAboutBeingDoneStillGoesBackForTheClosingLine()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-1", domain.Key, Query("生成一条"))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("素材铺好了");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成一条素材"));

        Assert.Single(domain.Writes);
        Assert.Equal(3, fixture.Scripted.Calls);
        Assert.Contains(updates.OfType<GenerationUpdate.Text>(), spoken => spoken.Delta == "素材铺好了");
    }

    [Fact]
    public async Task ADomainThatReportsDoneButFallsShortOfTheAskedCountStillGoesBack()
    {
        SampleDomain domain = new() { Batch = 2 };

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-1", domain.Key, Final("生成两条", true))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("只出了一条");

        await Collect(fixture, Ask("生成两条"));

        AgentDomainCall written = Assert.Single(domain.Writes);

        Assert.Equal(2, written.Batch);
        Assert.Equal(3, fixture.Scripted.Calls);
    }

    [Fact]
    public async Task ADomainThatReportsDoneBesideASecondCallInTheSameReplyStillGoesBack()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-1", domain.Key, Final("第一条", true))
            .Calling("call-2", domain.Key, Final("第二条", true))
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("第一条好了，第二条这一轮没做");

        List<GenerationUpdate> updates = await Collect(fixture, Ask("生成两条"));

        Assert.Single(domain.Writes);
        Assert.Equal(3, fixture.Scripted.Calls);
        Assert.Contains(
            updates.OfType<GenerationUpdate.Tool>(),
            tool => tool.CallId == "call-2" && tool.Summary == RecordingDirectives.RepeatedPrefix + domain.Key);
    }

    [Fact]
    public async Task TheDoneFlagNeverReachesTheSubAgentThatWritesTheEntry()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Approvals.Remember();

        fixture.Scripted
            .Calling("call-1", domain.Key, Final("生成一条", true))
            .Turn()
            .Says("{\"generated\":\"甲\"}");

        await Collect(fixture, Ask("生成一条素材"));

        AgentDomainCall prepared = Assert.Single(domain.Prepared);

        Assert.False(prepared.Arguments.TryGetProperty(WorkArguments.Final, out _));
    }

    [Fact]
    public void TheDoneFlagIsDeclaredOnEveryCallableDomainButNeverRequired()
    {
        WorkSchemas schemas = new(new global::TY.Tests.Framework.Common.RecordingLogger<WorkSchemas>());

        foreach (string key in WorkAgentDomains.Keys)
        {
            System.Text.Json.JsonElement schema = schemas.Input(key);

            Assert.True(
                schema.GetProperty("properties").TryGetProperty(WorkArguments.Final, out System.Text.Json.JsonElement flag),
                key + " 的入参里没有 " + WorkArguments.Final);

            Assert.Equal("boolean", flag.GetProperty("type").GetString());
            Assert.NotEqual(string.Empty, flag.GetProperty("description").GetString());

            Assert.DoesNotContain(
                WorkArguments.Final,
                schema.GetProperty(AgentArguments.RequiredKeyword)
                    .EnumerateArray()
                    .Select(name => name.GetString()));
        }
    }

    [Fact]
    public void TheStepDirectiveTellsTheModelWhenToLeaveTheDoneFlagAlone()
    {
        string step = new WorkDirectives(
            new WorkSchemas(new global::TY.Tests.Framework.Common.RecordingLogger<WorkSchemas>()))
            .Mode(GenerationModes.Step);

        Assert.Contains(WorkArguments.Final, step, System.StringComparison.Ordinal);
        Assert.Contains("拿不准就不填", step, System.StringComparison.Ordinal);
    }

    private static Dictionary<string, object?> Query(string body)
    {
        return new Dictionary<string, object?> { [SampleDomain.QueryField] = body };
    }

    private static Dictionary<string, object?> Final(string body, bool done)
    {
        return new Dictionary<string, object?>
        {
            [SampleDomain.QueryField] = body,
            [WorkArguments.Final] = done
        };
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
