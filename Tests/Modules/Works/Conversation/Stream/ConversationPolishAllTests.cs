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

public class ConversationPolishAllTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheProseCardCarriesPolishAllInItsHeaderAndTheOtherCardsDoNot()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "林昭")]));

        viewModel.Draft = "写两章，再铺一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);
        ChatBubble character = Carded(viewModel, WorkDomains.CharacterKey);

        Assert.True(prose.HasBatch);
        Assert.Equal(WorksText.ActionPolishEveryChapter, prose.BatchLabel);
        Assert.False(character.HasBatch);
        Assert.Equal(string.Empty, character.BatchLabel);
    }

    [Fact]
    public async Task TurningDownTheDialogSendsNothingAndLeavesTheModeAlone()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out RecordingConfirm confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        viewModel.Draft = "写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int before = runner.Requests.Count;

        confirm.Answer = false;

        await prose.BatchCommand.ExecuteAsync(null);

        ConfirmRequestAsserted(confirm, chapters: 2);

        Assert.Equal(before, runner.Requests.Count);
        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);
    }

    [Fact]
    public async Task TakingTheDialogSwitchesToPlanModeAndSendsOneRunCarryingEveryChapterOnTheCard()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out RecordingConfirm confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章"), ("Chapter-0003", "第三章")));

        viewModel.Draft = "写三章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int before = runner.Requests.Count;
        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章"), Pending("第二章"), Pending("第三章")));

        await prose.BatchCommand.ExecuteAsync(null);

        ConfirmRequestAsserted(confirm, chapters: 3);

        GenerationRequest polished = Assert.Single(runner.Requests.Skip(before));

        Assert.Equal(WorkDomains.PolishKey, polished.TargetKey);
        Assert.Equal(["Chapter-0001", "Chapter-0002", "Chapter-0003"], polished.EntryIds);
        Assert.Equal(GenerationModes.Plan, polished.ModeKey);
        Assert.Equal(work.Id, polished.WorkId);
        Assert.Equal(string.Empty, Assert.IsType<GenerationTurn.Message>(polished.Turn).Body);

        Assert.DoesNotContain(
            viewModel.Messages.Skip(bubbles),
            bubble => bubble.Kind == ChatBubbleKind.User);
    }

    [Fact]
    public async Task TheRunShowsUpAsOneChecklistWithARowPerChapter()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        viewModel.Draft = "写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章"), Pending("第二章")));
        runner.Script.Add(Plan(Done("第一章"), Running("第二章")));
        runner.Script.Add(Plan(Done("第一章"), Done("第二章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.True(card.HasTodos);
        Assert.Equal(["第一章", "第二章"], card.Todos.Select(todo => todo.Title));
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
        Assert.Equal(WorksPlanText.SummaryPlanFinished(2), card.Header);
    }

    [Fact]
    public async Task AFinishedPlanDropsTheModeBackToStepOnItsOwn()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("第一章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);
    }

    [Fact]
    public async Task APlanTheAuthorDrivesByHandAlsoDropsBackToStepOnceItIsDone()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Mode = viewModel.Modes.Single(mode => mode.Key == GenerationModes.Plan);

        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        viewModel.Draft = "角色三个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);
    }

    [Fact]
    public async Task APlanThatHaltedKeepsThePlanModeSoCarryingOnStaysPossible()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Mode = viewModel.Modes.Single(mode => mode.Key == GenerationModes.Plan);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 0/2")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        viewModel.Draft = "角色三个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(GenerationModes.Plan, viewModel.Mode?.Key);
    }

    [Fact]
    public async Task CarryingOnAfterAStopGoesBackToThePolishRunWithTheSameChapters()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        viewModel.Draft = "写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("第一章"), Running("第二章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        int before = runner.Requests.Count;

        await viewModel.ActCommand.ExecuteAsync(card);

        GenerationRequest resumed = runner.Requests[before];

        Assert.IsType<GenerationTurn.Resume>(resumed.Turn);
        Assert.Equal(WorkDomains.PolishKey, resumed.TargetKey);
        Assert.Equal(["Chapter-0001", "Chapter-0002"], resumed.EntryIds);
        Assert.Equal(GenerationModes.Plan, resumed.ModeKey);
    }

    [Fact]
    public async Task CarryingOnFinishesTheSameChecklistInsteadOfGrowingASecondCopy()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章"), ("Chapter-0003", "第三章")));

        viewModel.Draft = "写三章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("第一章"), Running("第二章"), Pending("第三章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第二章"), Pending("第三章")));
        runner.Script.Add(Plan(Done("第二章"), Running("第三章")));
        runner.Script.Add(Plan(Done("第二章"), Done("第三章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await viewModel.ActCommand.ExecuteAsync(card);

        Assert.Same(card, Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress));
        Assert.Equal(["第一章", "第二章", "第三章"], card.Todos.Select(todo => todo.Title));
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
        Assert.Equal(WorksPlanText.SummaryPlanFinished(3), card.Header);
        Assert.Equal(string.Empty, card.Action);
        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);
    }

    [Fact]
    public async Task WhenTheCheckpointIsGoneTheRestartedRunOverwritesTheChecklistRatherThanDoublingIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章"), ("Chapter-0003", "第三章")));

        viewModel.Draft = "写三章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("第一章"), Running("第二章"), Pending("第三章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章"), Pending("第二章"), Pending("第三章")));
        runner.Script.Add(Plan(Done("第一章"), Done("第二章"), Done("第三章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await viewModel.ActCommand.ExecuteAsync(card);

        Assert.Equal(["第一章", "第二章", "第三章"], card.Todos.Select(todo => todo.Title));
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
    }

    [Fact]
    public async Task PolishAllOnAnotherCardWhileARunIsGoingNeitherAsksNorFlipsTheMode()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out RecordingConfirm confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Text("在想"));
        runner.Blocks = true;

        viewModel.Draft = "再说点别的";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (!viewModel.IsRunning)
        {
            await Task.Delay(1, Token);
        }

        await prose.BatchCommand.ExecuteAsync(null);

        Assert.Empty(confirm.Asked);
        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);

        runner.Blocks = false;

        await sending;
    }

    [Fact]
    public async Task TheChaptersToCarryOnWithSurviveReopeningTheApp()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner, out _);

        await first.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        first.Draft = "写两章";

        await first.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(first, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("第一章"), Running("第二章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        int before = second.Requests.Count;

        await reopened.ActCommand.ExecuteAsync(card);

        GenerationRequest resumed = second.Requests[before];

        Assert.Equal(WorkDomains.PolishKey, resumed.TargetKey);
        Assert.Equal(["Chapter-0001", "Chapter-0002"], resumed.EntryIds);
    }

    [Fact]
    public async Task PolishingOneChapterStillSendsThatChapterAloneAndSaysSoWithoutADialog()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out RecordingConfirm confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        viewModel.Draft = "写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int before = runner.Requests.Count;

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.PolishKey,
            [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0002", "第二章")]));

        await prose.Entries[1].ActCommand.ExecuteAsync(null);

        GenerationRequest polished = Assert.Single(runner.Requests.Skip(before));

        Assert.Equal(WorkDomains.PolishKey, polished.TargetKey);
        Assert.Equal("Chapter-0002", Assert.Single(polished.EntryIds));
        Assert.Empty(confirm.Asked);
    }

    [Fact]
    public async Task PolishingOneChapterOpensTheThinkingPanelAboveTheChecklistAndCarriesThePolishThinking()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Progress(1, 1, "第一章"));
        runner.Script.Add(Plan(Running("第一章")));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "先把长句断开，"));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "再把重复的词换掉"));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.PolishKey,
            [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0001", "第一章")]));
        runner.Script.Add(Plan(Done("第一章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.Entries[0].ActCommand.ExecuteAsync(null);

        ChatBubble[] added = [.. viewModel.Messages.Skip(bubbles)];

        ChatBubble panel = Assert.Single(added, bubble => bubble.Kind == ChatBubbleKind.Reasoning);
        ChatBubble card = Assert.Single(
            added,
            bubble => bubble.Kind == ChatBubbleKind.Domain
                && bubble.Entries.Any(entry => entry.DomainKey == WorkDomains.PolishKey));

        Assert.DoesNotContain(added, bubble => bubble.Kind == ChatBubbleKind.Progress);
        Assert.True(Array.IndexOf(added, panel) < Array.IndexOf(added, card));

        Assert.True(panel.HadThinking);
        Assert.Equal("先把长句断开，再把重复的词换掉", Thinking(panel));

        Assert.Equal(GenerationModes.Step, viewModel.Mode?.Key);
        Assert.Null(viewModel.PlanBar.Card);
    }

    [Fact]
    public async Task PolishingEveryChapterOpensTheSamePanelAndFoldsEveryChaptersThinkingIntoIt()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章"), ("Chapter-0002", "第二章")));

        viewModel.Draft = "写两章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章"), Pending("第二章")));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "第一章收一收；"));
        runner.Script.Add(Plan(Done("第一章"), Running("第二章")));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "第二章把对白提亮"));
        runner.Script.Add(Plan(Done("第一章"), Done("第二章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble[] added = [.. viewModel.Messages.Skip(bubbles)];

        ChatBubble panel = Assert.Single(added, bubble => bubble.Kind == ChatBubbleKind.Reasoning);
        ChatBubble checklist = Assert.Single(added, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.True(Array.IndexOf(added, panel) < Array.IndexOf(added, checklist));
        Assert.Equal("第一章收一收；第二章把对白提亮", Thinking(panel));
        Assert.Equal(["第一章", "第二章"], checklist.Todos.Select(todo => todo.Title));
    }

    [Fact]
    public async Task APolishRunThatNeverThinksLeavesNoEmptyPanelBehind()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章")));
        runner.Script.Add(Plan(Done("第一章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.Entries[0].ActCommand.ExecuteAsync(null);

        Assert.DoesNotContain(
            viewModel.Messages.Skip(bubbles),
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);
    }

    [Fact]
    public async Task PolishingEveryChapterStillLaysTheChecklistOutEvenWhenTheWorkHasOneChapter()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章")));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "一章也照清单跑"));
        runner.Script.Add(Plan(Done("第一章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.BatchCommand.ExecuteAsync(null);

        ChatBubble[] added = [.. viewModel.Messages.Skip(bubbles)];

        ChatBubble panel = Assert.Single(added, bubble => bubble.Kind == ChatBubbleKind.Reasoning);
        ChatBubble checklist = Assert.Single(added, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.True(Array.IndexOf(added, panel) < Array.IndexOf(added, checklist));
        Assert.Equal(["第一章"], checklist.Todos.Select(todo => todo.Title));
        Assert.Equal("一章也照清单跑", Thinking(panel));
    }

    [Fact]
    public async Task ThePolishThinkingReadsTheSameAfterReopeningAsItDidLive()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ScriptedRunner runner = new() { Clock = fixture.Clock, Step = TimeSpan.FromSeconds(2) };

        ConversationViewModel viewModel = Create(fixture, runner, new RecordingConfirm(), new RecordingNotifier());

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "先把长句断开，"));
        runner.Script.Add(new GenerationUpdate.Working(WorkDomains.PolishKey, string.Empty, "再把重复的词换掉"));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.PolishKey,
            [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0001", "第一章")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.Entries[0].ActCommand.ExecuteAsync(null);

        ChatBubble live = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(ChatText.SummaryReasoned(2), live.Header);
        Assert.Equal("先把长句断开，再把重复的词换掉", Thinking(live));

        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        ConversationViewModel reopened = Create(fixture, new ScriptedRunner(), new RecordingConfirm(), new RecordingNotifier());

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.Equal(live.Header, restored.Header);
        Assert.Equal(Thinking(live), Thinking(restored));
        Assert.True(restored.HadThinking);

        ChatBubble[] order = [.. reopened.Messages];

        Assert.True(
            Array.IndexOf(order, restored)
            < Array.FindIndex(order, bubble => bubble.Kind == ChatBubbleKind.Domain
                && bubble.Entries.Any(entry => entry.DomainKey == WorkDomains.PolishKey)));
    }

    [Fact]
    public async Task PolishingOneChapterRaisesNoBatchToastBecauseTheIssueAlreadyShowsInline()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingRunner runner = new();
        RecordingNotifier notifier = new();

        ConversationViewModel viewModel = Create(fixture, runner, new RecordingConfirm(), notifier);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Prose(("Chapter-0001", "第一章")));

        viewModel.Draft = "写一章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble prose = Carded(viewModel, WorkDomains.ManuscriptKey);

        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("第一章")));
        runner.Script.Add(new GenerationUpdate.Progress(1, 1, "第一章"));
        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.PolishKey,
            WorkLedgerRules.Issue(WorkLedgerRules.PolishDropped, "林昭")));
        runner.Script.Add(Plan(Done("第一章")));
        runner.Script.Add(new GenerationUpdate.Completion(false, string.Empty));

        await prose.Entries[0].ActCommand.ExecuteAsync(null);

        Assert.Contains(viewModel.Messages.Skip(bubbles), bubble => bubble.Kind == ChatBubbleKind.Issue);
        Assert.Empty(notifier.Shown);
    }

    private static string Thinking(ChatBubble panel)
    {
        if (panel.Steps.Count == 0)
        {
            return panel.Body;
        }

        return string.Concat(
            panel.Steps.Where(step => step.Kind == ChatStepKind.Note).Select(step => step.Text));
    }

    private static void ConfirmRequestAsserted(RecordingConfirm confirm, int chapters)
    {
        global::TY.Framework.UI.Dialogs.ConfirmRequest asked = Assert.Single(confirm.Asked);

        Assert.Equal(WorksText.ActionPolishEveryChapter, asked.Title);
        Assert.Equal(WorksText.MessagePolishEveryChapter(chapters), asked.Message);
        Assert.Equal(WorksText.MenuPolishEveryChapter, asked.ConfirmText);
    }

    private static ChatBubble Carded(ConversationViewModel viewModel, string domainKey)
    {
        return Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Domain
                && bubble.Entries.Any(entry => entry.DomainKey == domainKey));
    }

    private static GenerationUpdate.Domain Prose(params (string EntryId, string Title)[] chapters)
    {
        return new GenerationUpdate.Domain(
            WorkDomains.ManuscriptKey,
            [.. chapters.Select(chapter =>
                new AgentEntryRef(WorkDomains.ManuscriptKey, chapter.EntryId, chapter.Title))]);
    }

    private static GenerationUpdate.Plan Plan(params AgentPlanLine[] lines)
    {
        return new GenerationUpdate.Plan(lines);
    }

    private static AgentPlanLine Pending(string label)
    {
        return new AgentPlanLine(WorkDomains.PolishKey, label, AgentPlanLineState.Pending);
    }

    private static AgentPlanLine Running(string label)
    {
        return new AgentPlanLine(WorkDomains.PolishKey, label, AgentPlanLineState.Running);
    }

    private static AgentPlanLine Done(string label)
    {
        return new AgentPlanLine(WorkDomains.PolishKey, label, AgentPlanLineState.Done);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Reopen(
        WorksFixture fixture,
        WorkItem work,
        out RecordingRunner runner)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, out runner, out _);
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        out RecordingConfirm confirm)
    {
        runner = new RecordingRunner();
        confirm = new RecordingConfirm();

        return Create(fixture, runner, confirm, new RecordingNotifier());
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        IGenerationRunner runner,
        RecordingConfirm confirm,
        RecordingNotifier notifier)
    {
        return new ConversationViewModel(
            fixture.Scope,
            fixture.Sessions,
            fixture.Library,
            fixture.Builder,
            fixture.Removals,
            fixture.Deletion,
            runner,
            new RecordingModelChoices(),
            new ConversationCards(fixture.Navigator, fixture.Storage, fixture.Manuscript),
            fixture.Handoff(),
            new RecordingInput(),
            confirm,
            new RecordingBusyRegistry(),
            notifier,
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
