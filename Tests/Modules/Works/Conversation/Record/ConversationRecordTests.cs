using System;
using System.Collections.Generic;
using System.IO;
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

public class ConversationRecordTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReportedIssueIsStillThereAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        AgentIssue issue = WorkLedgerRules.Issue(WorkLedgerRules.PackageChapterWithoutVolume, "Chapter-0007");

        runner.Script.Add(new GenerationUpdate.Issue(WorkDomains.ChapterKey, issue));
        runner.Script.Add(new GenerationUpdate.Text("写完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "写第七章";

        await first.SendCommand.ExecuteAsync(null);

        Assert.Single(first.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(
            reopened.Messages,
            bubble => bubble.Header == WorksText.StatusIssueError);

        Assert.Equal(WorkLedgerRules.Message(issue), restored.Body);
        Assert.Contains("Chapter-0007", restored.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReceiptsSavedByAnOlderVersionStayQuietWhenTheConversationIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "生成第一章" },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Issue,
                    RuleKey = WorkLedgerRules.EntityAppended,
                    Severity = nameof(AgentIssueSeverity.Notice),
                    State = nameof(AgentIssueState.Open),
                    Arguments = ["残破提灯", "道具", "道具", "Prop-0001"]
                },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Issue,
                    RuleKey = WorkLedgerRules.ReferenceDangling,
                    Severity = nameof(AgentIssueSeverity.Warning),
                    State = nameof(AgentIssueState.Open),
                    Arguments = ["Plot-0009", "剧情"]
                }
            ]
        };

        Assert.True(await fixture.Sessions.SaveTranscriptAsync(work.Id, row.Id, record, token: Token));

        fixture.Sessions.Forget();

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Contains(viewModel.Messages, bubble => bubble.IsUser && bubble.Body == "生成第一章");

        Assert.DoesNotContain(
            viewModel.Messages,
            bubble => bubble.Body.Contains("残破提灯", StringComparison.Ordinal)
                || bubble.Body.Contains("Plot-0009", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AToolRowSaysTheSameThingBeforeAndAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool(
            "call-1",
            WorkLocateTool.ToolName,
            WorksText.PreviewLocateBook("恐怖复苏")));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "恐怖复苏  佛前献花  ch-1"));
        runner.Script.Add(new GenerationUpdate.Text("找到了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "找一下恐怖复苏";

        await first.SendCommand.ExecuteAsync(null);

        ChatStep live = Assert.Single(
            Assert.Single(first.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning).Steps,
            step => step.Kind == ChatStepKind.Tool);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatStep restored = Assert.Single(
            Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Reasoning).Steps,
            step => step.Kind == ChatStepKind.Tool);

        Assert.Equal("恐怖复苏", live.Summary);
        Assert.Equal(live.Header, restored.Header);
        Assert.Equal(live.Summary, restored.Summary);
        Assert.Equal(live.Body, restored.Body);
        Assert.Equal(live.IconKey, restored.IconKey);
    }

    [Fact]
    public async Task TheToolStepsAreStillInTheActivityPanelAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "domainKey"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "角色-0001 沈砚"));
        runner.Script.Add(new GenerationUpdate.Text("列好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "列一下角色";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep called = Assert.Single(panel.Steps, step => step.Kind == ChatStepKind.Tool);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.List)),
            called.Header);
        Assert.Equal("角色-0001 沈砚", called.Body);

        Assert.Equal(
            "列好了",
            Assert.Single(reopened.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant).Body);
    }

    [Fact]
    public async Task ARejectedApprovalStaysRejectedAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval(
            "call-write",
            WorkDomains.CharacterKey,
            WorkArguments.Query));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "生成一个反派";

        await first.SendCommand.ExecuteAsync(null);

        ChatBubble waiting = Assert.Single(
            first.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval);

        Assert.False(waiting.IsAnswered);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await waiting.RejectCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval);

        Assert.True(restored.IsAnswered, "拒绝过的调用重开后不能变回待确认");
        Assert.Equal(ChatText.StatusRejected, restored.Header);
        Assert.Equal("call-write", restored.CallId);
    }

    [Fact]
    public async Task AnUnansweredApprovalCanStillBeAnsweredAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval(
            "call-write",
            WorkDomains.CharacterKey,
            WorkArguments.Query));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "生成一个反派";

        await first.SendCommand.ExecuteAsync(null);

        Assert.False(Assert.Single(
            first.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval).IsAnswered);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner answering);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Approval);

        Assert.False(restored.IsAnswered);
        Assert.True(
            restored.ApproveCommand.CanExecute(null),
            "没答复就关掉程序，重开后那两个按钮不能是一组死按钮");

        answering.Script.Add(new GenerationUpdate.Text("建好了"));
        answering.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await restored.ApproveCommand.ExecuteAsync(null);

        GenerationTurn.Approval answered = Assert.IsType<GenerationTurn.Approval>(
            Assert.Single(answering.Requests).Turn);

        Assert.Equal("call-write", answered.CallId);
        Assert.True(answered.Approved);
        Assert.True(restored.IsAnswered);
        Assert.Equal(ChatText.StatusApproved, restored.Header);
    }

    [Fact]
    public async Task TheDomainResultCardSurvivesWithItsEntriesAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, entry.Id, "叶重霄")])
        {
            Tokens = 1_200
        });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "生成一个角色";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Domain);

        ChatEntry restored = Assert.Single(card.Entries);

        Assert.Equal(entry.Id, restored.EntryId);
        Assert.Equal("叶重霄", restored.Title);

        Assert.Equal(
            ConversationBubbles.Headline(WorkDomains.CharacterKey, 1, 1_200),
            card.Header);
        Assert.Equal(string.Empty, card.Body);
        Assert.Single(card.VisibleEntries);
    }

    [Fact]
    public async Task OneTurnsRepeatedWritesStayOneCardAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        List<WorkIndexEntry> entries = [];

        for (int index = 0; index < 6; index++)
        {
            entries.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                token: Token))!);
        }

        ConversationViewModel opened = Create(fixture, out RecordingRunner runner);

        for (int index = 0; index < entries.Count; index++)
        {
            runner.Script.Add(new GenerationUpdate.Domain(
                WorkDomains.CharacterKey,
                [new AgentEntryRef(WorkDomains.CharacterKey, entries[index].Id, $"角色 {index + 1}")])
            {
                Tokens = 1_000
            });
        }

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await opened.LoadCommand.ExecuteAsync(null);

        opened.Draft = "构建两个角色";

        await opened.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Domain);

        Assert.Equal(6, card.Entries.Count);
        Assert.Equal(
            ConversationBubbles.Headline(WorkDomains.CharacterKey, 6, 6_000),
            card.Header);
        Assert.Equal(string.Empty, card.Body);
        Assert.Equal(2, card.EntryGroupCount);
        Assert.Equal(ChatText.SummaryEntryGroup(1, 2), card.EntryGroupStatus);
        Assert.Equal(5, card.VisibleEntries.Count);

        card.NextGroupCommand.Execute(null);

        Assert.Single(card.VisibleEntries);
        Assert.Equal(entries[5].Id, card.VisibleEntries[0].EntryId);
        Assert.Equal(ChatText.SummaryEntryGroup(2, 2), card.EntryGroupStatus);
    }

    [Fact]
    public async Task AnEmptyDomainRunStillExplainsItselfAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.CharacterKey, "query"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "生成一个角色";

        await first.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            WorkFeedback.Title,
            Assert.Single(first.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue).Header);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatNotice notice = Assert.Single(
            reopened.Messages.SelectMany(bubble => bubble.Notices),
            listed => listed.Header == WorkFeedback.Title);

        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoResult)), notice.Body);
    }

    [Fact]
    public async Task AStoppedDomainCallStillSaysItWasStoppedAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        GatedRunner runner = new();

        runner.Early.Add(new GenerationUpdate.Tool("call-1", WorkDomains.PolishKey, "query"));
        runner.Late.Add(new GenerationUpdate.Completion(true, "cancelled"));

        ConversationViewModel first = Create(fixture, runner);

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "润色第一章";

        Task sending = first.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        first.StopCommand.Execute(null);

        runner.Open();

        await sending;

        Assert.Single(first.Messages, bubble => bubble.Header == WorkFeedback.Title);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatNotice notice = Assert.Single(
            reopened.Messages.SelectMany(bubble => bubble.Notices),
            listed => listed.Header == WorkFeedback.Title);

        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Cancelled)), notice.Body);
        Assert.DoesNotContain(
            reopened.Messages.SelectMany(bubble => bubble.Notices),
            listed => listed.Header == WorksText.StatusDomainEmptyTitle);
    }

    [Fact]
    public async Task AFailedTurnStillExplainsItselfAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, new RetryRunner(RetryAttempt.Fails()));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "写第七章";

        await first.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            WorkFeedback.Title,
            Assert.Single(first.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue).Header);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatNotice notice = Assert.Single(
            reopened.Messages.SelectMany(bubble => bubble.Notices),
            listed => listed.Header == WorkFeedback.Title);

        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), notice.Body);
        Assert.DoesNotContain("发送失败", notice.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStoppedBatchStillOffersToPickUpWhereItLeftOffAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        await first.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Progress(2, 5, "第二章"));
        runner.Blocks = true;

        first.Draft = "连写五章";

        Task sending = first.SendCommand.ExecuteAsync(null);

        while (first.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble running = first.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.MenuStopHere, running.Action);

        runner.Blocks = false;

        await first.ActCommand.ExecuteAsync(running);

        await sending;

        Assert.Equal(WorksText.MenuResumeHere, running.Action);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.SummaryProgressStep(2, 5, "第二章"), card.Header);
        Assert.Equal(WorksText.MenuResumeHere, card.Action);
    }

    [Fact]
    public async Task ABatchThatRanToTheEndLeavesNoResumeButtonBehindAfterTheAppIsReopened()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Progress(5, 5, "第五章"));
        runner.Script.Add(new GenerationUpdate.Text("五章都写完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "连写五章";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.SummaryProgressStep(5, 5, "第五章"), card.Header);

        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task AResumedBatchThatFinishesStopsOfferingToPickUpAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        await first.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Progress(2, 5, "第二章"));
        runner.Blocks = true;

        first.Draft = "连写五章";

        Task sending = first.SendCommand.ExecuteAsync(null);

        while (first.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble running = first.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        runner.Blocks = false;

        await first.ActCommand.ExecuteAsync(running);

        await sending;

        Assert.Equal(WorksText.MenuResumeHere, running.Action);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Progress(5, 5, "第五章"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.ActCommand.ExecuteAsync(running);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            reopened.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(string.Empty, card.Action);
    }

    [Fact]
    public async Task TheRecordLandsUnderTheConversationFolderAndNotWhereSessionsAreSwept()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("一句话"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "说一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        string path = fixture.Layout.TranscriptFile(work.Id, sessionKey);

        Assert.True(File.Exists(path), "一轮跑完就该有一份显示记录");

        Assert.Equal(
            fixture.Layout.TranscriptDirectory(work.Id),
            Path.GetDirectoryName(path));

        Assert.DoesNotContain(path, fixture.Layout.AllSessionFiles(work.Id));
    }

    [Fact]
    public async Task DeletingOneConversationTakesItsRecordWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow doomed = await fixture.Sessions.CreateAsync(
            work.Id,
            "乙",
            string.Empty,
            string.Empty,
            Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("一句话"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "说一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        string path = fixture.Layout.TranscriptFile(work.Id, doomed.Id);

        Assert.True(File.Exists(path));

        Assert.True(await fixture.Sessions.RemoveAsync(work.Id, doomed.Id, Token));

        Assert.False(File.Exists(path), "删掉的对话不能把显示记录留在盘上");
    }

    [Fact]
    public async Task ClearingTheConversationAlsoClearsWhatTheScreenWouldShow()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Issue(
            WorkDomains.ChapterKey,
            WorkLedgerRules.Issue(WorkLedgerRules.PackageEmptyChapter, "Chapter-0007")));
        runner.Script.Add(new GenerationUpdate.Text("写完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写第七章";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.True(File.Exists(fixture.Layout.TranscriptFile(work.Id, sessionKey)));

        runner.Script.Clear();

        await viewModel.Catalog.ClearAllConversationsCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Messages);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Empty(reopened.Messages);
    }

    [Fact]
    public async Task AnOlderConversationWithNoRecordStillReadsBackFromTheModelHistory()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        Assert.False(File.Exists(fixture.Layout.TranscriptFile(work.Id, sessionKey)));

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "从前问的"));
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "从前答的"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));
        Assert.Equal("从前答的", viewModel.Messages[^1].Markdown);
    }

    [Fact]
    public async Task ARecordWrittenBeforeVersionsExistedIsReadAsAnOlderFormatAndNotAsAnEmptyOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            """
            {
              "Notes": [
                { "Kind": "User", "Body": "从前问的" },
                { "Kind": "Assistant", "Body": "从前答的" }
              ]
            }
            """);

        ConversationSnapshot snapshot = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(ConversationFormat.Legacy, snapshot.Format);
        Assert.Equal(0, snapshot.Record.Version);
        Assert.Equal(2, snapshot.Record.Notes.Count);
        Assert.Equal("从前问的", snapshot.Record.Notes[0].Body);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(
            ["从前问的", "从前答的"],
            viewModel.Messages
                .Where(bubble => bubble.Kind is ChatBubbleKind.User or ChatBubbleKind.Assistant)
                .Select(bubble => bubble.Body));
    }

    [Fact]
    public async Task AnOlderRecordCarriesTheCurrentVersionTheNextTimeItIsWritten()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            """
            { "Notes": [ { "Kind": "User", "Body": "从前问的" } ] }
            """);

        Assert.Equal(ConversationFormat.Legacy, fixture.Sessions.Snapshot(work.Id, sessionKey).Format);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("又答一句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "再问一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        ConversationSnapshot migrated = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(ConversationFormat.Current, migrated.Format);
        Assert.Equal(ConversationRecord.FormatVersion, migrated.Record.Version);
    }

    [Fact]
    public async Task ARecordFromANewerVersionIsNeitherOverwrittenNorPassedOffAsThisVersions()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        string ahead = $$"""
            {
              "Version": {{ConversationRecord.FormatVersion + 1}},
              "Notes": [ { "Kind": "User", "Body": "新版本写的" } ]
            }
            """;

        await WriteRawAsync(fixture, work.Id, sessionKey, ahead);

        Assert.Equal(ConversationFormat.Ahead, fixture.Sessions.Snapshot(work.Id, sessionKey).Format);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("这一轮答的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "这一轮问的";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.StatusTranscriptAhead, viewModel.Status);

        ConversationSnapshot kept = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(ConversationFormat.Ahead, kept.Format);
        Assert.Equal(ConversationRecord.FormatVersion + 1, kept.Record.Version);
        Assert.Equal("新版本写的", Assert.Single(kept.Record.Notes).Body);

        Assert.False(
            fixture.Sessions.SaveTranscriptDraft(work.Id, sessionKey, "草稿", []),
            "新版本的记录不许被草稿覆盖");

        Assert.False(
            await fixture.Sessions.ForgetTranscriptAsync(work.Id, sessionKey, "随便一个", false, Token),
            "新版本的记录不许被删一条消息改写");
    }

    [Fact]
    public async Task ARecordThisVersionWroteIsReadBackAsThisVersions()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("一句话"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "说一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        ConversationSnapshot snapshot = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(ConversationFormat.Current, snapshot.Format);
        Assert.Equal(ConversationRecord.FormatVersion, snapshot.Record.Version);
        Assert.NotEqual(WorksText.StatusTranscriptAhead, viewModel.Status);
    }

    [Fact]
    public void TheRecordKeepsTheMostRecentTurnsAndDropsTheOldestOnesPastTheCap()
    {
        ConversationRecord record = new();

        for (int turn = 1; turn <= ConversationRecord.TurnLimit + 20; turn++)
        {
            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.User,
                Body = "第" + turn + "问"
            });

            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.Assistant,
                Body = "第" + turn + "答"
            });
        }

        record.TrimToLimit();

        Assert.Equal(
            ConversationRecord.TurnLimit,
            record.Notes.Count(note => note.Kind == ConversationNoteKinds.User));

        Assert.Equal("第21问", record.Notes[0].Body);
        Assert.Equal("第220答", record.Notes[^1].Body);
    }

    [Fact]
    public void ARecordInsideTheCapIsLeftExactlyAsItWas()
    {
        ConversationRecord record = new();

        for (int turn = 1; turn <= 5; turn++)
        {
            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.User,
                Body = "第" + turn + "问"
            });
        }

        record.TrimToLimit();

        Assert.Equal(5, record.Notes.Count);
        Assert.Equal("第1问", record.Notes[0].Body);
    }

    [Fact]
    public async Task OneTurnProjectsTheHistoryOnceAndStillStampsTheBubbleIds()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("写完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "写第七章") { Id = "u1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "写完了") { Id = "a1" });

        runner.Histories.Clear();

        viewModel.Draft = "写第七章";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(runner.Histories);

        Assert.Equal(
            "u1",
            Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.User).Id);

        Assert.Equal(
            "a1",
            Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant).Id);
    }

    private static async Task WriteRawAsync(
        WorksFixture fixture,
        string workId,
        string sessionKey,
        string json)
    {
        string path = fixture.Layout.TranscriptFile(workId, sessionKey);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await File.WriteAllTextAsync(path, json, Token);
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
        return Reopen(fixture, work, out _);
    }

    private static ConversationViewModel Reopen(
        WorksFixture fixture,
        WorkItem work,
        out RecordingRunner runner)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, out runner);
    }

    private static ConversationViewModel Create(WorksFixture fixture, out RecordingRunner runner)
    {
        runner = new RecordingRunner();

        return Create(fixture, runner);
    }

    private static ConversationViewModel Create(WorksFixture fixture, IGenerationRunner runner)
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
