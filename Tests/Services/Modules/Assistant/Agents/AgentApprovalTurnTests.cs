using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentApprovalTurnTests
{
    private const string WorkId = "Work-0001";

    private const string SessionKey = "Conversation-0001";

    [Fact]
    public async Task SayingTheSameWordsAgainStillShowsTheModelItsLastReply()
    {
        using AgentsFixture fixture = new();

        fixture.Scripted
            .Says("第一次的答复")
            .Turn()
            .Says("第二次的答复");

        await Collect(fixture, Ask("继续"));
        await Collect(fixture, Ask("继续"));

        IReadOnlyList<string> second = fixture.Scripted.Sent[^1];

        Assert.True(
            second.Any(line => line.Contains("第一次的答复", StringComparison.Ordinal)),
            "第二轮发给模型的历史里没有第一轮的答复：" + string.Join(" | ", second));
        Assert.Equal(2, second.Count(line => line.StartsWith("user:继续", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task AnApprovalClickAfterTheAutoChoiceMovedStillRunsTheCall()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "抓原文"
            })
            .Turn()
            .Says("{\"generated\":\"甲\"}")
            .Turn()
            .Says("做完了");

        List<GenerationUpdate> first = await Collect(fixture, Ask("拆这本书") with
        {
            ProviderKey = "Custom-0001",
            ModelId = "first-choice"
        });

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        List<GenerationUpdate> second = await Collect(
            fixture,
            new GenerationRequest(
                WorkId,
                SessionKey,
                new GenerationTurn.Approval(waiting.CallId, true, string.Empty, GenerationApprovalScope.Global))
            {
                OperationId = GenerationOperation.Create(),
                ProviderKey = "Custom-0002",
                ModelId = "moved-choice"
            });

        Assert.Single(domain.Writes);
        Assert.Contains(second.OfType<GenerationUpdate.Text>(), text => text.Delta.Contains("做完了"));
    }

    [Fact]
    public async Task StoppingAnApprovedCallMidRunLeavesARecordSoTheNextTurnKnowsItWasStopped()
    {
        SampleDomain domain = new();

        using AgentsFixture fixture = new(domain);

        fixture.Scripted.HoldCall = 2;

        fixture.Scripted
            .Calling("call-1", domain.Key, new Dictionary<string, object?>
            {
                [SampleDomain.QueryField] = "润色第一章"
            })
            .Turn()
            .Thinks("想到一半")
            .Turn()
            .Says("好的");

        List<GenerationUpdate> first = await Collect(fixture, Ask("润色第一章"));

        GenerationUpdate.Approval waiting = Assert.Single(first.OfType<GenerationUpdate.Approval>());

        using CancellationTokenSource stop = new();

        bool heard = false;

        await using (IAsyncEnumerator<GenerationUpdate> stream = fixture.Runner
            .RunAsync(
                new GenerationRequest(
                    WorkId,
                    SessionKey,
                    new GenerationTurn.Approval(waiting.CallId, true, string.Empty))
                {
                    OperationId = GenerationOperation.Create()
                },
                stop.Token)
            .GetAsyncEnumerator(stop.Token))
        {
            while (await stream.MoveNextAsync())
            {
                if (stream.Current is GenerationUpdate.Working)
                {
                    heard = true;

                    await stop.CancelAsync();

                    break;
                }
            }
        }

        Assert.True(heard, "子域还没开始想就结束了");

        fixture.Group.Forget();

        await Collect(fixture, Ask("继续"));

        IReadOnlyList<string> third = fixture.Scripted.Sent[^1];

        Assert.Contains(
            third,
            line => line.StartsWith("tool:", StringComparison.Ordinal)
                && line.Contains(RecordingDirectives.InterruptedPrefix + domain.Key, StringComparison.Ordinal));
        Assert.DoesNotContain(
            third,
            line => line.Contains(RecordingDirectives.ExpiredReason, StringComparison.Ordinal));
        Assert.Empty(domain.Writes);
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
