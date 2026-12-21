using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationPlanTodoTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThePlanCardCarriesEveryStepAndTicksThemOffOneByOne()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(Plan(Running("角色 0/3"), Pending("地点 ×2"), Pending("大纲")));
        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 0/2"), Pending("大纲")));
        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2"), Running("大纲")));
        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2"), Done("大纲")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "角色三个、地点两个、再出大纲";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.True(card.HasTodos);
        Assert.Equal(3, card.Todos.Count);
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
        Assert.Equal(["角色 3/3", "地点 2/2", "大纲"], card.Todos.Select(todo => todo.Title));
        Assert.Equal(WorksPlanText.SummaryPlanFinished(3), card.Header);
        Assert.Null(card.Standing);
        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task AStepThatFellShortIsMarkedShortAndTheTitleSaysHowManyFellShort()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(Plan(Done("角色 3/3"), Short("章节 2/3")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "角色三个、章节三章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.SummaryPlanShort(1, 1), card.Header);
        Assert.Equal("章节 2/3", card.Todos[^1].Title);
        Assert.Equal(AgentPlanLineState.Partial, card.Todos[^1].State);
        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task TheWholeChecklistComesBackAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 0/2"), Pending("大纲")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "角色三个、地点两个、再出大纲";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(3, card.Todos.Count);
        Assert.Equal(
            [AgentPlanLineState.Done, AgentPlanLineState.Stopped, AgentPlanLineState.Skipped],
            card.Todos.Select(todo => todo.State));
        Assert.Equal(["角色 3/3", "地点 0/2", "大纲"], card.Todos.Select(todo => todo.Title));
        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), card.Header);
        Assert.Equal("地点 0/2", card.Standing?.Title);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
        Assert.True(reopened.PlanBar.HasPlan);
        Assert.Equal(WorksPlanText.SummaryPlanCount(2, 3), reopened.PlanBar.Count);
    }

    [Fact]
    public async Task StoppingMarksTheRunningStepAndLeavesTheRestUnrun()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 1/2"), Pending("大纲")));
        runner.Blocks = true;

        viewModel.Draft = "角色三个、地点两个、再出大纲";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (viewModel.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble running = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        runner.Blocks = false;

        await viewModel.ActCommand.ExecuteAsync(running);

        await sending;

        Assert.Equal(
            [AgentPlanLineState.Done, AgentPlanLineState.Stopped, AgentPlanLineState.Skipped],
            running.Todos.Select(todo => todo.State));
        Assert.Same(running.Todos[1], running.Standing);
        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), running.Header);
        Assert.Equal(WorksText.MenuResumeHere, running.Action);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(AgentPlanLineState.Stopped, card.Todos[1].State);
        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), card.Header);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
    }

    [Fact]
    public async Task CarryingOnKeepsTheFinishedStepsAndNumbersTheRestStraightOn()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 1/2"), Pending("大纲")));
        runner.Blocks = true;

        viewModel.Draft = "角色三个、地点两个、再出大纲";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (viewModel.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble card = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        runner.Blocks = false;

        await viewModel.ActCommand.ExecuteAsync(card);

        await sending;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("地点 1/2"), Pending("大纲")));
        runner.Script.Add(Plan(Done("地点 2/2"), Done("大纲")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.ActCommand.ExecuteAsync(card);

        Assert.Equal(3, card.Todos.Count);
        Assert.Equal("角色 3/3", card.Todos[0].Title);
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
        Assert.Equal(WorksPlanText.SummaryPlanFinished(3), card.Header);
    }

    private static GenerationUpdate.Plan Plan(params AgentPlanLine[] lines)
    {
        return new GenerationUpdate.Plan(lines);
    }

    private static AgentPlanLine Pending(string label)
    {
        return new AgentPlanLine(WorkDomains.OutlineKey, label, AgentPlanLineState.Pending);
    }

    private static AgentPlanLine Running(string label)
    {
        return new AgentPlanLine(WorkDomains.PlaceKey, label, AgentPlanLineState.Running);
    }

    private static AgentPlanLine Done(string label)
    {
        return new AgentPlanLine(WorkDomains.CharacterKey, label, AgentPlanLineState.Done);
    }

    private static AgentPlanLine Short(string label)
    {
        return new AgentPlanLine(WorkDomains.ChapterKey, label, AgentPlanLineState.Partial);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Reopen(WorksFixture fixture, WorkItem work)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, out _);
    }

    private static ConversationViewModel Create(WorksFixture fixture, out RecordingRunner runner)
    {
        runner = new RecordingRunner();

        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            runner,
            new RecordingModelChoices(),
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
