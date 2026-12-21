using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Icons;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationWithheldThoughtTests
{
    private const string Divider = " · ";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEndpointThatSwallowsThinkingShowsHowLongTheFirstOutputTookAndWhy()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "列角色"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "三条"));
        runner.Script.Add(new GenerationUpdate.Text("这是结果"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(10));

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryWaited(10) + Divider + ChatText.SummaryActed(1), panel.Header);
        Assert.True(panel.WithheldThinking);
        Assert.False(panel.HadThinking);
        Assert.Equal(2, panel.Steps.Count);

        ChatStep notice = panel.Steps[0];

        Assert.Equal(ChatStepKind.Note, notice.Kind);
        Assert.Equal(ChatText.Thought, notice.Header);
        Assert.Equal(IconKeys.Think, notice.IconKey);
        Assert.Equal(ChatText.NoticeThoughtWithheld, notice.Body);
        Assert.Equal(0, notice.Calls);

        Assert.True(panel.Steps[1].IsCall);
        Assert.Equal(1, panel.Steps[1].Calls);

        Assert.Equal("这是结果", viewModel.Messages[^1].Body);
        Assert.False(viewModel.Messages[^1].ShowsName);
    }

    [Fact]
    public async Task AModelWithNoThinkingTierSaysSoInsteadOfBlamingTheEndpoint()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "列角色"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "三条"));
        runner.Script.Add(new GenerationUpdate.Text("这是结果"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        RecordingModelChoices models = new()
        {
            SupportsThinking = false,
            CanEditThinking = false,
            CanTurnOffThinking = false
        };

        ConversationViewModel viewModel = await SentAsync(fixture, runner, models, TimeSpan.FromSeconds(3));

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryWaited(3) + Divider + ChatText.SummaryActed(1), panel.Header);
        Assert.Equal(ChatText.NoticeThoughtAbsent, panel.Steps[0].Body);
        Assert.Single(panel.Steps, step => step.IsCall);
    }

    [Fact]
    public async Task ASearchOnlyTurnExplainsAboveTheSearchWhyNoReasoningCameBack()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], ["三省六部  https://example.com/song"]));
        runner.Script.Add(new GenerationUpdate.Text("这是结果"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(8));

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryWaited(8) + Divider + ChatText.SummaryActed(1), panel.Header);
        Assert.Equal(ChatText.NoticeThoughtWithheld, panel.Steps[0].Body);
        Assert.Equal(ChatText.Searched, panel.Steps[1].Header);
    }

    [Fact]
    public async Task APlainAnswerGetsAPanelTimedToItsFirstWordNotItsLast()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Text("第一句"));
        runner.Script.Add(new GenerationUpdate.Text("第二句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(4));

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = viewModel.Messages[1];

        Assert.Equal(ChatText.SummaryWaited(4), panel.Header);
        Assert.True(panel.WithheldThinking);
        Assert.False(panel.HadThinking);

        ChatStep notice = Assert.Single(panel.Steps);

        Assert.Equal(ChatText.Thought, notice.Header);
        Assert.Equal(ChatText.NoticeThoughtWithheld, notice.Body);

        ChatBubble answer = viewModel.Messages[^1];

        Assert.Equal("第一句第二句", answer.Body);
        Assert.False(answer.ShowsName);
    }

    [Fact]
    public async Task AnInstantAnswerNeverClaimsAThinkingProcessItDidNotHave()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Text("直接答"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.Zero);

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryNotThought, panel.Header);
        Assert.NotEqual(ChatText.Reasoning, panel.Header);
        Assert.Equal(ChatText.NoticeThoughtWithheld, Assert.Single(panel.Steps).Body);
    }

    [Fact]
    public async Task ATurnThatReallyThoughtKeepsItsOwnSecondsAndGrowsNoNotice()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Reasoning("先想一下"));
        runner.Script.Add(new GenerationUpdate.Thought(4));
        runner.Script.Add(new GenerationUpdate.Text("答案"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(2));

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryReasoned(4), panel.Header);
        Assert.True(panel.HadThinking);
        Assert.False(panel.WithheldThinking);
        Assert.DoesNotContain(panel.Steps, step => step.Body == ChatText.NoticeThoughtWithheld);
    }

    [Fact]
    public async Task TheWaitAndTheReasonSurviveReopeningTheConversation()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "列角色"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "三条"));
        runner.Script.Add(new GenerationUpdate.Text("这是结果"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(10));

        ChatBubble live = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        fixture.Sessions.Forget();

        ConversationSnapshot snapshot = await fixture.Sessions.SnapshotAsync(
            work.Id,
            fixture.Sessions.Rows(work.Id)[0].Id,
            token: Token);

        ConversationNote activity = Assert.Single(
            snapshot.Record.Notes,
            note => note.Kind == ConversationNoteKinds.Activity);

        Assert.Equal(nameof(ConversationThinkingStance.Reasons), activity.Withheld);
        Assert.Equal(10, activity.Waited);
        Assert.False(activity.Thought);
        Assert.DoesNotContain(activity.Steps, step => step.Kind == ConversationStepKinds.Note);

        ConversationViewModel reopened = Reopened(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            viewModel.Messages.Select(bubble => bubble.Kind),
            reopened.Messages.Select(bubble => bubble.Kind));

        ChatBubble restored = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(live.Header, restored.Header);
        Assert.True(restored.WithheldThinking);
        Assert.False(restored.HadThinking);
        Assert.Equal(ChatText.NoticeThoughtWithheld, restored.Steps[0].Body);
        Assert.True(restored.Steps[1].IsCall);
    }

    [Fact]
    public async Task APlainAnswersPanelAndItsSingleNameSurviveReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Text("第一句"));
        runner.Script.Add(new GenerationUpdate.Text("第二句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(4));

        fixture.Sessions.Forget();

        ConversationSnapshot snapshot = await fixture.Sessions.SnapshotAsync(
            work.Id,
            fixture.Sessions.Rows(work.Id)[0].Id,
            token: Token);

        ConversationNote[] notes = [.. snapshot.Record.Notes];

        int activity = Array.FindIndex(notes, note => note.Kind == ConversationNoteKinds.Activity);
        int spoken = Array.FindIndex(notes, note => note.Kind == ConversationNoteKinds.Assistant);

        Assert.True(activity >= 0 && spoken > activity, "面板那条记录要排在回答前面");
        Assert.Equal(4, notes[activity].Waited);
        Assert.False(notes[spoken].ShowsName);

        ConversationViewModel reopened = Reopened(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            reopened.Messages.Select(bubble => bubble.Kind));

        Assert.Equal(viewModel.Messages[1].Header, reopened.Messages[1].Header);
        Assert.Equal(
            ChatText.NoticeThoughtWithheld,
            Assert.Single(reopened.Messages[1].Steps).Body);
        Assert.Equal("第一句第二句", reopened.Messages[^1].Body);
        Assert.False(reopened.Messages[^1].ShowsName);
    }

    [Fact]
    public async Task AConversationReadBackFromHistoryDoesNotInventAWait()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingRunner runner = new();

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "从前问的"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "从前答的"));

        ConversationViewModel viewModel = Create(fixture, runner, Thinking());

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        Assert.Equal(ChatText.SummaryNotThought, viewModel.Messages[1].Header);
        Assert.Equal(
            ChatText.NoticeThoughtWithheld,
            Assert.Single(viewModel.Messages[1].Steps).Body);
        Assert.False(viewModel.Messages[^1].ShowsName);
    }

    [Fact]
    public async Task NarrationBeforeAToolStaysPutAndTheToolPanelStillExplainsItself()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();

        runner.Script.Add(new GenerationUpdate.Text("我来查一下。") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "目录"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "查好了"));
        runner.Script.Add(new GenerationUpdate.Text("查完了") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        ConversationViewModel viewModel = await SentAsync(fixture, runner, Thinking(), TimeSpan.FromSeconds(5));

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Assistant, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        Assert.Equal("我来查一下。", viewModel.Messages[1].Body);

        ChatBubble panel = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.True(panel.WithheldThinking);
        Assert.Equal(ChatText.NoticeThoughtWithheld, panel.Steps[0].Body);
        Assert.Single(panel.Steps, step => step.IsCall);
    }

    [Fact]
    public void TheWaitedHeaderNeverBorrowsTheThinkingWording()
    {
        Assert.NotEqual(ChatText.SummaryWaited(9), ChatText.SummaryReasoned(9));
        Assert.DoesNotContain("思考了", ChatText.SummaryWaited(9), StringComparison.Ordinal);

        Assert.NotEqual(ChatText.Reasoning, ChatText.SummaryWaited(0));
        Assert.Equal(ChatText.SummaryNotThought, ChatText.SummaryWaited(0));
    }

    [Fact]
    public void ASubDomainThoughtUnderAToolIsNotMistakenForASwallowedOne()
    {
        FixedClock clock = new();
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock);

        panel.Steps.Add(new ChatStep(ChatStepKind.Note, header: "正文的思考", body: "先定开场", clock: clock));
        panel.Call("调用了 正文", "第一章", busy: false);

        Assert.False(panel.Unthought);
        Assert.False(panel.Withhold(ChatText.NoticeThoughtWithheld, 5));
        Assert.False(panel.WithheldThinking);
        Assert.DoesNotContain(panel.Steps, step => step.Body == ChatText.NoticeThoughtWithheld);
    }

    [Fact]
    public void NarrationAloneIsNotReasoningSoTheNoticeStillGoesFirst()
    {
        FixedClock clock = new();
        ChatBubble panel = new(ChatBubbleKind.Reasoning, clock);

        panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: "我先查一下") { Plain = true });
        panel.Call("调用了 列出条目", "三条", busy: false);

        Assert.True(panel.Unthought);
        Assert.True(panel.Withhold(ChatText.NoticeThoughtWithheld, 7));
        Assert.Equal(7, panel.WaitedSeconds);
        Assert.Equal(ChatText.NoticeThoughtWithheld, panel.Steps[0].Body);
        Assert.False(panel.Withhold(ChatText.NoticeThoughtWithheld, 9));
        Assert.Equal(7, panel.WaitedSeconds);
    }

    private static RecordingModelChoices Thinking()
    {
        return new RecordingModelChoices { SupportsThinking = true };
    }

    private static async Task<ConversationViewModel> SentAsync(
        WorksFixture fixture,
        ScriptedRunner runner,
        RecordingModelChoices models,
        TimeSpan step)
    {
        runner.Clock = fixture.Clock;
        runner.Step = step;

        ConversationViewModel viewModel = Create(fixture, runner, models);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "问一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        return viewModel;
    }

    private static ConversationViewModel Reopened(WorksFixture fixture, WorkItem work)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, new ScriptedRunner(), Thinking());
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        IGenerationRunner runner,
        RecordingModelChoices models)
    {
        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            runner,
            models,
            new ConversationCards(fixture.Navigator),
            fixture.Handoff(),
            new RecordingInput(),
            new RecordingConfirm(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            new RecordingClipboard(),
            new RecordingDocumentPicker(),
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            fixture.Clock,
            NullLogger<ConversationViewModel>.Instance);
    }
}
