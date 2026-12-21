using System.Collections.Generic;
using System.Linq;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentSalvageTests
{
    private const string Author = "Conversation";

    [Fact]
    public void RawContentAndToolResultRemainUntouchedUntilSalvageFinishes()
    {
        AgentSalvage salvage = new();
        object protectedData = new();
        TextReasoningContent reasoning = new("完整思考") { RawRepresentation = protectedData };
        FunctionResultContent result = new("call", "完整工具结果") { RawRepresentation = protectedData };
        salvage.Absorb(Said(ChatRole.Assistant, "m1", reasoning));
        salvage.Absorb(Said(ChatRole.Assistant, "m1", new FunctionCallContent("call", "Read")));
        salvage.Absorb(Said(ChatRole.Tool, "m2", result));
        Assert.Same(result, salvage.Result("call"));
        Assert.Same(protectedData, result.RawRepresentation);
        Assert.Same(protectedData, reasoning.RawRepresentation);
        Assert.NotEmpty(salvage.Taken(Author));
        Assert.Null(salvage.Result("call"));
        Assert.Equal(0, Pending(salvage).Capacity);
    }

    [Fact(Explicit = true)]
    public void ReportCompletedSalvageBufferRetention()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("取消补写缓冲释放");
        AgentSalvage salvage = new();

        for (int index = 0; index < 20000; index++)
        {
            salvage.Absorb(Said(ChatRole.Assistant, "message", new TextContent("正文")));
        }

        salvage.Finish();
        report.Count("B11 完成后列表容量", Pending(salvage).Capacity);
        report.Output("完成后补写", salvage.Taken(Author).Count.ToString());
        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static List<AgentResponseUpdate> Pending(AgentSalvage salvage)
    {
        return (List<AgentResponseUpdate>)typeof(AgentSalvage)
            .GetFields(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            .Single(field => field.FieldType == typeof(List<AgentResponseUpdate>)).GetValue(salvage)!;
    }

    [Fact]
    public void AToolRoundThatFinishedBeforeTheStopComesBackAsACallThenItsResultThenTheWords()
    {
        AgentSalvage salvage = new();

        salvage.Absorb(Said(ChatRole.Assistant, "m1", new TextReasoningContent("先列一下")));
        salvage.Absorb(Said(ChatRole.Assistant, "m1", new FunctionCallContent("c1", "ListEntries")));
        salvage.Absorb(Said(ChatRole.Tool, "t1", new FunctionResultContent("c1", "Character-0001 陈默")));
        salvage.Absorb(Said(ChatRole.Assistant, "m2", new TextContent("已经有一个角色")));

        IReadOnlyList<ChatMessage> said = salvage.Taken(Author);

        Assert.Equal([ChatRole.Assistant, ChatRole.Tool, ChatRole.Assistant], said.Select(message => message.Role));

        Assert.DoesNotContain(
            said.Where(message => message.Role == ChatRole.Assistant),
            message => message.Contents.OfType<FunctionResultContent>().Any());

        Assert.IsType<TextReasoningContent>(said[0].Contents[0]);
        Assert.Equal("c1", Assert.Single(said[1].Contents.OfType<FunctionResultContent>()).CallId);
        Assert.Equal("已经有一个角色", said[2].Text);
        Assert.All(said, message => Assert.Equal(Author, message.AuthorName));
    }

    [Fact]
    public void ACallThatWasStillRunningWhenTheStopCameIsClosedRatherThanLeftHanging()
    {
        AgentSalvage salvage = new();

        salvage.Absorb(Said(ChatRole.Assistant, "m1", new FunctionCallContent("c1", "Manuscript")));

        IReadOnlyList<ChatMessage> said = salvage.Taken(Author);

        Assert.Equal([ChatRole.Assistant, ChatRole.Tool], said.Select(message => message.Role));
        Assert.Equal("c1", Assert.Single(said[1].Contents.OfType<FunctionResultContent>()).CallId);
    }

    [Fact]
    public void ThinkingThatNeverReachedWordsOrACallIsNotHandedToTheModel()
    {
        AgentSalvage salvage = new();

        salvage.Absorb(Said(ChatRole.Assistant, "m1", new TextReasoningContent("还在想")));

        Assert.Empty(salvage.Taken(Author));
    }

    [Fact]
    public void ATurnThatFinishedOnItsOwnHasNothingLeftToSalvage()
    {
        AgentSalvage salvage = new();

        salvage.Absorb(Said(ChatRole.Assistant, "m1", new TextContent("说完了")));
        salvage.Finish();
        salvage.Absorb(Said(ChatRole.Assistant, "m2", new TextContent("不该再收")));

        Assert.Empty(salvage.Taken(Author));
    }

    [Fact]
    public void AMessageTheHistoryAlreadyHoldsIsNotAddedTwice()
    {
        List<ChatMessage> history =
        [
            new ChatMessage(ChatRole.User, "写第一章") { MessageId = "u1" },
            new ChatMessage(ChatRole.Assistant, "已经在了") { MessageId = "m1" }
        ];

        int added = AgentSalvage.Into(
            history,
            [
                new ChatMessage(ChatRole.Assistant, "已经在了") { MessageId = "m1" },
                new ChatMessage(ChatRole.Assistant, "新的一句") { MessageId = "m2" }
            ]);

        Assert.Equal(1, added);
        Assert.Equal(["u1", "m1", "m2"], history.Select(message => message.MessageId));
    }

    [Fact]
    public void AResultThatStreamedBeforeTheStopCanBeLookedUpByItsCall()
    {
        AgentSalvage salvage = new();

        salvage.Absorb(Said(ChatRole.Assistant, "m1", new FunctionCallContent("c1", "Polish")));
        salvage.Absorb(Said(ChatRole.Tool, "t1", new FunctionResultContent("c1", "润色已写回")));

        Assert.Equal("润色已写回", salvage.Result("c1")?.Result);
        Assert.Null(salvage.Result("c2"));
    }

    private static AgentResponseUpdate Said(ChatRole role, string messageId, AIContent content)
    {
        return new AgentResponseUpdate(role, [content]) { MessageId = messageId };
    }
}
