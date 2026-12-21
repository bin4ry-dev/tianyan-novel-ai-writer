using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public partial class ConversationStreamingTests
{
    [Fact]
    public async Task NarrationBeforeAToolCallNeverAppearsAsAnAnswerBubbleAndThenVanishes()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<string> moves = [];

        viewModel.Messages.CollectionChanged += (_, change) => Moved(change, moves);

        runner.Script.Add(new GenerationUpdate.Reasoning("先定位这本书") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(35));
        runner.Script.Add(new GenerationUpdate.Text("书对上了，我直接把原文抓下来分析。") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "抓原文"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "抓好了"));
        runner.Script.Add(new GenerationUpdate.Reasoning("原文到手") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Thought(4));
        runner.Script.Add(new GenerationUpdate.Text("已经拆好了") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        string live = string.Empty;

        runner.Tick = index =>
        {
            if (index == 2)
            {
                live = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Reasoning).Live;
            }
        };

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal("书对上了，我直接把原文抓下来分析。", live);
        Assert.DoesNotContain(moves, move => move.StartsWith("-Assistant", System.StringComparison.Ordinal));
        Assert.Equal(["+Assistant:已经拆好了"], moves.Where(move => move.Contains("Assistant")).ToList());

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(string.Empty, panel.Live);
        Assert.Equal(
            [ChatStepKind.Note, ChatStepKind.Note, ChatStepKind.Tool, ChatStepKind.Note],
            panel.Steps.Select(step => step.Kind));
        Assert.True(panel.Steps[1].Plain, "工具前那句旁白应当落在面板里，当旁白显示");
        Assert.Equal("书对上了，我直接把原文抓下来分析。", panel.Steps[1].Body);
        Assert.Equal("已经拆好了", viewModel.Messages[^1].Body);

        ConversationViewModel reopened = Reopened(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            viewModel.Messages.Select(bubble => bubble.Kind),
            reopened.Messages.Select(bubble => bubble.Kind));

        ChatBubble restored = reopened.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(
            panel.Steps.Select(step => (step.Kind, step.Plain)),
            restored.Steps.Select(step => (step.Kind, step.Plain)));
        Assert.Equal("已经拆好了", reopened.Messages[^1].Body);
    }

    [Fact]
    public async Task AStrayBlankThoughtInsideTheAnswerNoLongerSplitsTheSentence()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Reasoning("核对链接与书名") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(186));
        runner.Script.Add(new GenerationUpdate.Text("链接") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Reasoning("\n") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Text("定位到《恐怖复苏》") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryReasoned(186), panel.Header);
        Assert.Equal("核对链接与书名", Assert.Single(panel.Steps).Body.Trim());

        ChatBubble answer = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("链接定位到《恐怖复苏》", answer.Body);
    }

    [Fact]
    public async Task ThinkingThatResumesInsideTheSameMessageJoinsTheSameRound()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Reasoning("先想") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(2));
        runner.Script.Add(new GenerationUpdate.Text("答一半") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Reasoning("又想了想") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Text("答完") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryReasoned(3), panel.Header);
        Assert.Equal("先想又想了想", Assert.Single(panel.Steps).Body);
        Assert.Equal("答一半答完", viewModel.Messages[^1].Body);
    }

    [Fact]
    public async Task AStrayBlankThoughtIsNotMistakenForThinkingAndLeaksNothingIntoThePanel()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Text("第一句") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Reasoning("\n") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Text("第二句") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "说两句";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));
        Assert.Equal("第一句第二句", viewModel.Messages[^1].Body);

        ChatBubble panel = viewModel.Messages[1];

        Assert.False(panel.HadThinking);
        Assert.True(panel.WithheldThinking);
        Assert.Equal(ChatText.NoticeThoughtWithheld, Assert.Single(panel.Steps).Body);
    }

    [Fact]
    public async Task NarrationFromAModelThatNeverThinksStaysPutInsteadOfTurningIntoAPanel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<string> moves = [];

        viewModel.Messages.CollectionChanged += (_, change) => Moved(change, moves);

        runner.Script.Add(new GenerationUpdate.Text("我来查一下目录。") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "目录"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "查好了"));
        runner.Script.Add(new GenerationUpdate.Text("查完了") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "查这本书的目录";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.DoesNotContain(moves, move => move.StartsWith("-Assistant", System.StringComparison.Ordinal));

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Assistant, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble narration = viewModel.Messages[1];

        Assert.Equal("我来查一下目录。", narration.Body);
        Assert.False(narration.IsBusy);
        Assert.True(narration.ShowsName);

        ChatBubble panel = viewModel.Messages[2];

        Assert.Contains(panel.Steps, step => step.Kind == ChatStepKind.Tool);
        Assert.DoesNotContain(panel.Steps, step => step.Plain);

        Assert.Equal("查完了", viewModel.Messages[^1].Body);
        Assert.False(viewModel.Messages[^1].ShowsName);

        ConversationViewModel reopened = Reopened(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            viewModel.Messages.Select(bubble => bubble.Kind),
            reopened.Messages.Select(bubble => bubble.Kind));
        Assert.Equal("我来查一下目录。", reopened.Messages[1].Body);
        Assert.Equal("查完了", reopened.Messages[^1].Body);
    }

    [Fact]
    public async Task WorkAfterACardStartsItsOwnPanelInsteadOfReachingBackAboveTheCard()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<string> moves = [];

        viewModel.Messages.CollectionChanged += (_, change) => Moved(change, moves);

        runner.Script.Add(new GenerationUpdate.Reasoning("先拆") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(2));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.AnalysisKey, "拆书"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "拆好了"));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.AnalysisKey,
            [new AgentEntryRef(WorkDomains.AnalysisKey, "Analysis-0001", "拆书记录")]));
        runner.Script.Add(new GenerationUpdate.Reasoning("再查一处") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Text("我再核对一下目录。") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Tool("call-2", GenerationTools.List, "目录"));
        runner.Script.Add(new GenerationUpdate.Tool("call-2", string.Empty, "核对过了"));
        runner.Script.Add(new GenerationUpdate.Text("都拆好了") { MessageId = "m3" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                ChatBubbleKind.User,
                ChatBubbleKind.Reasoning,
                ChatBubbleKind.Domain,
                ChatBubbleKind.Reasoning,
                ChatBubbleKind.Assistant
            ],
            viewModel.Messages.Select(bubble => bubble.Kind));
        Assert.DoesNotContain(moves, move => move.StartsWith("-Assistant", System.StringComparison.Ordinal));

        ChatBubble after = viewModel.Messages[3];

        Assert.Contains(after.Steps, step => step.Plain && step.Body == "我再核对一下目录。");
        Assert.Contains(after.Steps, step => step.Kind == ChatStepKind.Tool);
        Assert.DoesNotContain(viewModel.Messages[1].Steps, step => step.Plain);
        Assert.Equal("都拆好了", viewModel.Messages[^1].Body);
        Assert.False(viewModel.Messages[^1].ShowsName);

        ConversationViewModel reopened = Reopened(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            viewModel.Messages.Select(bubble => bubble.Kind),
            reopened.Messages.Select(bubble => bubble.Kind));
    }

    [Fact]
    public async Task AnAnswerRightAfterACardLeavesNoEmptyPanelBehind()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Reasoning("先拆") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(2));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.AnalysisKey, "拆书"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "拆好了"));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.AnalysisKey,
            [new AgentEntryRef(WorkDomains.AnalysisKey, "Analysis-0001", "拆书记录")]));
        runner.Script.Add(new GenerationUpdate.Text("都拆好了") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Domain, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));
        Assert.Equal("都拆好了", viewModel.Messages[^1].Body);
        Assert.False(viewModel.Messages[^1].ShowsName);
    }

    private static ConversationViewModel Reopened(WorksFixture fixture, WorkItem work)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, new ScriptedRunner(), out _, out _);
    }

    private static void Moved(NotifyCollectionChangedEventArgs change, List<string> moves)
    {
        foreach (ChatBubble added in change.NewItems?.OfType<ChatBubble>() ?? [])
        {
            moves.Add(string.Concat("+", added.Kind.ToString(), ":", added.Body));
        }

        foreach (ChatBubble removed in change.OldItems?.OfType<ChatBubble>() ?? [])
        {
            moves.Add(string.Concat("-", removed.Kind.ToString(), ":", removed.Body));
        }
    }
}
