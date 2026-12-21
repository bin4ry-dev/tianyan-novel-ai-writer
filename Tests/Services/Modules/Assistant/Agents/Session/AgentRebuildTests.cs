using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentRebuildTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task ARebuiltSessionGivesTheModelBackTheTurnItHadForgotten()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        GenerationRebuild rebuilt = await RebuildAsync(
            fixture,
            [Said("m1", "第一问"), Answered("m2", "第一答")]);

        Assert.Equal(GenerationRebuildState.Rebuilt, rebuilt.State);
        Assert.Equal(2, rebuilt.Messages);

        GenerationHistory history = await HistoryAsync(fixture);

        Assert.Equal(
            [GenerationRoles.User, GenerationRoles.Assistant],
            history.Messages.Select(message => message.Role));

        Assert.Equal(["第一问", "第一答"], history.Messages.Select(message => message.Body));
    }

    [Fact]
    public async Task TheRebuiltSessionKeepsTheMessageIdentifiersItWasGiven()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await RebuildAsync(fixture, [Said("m1", "第一问"), Answered("m2", "第一答")]);

        Assert.Equal(["m1", "m2"], (await HistoryAsync(fixture)).Messages.Select(message => message.Id));
    }

    [Fact]
    public async Task ARebuiltToolCallComesBackPairedWithItsResultAndItsArguments()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await RebuildAsync(
            fixture,
            [
                Said("m1", "列一下角色"),
                Answered("m2", "列好了") with
                {
                    Steps =
                    [
                        new GenerationStep(GenerationStepKind.Tool, GenerationTools.List, "Character-0001 沈砚")
                        {
                            Arguments = "{\"domainKey\":\"Character\"}"
                        }
                    ]
                }
            ]);

        GenerationStep called = Assert.Single((await HistoryAsync(fixture)).Messages
            .SelectMany(message => message.Steps));

        Assert.Equal(GenerationTools.List, called.Name);
        Assert.Contains("Character", called.Arguments, System.StringComparison.Ordinal);
        Assert.Equal("Character-0001 沈砚", called.Body);
    }

    [Fact]
    public async Task TheRebuiltSessionIsWrittenToDiskSoTheNextOpenDoesNotRebuildAgain()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await RebuildAsync(fixture, [Said("m1", "第一问"), Answered("m2", "第一答")]);

        Assert.Contains(
            RecordingSessionStore.Key(WorkId, SessionKey, null),
            fixture.Sessions.Writes);

        fixture.Group.Forget();

        Assert.Equal(2, (await HistoryAsync(fixture)).Messages.Count);
    }

    [Fact]
    public async Task ASessionThatAlreadyHasHistoryIsLeftAlone()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted.Says("先聊一句");

        await Collect(fixture, Ask("开个头"));

        GenerationRebuild rebuilt = await RebuildAsync(fixture, [Said("m1", "另一问")]);

        Assert.Equal(GenerationRebuildState.Skipped, rebuilt.State);

        Assert.DoesNotContain(
            (await HistoryAsync(fixture)).Messages,
            message => message.Body == "另一问");
    }

    [Fact]
    public async Task AnEmptyDisplayRecordRebuildsNothing()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        Assert.Equal(GenerationRebuild.Skipped, await RebuildAsync(fixture, []));

        Assert.Empty(fixture.Sessions.Writes);
    }

    [Fact]
    public async Task ADomainSessionIsRebuiltFromItsOwnDisplayRecord()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        GenerationRebuild rebuilt = await fixture.Runner.RebuildAsync(
            WorkId,
            domain.Key,
            null,
            [Said("m1", "第一问"), Answered("m2", "第一答")],
            TestContext.Current.CancellationToken);

        Assert.Equal(GenerationRebuildState.Rebuilt, rebuilt.State);
        Assert.Equal(2, rebuilt.Messages);

        Assert.Contains(
            RecordingSessionStore.Key(WorkId, domain.Key, null),
            fixture.Sessions.Writes);

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            domain.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(["第一问", "第一答"], history.Messages.Select(message => message.Body));
    }

    [Fact]
    public async Task ADomainSessionWithNoDisplayRecordIsLeftAlone()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        Assert.Equal(
            GenerationRebuild.Skipped,
            await fixture.Runner.RebuildAsync(
                WorkId,
                domain.Key,
                null,
                [],
                TestContext.Current.CancellationToken));

        Assert.Empty(fixture.Sessions.Writes);
    }

    [Fact]
    public async Task ARebuiltTurnCarriesTheReferenceIdentifiersIntoWhatTheModelSees()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await RebuildAsync(
            fixture,
            [
                Said("m1", "照这条写") with
                {
                    References = [new GenerationReference(WorkDomains.CharacterKey, "Character-0001", "林东")],
                    Attachments = [new GenerationAttachment("设定.txt", "宗门分九脉。")]
                }
            ]);

        fixture.Scripted.Says("好");

        await Collect(fixture, Ask("接着写"));

        string spoken = string.Join("\n", fixture.Scripted.Prompts);

        Assert.Contains("Character-0001", spoken, System.StringComparison.Ordinal);
        Assert.Contains("宗门分九脉。", spoken, System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASessionThatBrokeIsSalvagedOnTheSpotInsteadOfStartingEmpty()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await Spoiled(fixture, SessionKey);

        fixture.Sessions.Salvage[SessionKey] = [Said("m1", "坏之前问的"), Answered("m2", "坏之前答的")];

        GenerationHistory history = await HistoryAsync(fixture);

        Assert.Equal(["坏之前问的", "坏之前答的"], history.Messages.Select(message => message.Body));

        Assert.Contains(RecordingSessionStore.Key(WorkId, SessionKey, null), fixture.Sessions.Broken);
    }

    [Fact]
    public async Task TheSalvagedSessionIsWrittenBackSoTheNextTurnStartsFromIt()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await Spoiled(fixture, SessionKey);

        fixture.Sessions.Salvage[SessionKey] = [Said("m1", "坏之前问的"), Answered("m2", "坏之前答的")];

        await HistoryAsync(fixture);

        Assert.Contains(RecordingSessionStore.Key(WorkId, SessionKey, null), fixture.Sessions.Writes);

        fixture.Group.Forget();

        Assert.Equal(2, (await HistoryAsync(fixture)).Messages.Count);
    }

    [Fact]
    public async Task ABrokenDomainSessionIsSalvagedTooSoItsSnapshotIsNotOverwrittenWithLess()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        await Spoiled(fixture, domain.Key);

        fixture.Sessions.Salvage[domain.Key] = [Said("m1", "域里问的"), Answered("m2", "域里答的")];

        GenerationHistory history = await fixture.Runner.HistoryAsync(
            WorkId,
            domain.Key,
            null,
            TestContext.Current.CancellationToken);

        Assert.Equal(["域里问的", "域里答的"], history.Messages.Select(message => message.Body));
    }

    [Fact]
    public async Task ABrokenSessionWithNothingToSalvageStillStartsFromEmpty()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await Spoiled(fixture, SessionKey);

        Assert.Empty((await HistoryAsync(fixture)).Messages);

        Assert.Contains(RecordingSessionStore.Key(WorkId, SessionKey, null), fixture.Sessions.Broken);
    }

    [Fact]
    public async Task ASalvagedToolCallKeepsItsArgumentsAndItsResult()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        await Spoiled(fixture, SessionKey);

        fixture.Sessions.Salvage[SessionKey] =
        [
            Said("m1", "列一下角色"),
            Answered("m2", "列好了") with
            {
                Steps =
                [
                    new GenerationStep(GenerationStepKind.Tool, GenerationTools.List, "Character-0001 沈砚")
                    {
                        Arguments = "{\"domainKey\":\"Character\"}"
                    }
                ]
            }
        ];

        GenerationStep called = Assert.Single((await HistoryAsync(fixture)).Messages
            .SelectMany(message => message.Steps));

        Assert.Equal(GenerationTools.List, called.Name);
        Assert.Contains("Character", called.Arguments, System.StringComparison.Ordinal);
        Assert.Equal("Character-0001 沈砚", called.Body);
    }

    private static async Task Spoiled(AgentsFixture fixture, string sessionKey)
    {
        await fixture.Sessions.WriteAsync(
            WorkId,
            sessionKey,
            null,
            System.Text.Json.JsonDocument.Parse("[1,2,3]").RootElement.Clone(),
            TestContext.Current.CancellationToken);

        fixture.Sessions.Writes.Clear();
    }

    private static GenerationMessage Said(string id, string body)
    {
        return new GenerationMessage(GenerationRoles.User, body) { Id = id };
    }

    private static GenerationMessage Answered(string id, string body)
    {
        return new GenerationMessage(GenerationRoles.Assistant, body) { Id = id };
    }

    private static async Task<GenerationRebuild> RebuildAsync(
        AgentsFixture fixture,
        IReadOnlyList<GenerationMessage> messages)
    {
        return await fixture.Runner.RebuildAsync(
            WorkId,
            SessionKey,
            null,
            messages,
            TestContext.Current.CancellationToken);
    }

    private static async Task<GenerationHistory> HistoryAsync(AgentsFixture fixture)
    {
        return await fixture.Runner.HistoryAsync(
            WorkId,
            SessionKey,
            null,
            TestContext.Current.CancellationToken);
    }

    private static GenerationRequest Ask(string body)
    {
        return new GenerationRequest(WorkId, SessionKey, new GenerationTurn.Message(body)) { OperationId = GenerationOperation.Create() };
    }

    private static async Task Collect(AgentsFixture fixture, GenerationRequest request)
    {
        await foreach (GenerationUpdate _ in fixture.Runner
            .RunAsync(request, TestContext.Current.CancellationToken))
        {
        }
    }
}
