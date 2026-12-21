using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationPlanAuditTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnEarlierPlanCardStillShowsItsHeaderAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        await first.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        first.Draft = "角色三个、地点两个";

        await first.SendCommand.ExecuteAsync(null);

        runner.Script.Clear();
        runner.Script.Add(Plan(Done("大纲"), Done("分卷 1/1")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        first.Draft = "再出大纲和分卷";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble[] cards = [.. reopened.Messages.Where(bubble => bubble.Kind == ChatBubbleKind.Progress)];

        Assert.Equal(2, cards.Length);
        Assert.All(cards, card => Assert.True(card.HasTodos));
        Assert.All(cards, card => Assert.Equal(WorksPlanText.SummaryPlanFinished(2), card.Header));
    }

    [Fact]
    public async Task ThePlanButtonFollowsTheLatestPlanEvenAfterTheNextMessage()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "角色三个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.True(viewModel.PlanBar.HasPlan);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Text("好的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "谢谢";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.True(viewModel.PlanBar.HasPlan);
        Assert.NotNull(viewModel.PlanBar.Card);
        Assert.Equal(WorksPlanText.SummaryPlanCount(2, 2), viewModel.PlanBar.Count);
        Assert.Equal(ConversationPlanTone.Done, viewModel.PlanBar.Tone);
    }

    [Fact]
    public async Task CarryingOnThroughANewApprovalStillLandsOnTheSameCard()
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
        runner.Script.Add(new GenerationUpdate.Approval("call-plan-2", "Compose", "地点 → 大纲"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.ActCommand.ExecuteAsync(card);

        ChatBubble asking = viewModel.Messages.Last(bubble => bubble.Kind == ChatBubbleKind.Approval);

        runner.Script.Clear();
        runner.Script.Add(Plan(Running("地点 1/2"), Pending("大纲")));
        runner.Script.Add(Plan(Done("地点 2/2"), Done("大纲")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await asking.ApproveCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);
        Assert.Equal(3, card.Todos.Count);
        Assert.All(card.Todos, todo => Assert.Equal(AgentPlanLineState.Done, todo.State));
        Assert.Equal(WorksPlanText.SummaryPlanFinished(3), card.Header);
        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task ATurnThatDiesMidStepLeavesNoSpinnerBehind()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 1/2"), Pending("大纲")));
        runner.Fails = true;

        viewModel.Draft = "角色三个、地点两个、再出大纲";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.DoesNotContain(card.Todos, todo => todo.State == AgentPlanLineState.Running);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.DoesNotContain(restored.Todos, todo => todo.State == AgentPlanLineState.Running);
    }

    [Fact]
    public async Task APlanThatEndedWithASkippedStepStillReadsAsFinished()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Skipped("地点")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "角色三个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksPlanText.SummaryPlanShort(1, 1), card.Header);
        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task TheStoppedRowDoesNotRepeatWhatTheTitleAlreadySays()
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

        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), card.Header);
        Assert.Equal(AgentPlanLineState.Stopped, card.Todos[1].State);
        Assert.Equal("地点 1/2", card.Todos[1].Title);
    }

    [Fact]
    public async Task APlanThatStopsOnAFaultStillOffersToCarryOnEvenAfterReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 0/2"), Pending("大纲")));
        runner.Script.Add(Plan(Done("角色 3/3"), Stopped("地点 1/2", "中转断开了"), Dropped("大纲")));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "角色三个、地点两个、再出大纲";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(AgentPlanLineState.Stopped, card.Todos[1].State);
        Assert.Equal("中转断开了", card.Todos[1].Detail);
        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), card.Header);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.MenuResumeHere, restored.Action);
    }

    [Fact]
    public async Task StoppingWhileABatchLandsStillShowsThatBatchAndTheStepItReached()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(Plan(Done("角色 3/3"), Running("地点 1/3"), Pending("大纲")));
        runner.Blocks = true;
        runner.Trailing.Add(new GenerationUpdate.Domain(
            WorkDomains.PlaceKey,
            [new AgentEntryRef(WorkDomains.PlaceKey, "Place-0002", "雾港")]));
        runner.Trailing.Add(Plan(Done("角色 3/3"), Stopped("地点 2/3", string.Empty), Dropped("大纲")));
        runner.Trailing.Add(new GenerationUpdate.Completion(true, string.Empty));

        viewModel.Draft = "角色三个、地点三个、再出大纲";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (viewModel.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble card = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        await viewModel.ActCommand.ExecuteAsync(card);

        await sending;

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);
        Assert.Equal("地点 2/3", card.Todos[1].Title);
        Assert.Equal(AgentPlanLineState.Stopped, card.Todos[1].State);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
    }

    [Fact]
    public void TheStepNumberComesFromTheRowsSoABlockedFirstStepReadsAsStepOne()
    {
        ChatBubble blocked = Card(AgentPlanLineState.Stopped, AgentPlanLineState.Skipped);

        Assert.Equal(1, ConversationPlan.Ordinal(blocked));
        Assert.Equal(WorksPlanText.SummaryPlanHalted(1, 2), ConversationPlan.Header(blocked));
        Assert.Equal(ConversationPlanTone.Halted, ConversationPlan.Tone(blocked));

        ChatBubble between = Card(AgentPlanLineState.Done, AgentPlanLineState.Pending, AgentPlanLineState.Pending);

        Assert.Equal(2, ConversationPlan.Ordinal(between));
        Assert.Equal(WorksPlanText.SummaryPlanProgress(2, 3), ConversationPlan.Header(between));

        ChatBubble finished = Card(AgentPlanLineState.Done, AgentPlanLineState.Partial);

        Assert.Equal(2, ConversationPlan.Ordinal(finished));
        Assert.Equal(WorksPlanText.SummaryPlanShort(1, 1), ConversationPlan.Header(finished));
        Assert.Equal(ConversationPlanTone.Short, ConversationPlan.Tone(finished));
    }

    [Fact]
    public async Task ANewMessageRetiresTheOldCarryOnButtonInsteadOfLeavingItLive()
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

        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Text("聊点别的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "先不做了，聊点别的";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task ARecordLeftMidStepByAHardKillComesBackStoppedNotSpinning()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "角色三个、地点两个、再出大纲" },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Progress,
                    Completed = 2,
                    Total = 3,
                    Unit = GenerationProgressUnit.Step.ToString(),
                    Lines =
                    [
                        new ConversationNoteLine { DomainKey = WorkDomains.CharacterKey, Title = "角色 3/3", State = "Done" },
                        new ConversationNoteLine { DomainKey = WorkDomains.PlaceKey, Title = "地点 1/2", State = "Running" },
                        new ConversationNoteLine { DomainKey = WorkDomains.OutlineKey, Title = "大纲", State = "Pending" }
                    ]
                }
            ]
        };

        Assert.True(await fixture.Sessions.SaveTranscriptAsync(work.Id, row.Id, record, token: Token));

        fixture.Sessions.Forget();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(
            [AgentPlanLineState.Done, AgentPlanLineState.Stopped, AgentPlanLineState.Skipped],
            card.Todos.Select(todo => todo.State));
        Assert.Equal(WorksPlanText.SummaryPlanHalted(2, 3), card.Header);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
        Assert.True(card.IsExpanded);
    }

    [Fact]
    public async Task AnOlderTranscriptWithoutRowsStillShowsTheOldStepHeader()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "角色三个" },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Progress,
                    Completed = 1,
                    Total = 1,
                    Label = "角色 3/3",
                    Unit = GenerationProgressUnit.Step.ToString()
                }
            ]
        };

        Assert.True(await fixture.Sessions.SaveTranscriptAsync(work.Id, row.Id, record, token: Token));

        fixture.Sessions.Forget();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.False(card.HasTodos);
        Assert.Equal(WorksPlanText.SummaryPlanStep(1, 1, "角色 3/3"), card.Header);
        Assert.False(viewModel.PlanBar.HasPlan);
    }

    [Fact]
    public async Task ThePlanCardSurvivesAHopIntoADomainConversationAndBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        runner.Script.Add(Plan(Done("角色 3/3"), Done("地点 2/2")));
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "沈砚")]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "角色三个、地点两个";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);
        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);

        runner.Script.Clear();

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "角色三个、地点两个") { Id = "u1" },
            new GenerationMessage(GenerationRoles.Assistant, "排好了") { Id = "a1" },
            new GenerationMessage(GenerationRoles.User, "另一句只有会话记得") { Id = "u2" },
            new GenerationMessage(GenerationRoles.Assistant, "只有会话记得的答") { Id = "a2" }
        ];

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(
            new WorkDomainNode(work.Id, WorkDomains.Find(WorkDomains.CharacterKey)!, []));

        Assert.True(viewModel.IsDomainConversation);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(new WorkSessionNode(
            work.Id,
            fixture.Sessions.Rows(work.Id).First(row => row.Id == sessionKey)));

        Assert.False(viewModel.IsDomainConversation);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Progress);
        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Domain);
    }

    [Fact]
    public void ARecordHoldingAPlanCardOutranksTheModelsHistoryWhenItTrails()
    {
        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "角色三个" },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Progress,
                    Completed = 1,
                    Total = 1,
                    Unit = GenerationProgressUnit.Step.ToString(),
                    Lines =
                    [
                        new ConversationNoteLine
                        {
                            DomainKey = WorkDomains.CharacterKey,
                            Title = "角色 3/3",
                            State = "Done"
                        }
                    ]
                },
                new ConversationNote { Kind = ConversationNoteKinds.Assistant, Id = "a1", Body = "出好了" }
            ]
        };

        ConversationVerdict verdict = ConversationPriority.Judge(
            new ConversationSnapshot(record, ConversationFormat.Current),
            new GenerationHistory(
                true,
                [
                    new GenerationMessage(GenerationRoles.User, "角色三个") { Id = "u1" },
                    new GenerationMessage(GenerationRoles.Assistant, "出好了") { Id = "a1" },
                    new GenerationMessage(GenerationRoles.User, "后面还问了一句") { Id = "u2" },
                    new GenerationMessage(GenerationRoles.Assistant, "后面的答") { Id = "a2" }
                ]));

        Assert.Equal(ConversationSource.Transcript, verdict.Source);
        Assert.Equal(WorksText.NoticeTranscriptCarries, verdict.Notice);
    }

    [Fact]
    public void ARecordWithNothingTheHistoryCannotHoldStillGivesWay()
    {
        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "第一问" },
                new ConversationNote { Kind = ConversationNoteKinds.Assistant, Id = "a1", Body = "第一答" }
            ]
        };

        ConversationVerdict verdict = ConversationPriority.Judge(
            new ConversationSnapshot(record, ConversationFormat.Current),
            new GenerationHistory(
                true,
                [
                    new GenerationMessage(GenerationRoles.User, "第一问") { Id = "u1" },
                    new GenerationMessage(GenerationRoles.Assistant, "第一答") { Id = "a1" },
                    new GenerationMessage(GenerationRoles.User, "第二问") { Id = "u2" }
                ]));

        Assert.Equal(ConversationSource.History, verdict.Source);
        Assert.Equal(WorksText.NoticeTranscriptBehind, verdict.Notice);
    }

    private static ChatBubble Card(params AgentPlanLineState[] states)
    {
        ChatBubble card = new(ChatBubbleKind.Progress, new FixedClock());

        card.Retodo(states.Select((state, index) => new ChatTodo("Domain" + index, "步骤 " + index, state)));

        return card;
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

    private static AgentPlanLine Skipped(string label)
    {
        return new AgentPlanLine(WorkDomains.PlaceKey, label, AgentPlanLineState.Skipped);
    }

    private static AgentPlanLine Stopped(string label, string detail)
    {
        return new AgentPlanLine(WorkDomains.PlaceKey, label, AgentPlanLineState.Stopped) { Detail = detail };
    }

    private static AgentPlanLine Dropped(string label)
    {
        return new AgentPlanLine(WorkDomains.OutlineKey, label, AgentPlanLineState.Skipped);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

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
