using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentStepArgumentTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task AToolStepCarriesItsArgumentsBackOutOfTheSession()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-1", WorkLocateTool.ToolName, new Dictionary<string, object?>
            {
                [WorkArguments.Query] = "恐怖复苏"
            })
            .Returned("call-1", "神明复苏之时  ch-1")
            .Turn()
            .Says("找到了");

        await Collect(fixture, Ask("查一下恐怖复苏"));

        GenerationStep called = Assert.Single(Steps(await HistoryAsync(fixture)));

        Assert.Equal(WorkLocateTool.ToolName, called.Name);
        Assert.Contains("恐怖复苏", called.Arguments);
    }

    [Fact]
    public async Task TheArgumentsStillComeBackAfterTheConversationIsReopened()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-1", WorkLocateTool.ToolName, new Dictionary<string, object?>
            {
                [WorkArguments.Query] = "恐怖复苏"
            })
            .Returned("call-1", "神明复苏之时  ch-1")
            .Turn()
            .Says("找到了");

        await Collect(fixture, Ask("查一下恐怖复苏"));

        fixture.Group.Forget();

        Assert.Contains("恐怖复苏", Assert.Single(Steps(await HistoryAsync(fixture))).Arguments);
    }

    [Fact]
    public async Task AToolCallWithoutArgumentsLeavesTheSlotEmptyRatherThanAnEmptyObject()
    {
        using AgentsFixture fixture = new(new SampleDomain());

        fixture.Scripted
            .Calling("call-1", WorkLocateTool.ToolName, new Dictionary<string, object?>())
            .Returned("call-1", "什么都没找到")
            .Turn()
            .Says("没找到");

        await Collect(fixture, Ask("随便查查"));

        Assert.Equal(string.Empty, Assert.Single(Steps(await HistoryAsync(fixture))).Arguments);
    }

    private static IEnumerable<GenerationStep> Steps(GenerationHistory history)
    {
        return history.Messages
            .SelectMany(message => message.Steps)
            .Where(step => step.Kind == GenerationStepKind.Tool);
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
