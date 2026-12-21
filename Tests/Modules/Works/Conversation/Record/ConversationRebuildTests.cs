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

public class ConversationRebuildTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ThreeReferencesInOneTurnKeepTheirDomainKeysAndEntryIdsAfterReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("改好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.CharacterKey, "Character-0001", "林东"));
        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.PlaceKey, "Place-0002", "青石镇"));
        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.PlotKey, "Plot-0003", "初入宗门"));

        first.Draft = "把这三条串起来";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNote spoken = Spoken(fixture, work, ConversationNoteKinds.User);

        Assert.Equal(3, spoken.References.Count);

        Assert.Equal(
            [
                (WorkDomains.CharacterKey, "Character-0001", "林东"),
                (WorkDomains.PlaceKey, "Place-0002", "青石镇"),
                (WorkDomains.PlotKey, "Plot-0003", "初入宗门")
            ],
            spoken.References.Select(cited => (cited.DomainKey, cited.EntryId, cited.Title)));
    }

    [Fact]
    public async Task TwoEntriesSharingATitleStayTellableApartAfterReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("分得清"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.CharacterKey, "Character-0001", "影"));
        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.PlaceKey, "Place-0007", "影"));

        first.Draft = "这两个影不是一个";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNote spoken = Spoken(fixture, work, ConversationNoteKinds.User);

        Assert.Equal(["影", "影"], spoken.References.Select(cited => cited.Title));

        Assert.Equal(
            [(WorkDomains.CharacterKey, "Character-0001"), (WorkDomains.PlaceKey, "Place-0007")],
            spoken.References.Select(cited => (cited.DomainKey, cited.EntryId)));
    }

    [Fact]
    public async Task AnAttachmentBodyIsStillInTheRecordAfterReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(
            fixture,
            out RecordingRunner runner,
            picked: new PickedDocument("设定.txt", "宗门分九脉，剑脉最盛。"));

        runner.Script.Add(new GenerationUpdate.Text("看完了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.AttachCommand.Execute(null);

        first.Draft = "按这份设定写";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNote spoken = Spoken(fixture, work, ConversationNoteKinds.User);

        ConversationNoteAttachment carried = Assert.Single(spoken.Attachments);

        Assert.Equal("设定.txt", carried.Name);
        Assert.Equal("宗门分九脉，剑脉最盛。", carried.Text);
    }

    [Fact]
    public async Task AttachmentsCannotExceedThePerTurnTextBudget()
    {
        using WorksFixture fixture = new();
        WorkItem work = await StartedAsync(fixture);
        RecordingConfirm confirm = new();
        PickedDocument picked = new(
            "分卷.txt",
            new string('文', ConversationComposer.AttachmentCharacterLimit / 2 + 1));
        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            picked: picked,
            confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.AttachCommand.Execute(null);
        viewModel.AttachCommand.Execute(null);

        Assert.Single(viewModel.Attachments);
        Assert.Contains(
            confirm.Asked,
            request => request.Message == WorksText.NoticeAttachmentCharacterLimit(
                ConversationComposer.AttachmentCharacterLimit));
    }

    [Fact]
    public async Task AttachmentsCannotExceedThePerTurnCountLimit()
    {
        using WorksFixture fixture = new();
        WorkItem work = await StartedAsync(fixture);
        RecordingConfirm confirm = new();
        ConversationViewModel viewModel = Create(
            fixture,
            out _,
            picked: new PickedDocument("片段.txt", "文"),
            confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        for (int index = 0; index < ConversationComposer.AttachmentCountLimit + 1; index++)
        {
            viewModel.AttachCommand.Execute(null);
        }

        Assert.Equal(ConversationComposer.AttachmentCountLimit, viewModel.Attachments.Count);
        Assert.Contains(
            confirm.Asked,
            request => request.Message == WorksText.NoticeAttachmentCountLimit(
                ConversationComposer.AttachmentCountLimit));
    }

    [Fact]
    public async Task ToolArgumentsSurviveReopeningAndTheResultDoesNotOverwriteThem()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "列角色")
        {
            Arguments = "{\"domainKey\":\"Character\"}"
        });
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "Character-0001 沈砚"));
        runner.Script.Add(new GenerationUpdate.Text("列好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "列一下角色";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNoteStep called = Called(fixture, work);

        Assert.Equal("{\"domainKey\":\"Character\"}", called.Arguments);
        Assert.Equal("Character-0001 沈砚", called.Body);
    }

    [Fact]
    public async Task AToolCallThatRanWithoutAskingStillKeepsItsArguments()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-locate", WorkLocateTool.ToolName, "找这本书")
        {
            Arguments = "{\"query\":\"恐怖复苏\"}"
        });
        runner.Script.Add(new GenerationUpdate.Text("找到了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "找一下这本书";

        await first.SendCommand.ExecuteAsync(null);

        Assert.DoesNotContain(
            Record(fixture, work).Notes,
            note => note.Kind == ConversationNoteKinds.Approval);

        Assert.Equal("{\"query\":\"恐怖复苏\"}", Called(fixture, work).Arguments);
    }

    [Fact]
    public async Task AToolCallThatWaitedForApprovalKeepsItsArgumentsOnTheApprovalNote()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Approval(
            "call-write",
            WorkDomains.CharacterKey,
            "题材：灵异 要求：继续素材"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "生成一个角色";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNote asked = Spoken(fixture, work, ConversationNoteKinds.Approval);

        Assert.Equal("题材：灵异 要求：继续素材", asked.Body);
    }

    [Fact]
    public async Task AConversationThatSpannedTwoModelsReopensBothRepliesWithoutAModelLabel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        RecordingModelChoices choices = new();

        choices.Options.Add(new ModelOption("anthropic", "claude-opus-5", "Claude Opus 5"));

        ConversationViewModel first = Create(fixture, out RecordingRunner runner, choices);

        runner.Script.Add(new GenerationUpdate.Text("甲模型答的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "第一问";

        await first.SendCommand.ExecuteAsync(null);

        first.Model = first.Models[1];

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Text("乙模型答的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        first.Draft = "第二问";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work, choices);

        await reopened.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<ChatBubble> replies =
        [
            .. reopened.Messages.Where(bubble => bubble.Kind == ChatBubbleKind.Assistant)
        ];

        Assert.Equal(2, replies.Count);
        Assert.Equal("甲模型答的", replies[0].Body);
        Assert.Equal("乙模型答的", replies[1].Body);
    }

    [Fact]
    public async Task ASessionThatBrokeOnceStillSaysSoAfterReopening()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("接着答"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        fixture.Sessions.Lost(sessionKey);

        first.Draft = "再问一句";

        await first.SendCommand.ExecuteAsync(null);

        ConversationNote lost = Spoken(fixture, work, ConversationNoteKinds.Notice);

        Assert.Equal(ConversationNoticeKeys.SessionLost, lost.NoticeKey);
        Assert.Equal(sessionKey, lost.Detail);

        ConversationViewModel reopened = Reopen(fixture, work);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble restored = Assert.Single(
            reopened.Messages,
            bubble => bubble.Header == WorksText.StatusSessionLostTitle);

        Assert.Contains(sessionKey, restored.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelStillKnowsTheLastTurnAfterTheSessionFileGoesBad()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("第一轮答的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "第一问";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second);

        await reopened.LoadCommand.ExecuteAsync(null);

        (string session, IReadOnlyList<GenerationMessage> rebuilt) = Assert.Single(second.Rebuilt);

        Assert.Equal(fixture.Sessions.Rows(work.Id)[0].Id, session);

        Assert.Equal(
            [GenerationRoles.User, GenerationRoles.Assistant],
            rebuilt.Select(message => message.Role));

        Assert.Equal("第一问", rebuilt[0].Body);
        Assert.Equal("第一轮答的", rebuilt[1].Body);
    }

    [Fact]
    public async Task ARebuiltConversationIsMarkedSoItDoesNotPassForLossless()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await SpokenOnceAsync(fixture);

        ConversationViewModel reopened = Reopen(fixture, work, out _);

        await reopened.LoadCommand.ExecuteAsync(null);

        ChatBubble marked = Assert.Single(
            reopened.Messages,
            bubble => bubble.Header == WorksText.StatusRebuiltTitle);

        Assert.Contains("2", marked.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AConversationWithNothingToRebuildIsNeverTouched()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel opened = Create(fixture, out RecordingRunner runner);

        await opened.LoadCommand.ExecuteAsync(null);

        Assert.Empty(runner.Rebuilt);

        Assert.DoesNotContain(
            opened.Messages,
            bubble => bubble.Header == WorksText.StatusRebuiltTitle);
    }

    [Fact]
    public async Task AFailedRebuildAsksTheUserInsteadOfGoingQuietlyEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await SpokenOnceAsync(fixture);

        RecordingConfirm confirm = new() { Answer = false };

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second, confirm);

        second.RebuildFails = true;

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Single(confirm.Asked);

        Assert.Single(
            reopened.Messages,
            bubble => bubble.Header == WorksText.StatusRebuildFailedTitle);

        Assert.False(reopened.CanCompose);
    }

    [Fact]
    public async Task SayingCarryOnAfterAFailedRebuildLeavesTheConversationUsable()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await SpokenOnceAsync(fixture);

        ConversationViewModel reopened = Reopen(
            fixture,
            work,
            out RecordingRunner second,
            new RecordingConfirm());

        second.RebuildFails = true;

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.True(reopened.CanCompose);
    }

    [Fact]
    public async Task ARebuildThatHitTheTurnLimitSaysTheEarlierStretchIsGone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await fixture.Sessions.SaveTranscriptAsync(work.Id, sessionKey, Lengthy(), token: Token);

        ConversationViewModel reopened = Reopen(fixture, work, out _);

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Single(
            reopened.Messages,
            bubble => bubble.Notices.Any(notice =>
                notice.Header == WorksText.StatusRebuildTrimmedTitle));
    }

    [Fact]
    public async Task AToolCallKeepsItsNameAndArgumentsThroughTheRebuild()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "列角色")
        {
            Arguments = "{\"domainKey\":\"Character\"}"
        });
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "Character-0001 沈砚"));
        runner.Script.Add(new GenerationUpdate.Text("列好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "列一下角色";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second);

        await reopened.LoadCommand.ExecuteAsync(null);

        GenerationStep called = Assert.Single(Assert.Single(second.Rebuilt).Messages
            .SelectMany(message => message.Steps));

        Assert.Equal(GenerationTools.List, called.Name);
        Assert.Equal("{\"domainKey\":\"Character\"}", called.Arguments);
        Assert.Equal("Character-0001 沈砚", called.Body);
    }

    [Fact]
    public async Task TheReferencesAndAttachmentsGoBackOutWithTheRebuiltTurn()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel first = Create(
            fixture,
            out RecordingRunner runner,
            picked: new PickedDocument("设定.txt", "宗门分九脉。"));

        runner.Script.Add(new GenerationUpdate.Text("知道了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.ActivateReferenceCommand.Execute(Leaf(WorkDomains.CharacterKey, "Character-0001", "林东"));
        first.AttachCommand.Execute(null);

        first.Draft = "照这份设定写林东";

        await first.SendCommand.ExecuteAsync(null);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second);

        await reopened.LoadCommand.ExecuteAsync(null);

        GenerationMessage spoken = Assert.Single(
            Assert.Single(second.Rebuilt).Messages,
            message => message.Role == GenerationRoles.User);

        GenerationReference cited = Assert.Single(spoken.References);

        Assert.Equal((WorkDomains.CharacterKey, "Character-0001"), (cited.DomainKey, cited.EntryId));

        GenerationAttachment carried = Assert.Single(spoken.Attachments);

        Assert.Equal(("设定.txt", "宗门分九脉。"), (carried.Name, carried.Text));
    }

    [Fact]
    public async Task AConversationTheModelStillRemembersIsNotRebuiltOverAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await SpokenOnceAsync(fixture);

        ConversationViewModel reopened = Reopen(fixture, work, out RecordingRunner second);

        second.History.Add(new GenerationMessage(GenerationRoles.User, "第一问") { Id = "m1" });

        await reopened.LoadCommand.ExecuteAsync(null);

        Assert.Empty(second.Rebuilt);
    }

    private static ConversationRecord Lengthy()
    {
        ConversationRecord record = new();

        for (int turn = 0; turn < ConversationRecord.TurnLimit + 20; turn++)
        {
            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.User,
                Id = "u" + turn,
                Body = "第 " + turn + " 问"
            });

            record.Notes.Add(new ConversationNote
            {
                Kind = ConversationNoteKinds.Assistant,
                Id = "a" + turn,
                Body = "第 " + turn + " 答"
            });
        }

        return record;
    }

    private static async Task SpokenOnceAsync(WorksFixture fixture)
    {
        ConversationViewModel first = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("第一轮答的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await first.LoadCommand.ExecuteAsync(null);

        first.Draft = "第一问";

        await first.SendCommand.ExecuteAsync(null);
    }

    private static WorkEntryNode Leaf(string domainKey, string id, string title)
    {
        return new WorkEntryNode(
            "Work-0001",
            domainKey,
            new WorkIndexEntry { Id = id, Title = title, Order = 0 });
    }

    private static ConversationRecord Record(WorksFixture fixture, WorkItem work)
    {
        return fixture.Sessions.Snapshot(work.Id, fixture.Sessions.Rows(work.Id)[0].Id).Record;
    }

    private static ConversationNote Spoken(WorksFixture fixture, WorkItem work, string kind)
    {
        return Assert.Single(Record(fixture, work).Notes, note => note.Kind == kind);
    }

    private static ConversationNoteStep Called(WorksFixture fixture, WorkItem work)
    {
        return Assert.Single(
            Spoken(fixture, work, ConversationNoteKinds.Activity).Steps,
            step => step.Kind == ConversationStepKinds.Tool);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Reopen(
        WorksFixture fixture,
        WorkItem work,
        RecordingModelChoices? choices = null)
    {
        return Reopen(fixture, work, out _, choices: choices);
    }

    private static ConversationViewModel Reopen(
        WorksFixture fixture,
        WorkItem work,
        out RecordingRunner runner,
        RecordingConfirm? confirm = null,
        RecordingModelChoices? choices = null)
    {
        fixture.Sessions.Forget();
        fixture.Scope.Activate(work.Id, work.Title);

        return Create(fixture, out runner, choices, confirm: confirm);
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        RecordingModelChoices? choices = null,
        PickedDocument? picked = null,
        RecordingConfirm? confirm = null)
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
            choices ?? new RecordingModelChoices(),
            new ConversationCards(fixture.Navigator),
            fixture.Handoff(),
            new RecordingInput(),
            confirm ?? new RecordingConfirm(),
            new RecordingBusyRegistry(),
            new RecordingNotifier(),
            new RecordingClipboard(),
            new RecordingDocumentPicker { Document = picked },
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            fixture.Clock,
            NullLogger<ConversationViewModel>.Instance);
    }
}
