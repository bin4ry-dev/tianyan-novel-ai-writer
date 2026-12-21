using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Menus;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationSessionsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OneWorkCarriesTwoMainConversationsAndNeitherHistoryLeaksIntoTheOther()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow first = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow second = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "乙说的话"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(second.Id, viewModel.Current?.SessionKey);

        WorkSessionNode[] listed = await SessionsAsync(viewModel);

        Assert.Equal([second.Id, first.Id], listed.Select(node => node.SessionKey));
        Assert.Equal(["乙", "甲"], listed.Select(node => node.Title));

        runner.History.Clear();
        runner.History.Add(new GenerationMessage(GenerationRoles.User, "甲说的话"));

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(listed[1]);

        Assert.Equal(first.Id, viewModel.Current?.SessionKey);
        Assert.Equal("甲", viewModel.Current?.Title);
        Assert.Equal("甲说的话", Assert.Single(viewModel.Messages).Body);

        Assert.Equal([second.Id, first.Id], runner.Histories);
    }

    [Fact]
    public async Task ASessionThatCouldNotBeReadBackIsKeptAsideAndNotDeleted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        ConversationRow row = await fixture.Sessions.CreateAsync(
            work.Id,
            "甲",
            string.Empty,
            string.Empty,
            Token);

        await fixture.Sessions.WriteAsync(
            work.Id,
            row.Id,
            null,
            System.Text.Json.JsonDocument.Parse("{\"a\":1}").RootElement.Clone(),
            Token);

        Assert.True(await fixture.Sessions.SetAsideAsync(work.Id, row.Id, null, Token));

        string kept = fixture.Storage.Layout.SessionFile(work.Id, row.Id, null)
            + WorkSessions.BrokenSuffix;

        Assert.True(File.Exists(kept), "坏掉那份会话没有留下来");

        Assert.Null(await fixture.Sessions.ReadAsync(work.Id, row.Id, null, Token));
    }

    [Fact]
    public async Task RenamingAConversationTouchesTheTitleAndNothingElse()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        RecordingInput input = new() { Answer = "  改过的名字  " };

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, input: input);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "原来那句话"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        await fixture.Sessions.WriteAsync(work.Id, row.Id, null, Payload("甲的会话内容"), Token);

        string session = fixture.Layout.SessionFile(work.Id, row.Id);
        string before = await File.ReadAllTextAsync(session, Token);

        WorkSessionNode node = Assert.Single(await SessionsAsync(viewModel));

        viewModel.Catalog.SelectedNode = node;

        await viewModel.Catalog.RenameConversationCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.MenuRenameConversation, Assert.Single(input.Asked).Title);

        Assert.Equal("改过的名字", node.Title);
        Assert.Equal("改过的名字", fixture.Sessions.Rows(work.Id).Single(candidate => candidate.Id == row.Id).Title);
        Assert.Equal("改过的名字", viewModel.Current?.Title);

        Assert.Equal(before, await File.ReadAllTextAsync(session, Token));
        Assert.Equal("原来那句话", Assert.Single(viewModel.Messages).Body);
    }

    [Fact]
    public async Task DeletingOneConversationLeavesTheWorkAndEveryOtherFileWhereItWas()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow kept = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow doomed = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        await fixture.Sessions.WriteAsync(work.Id, kept.Id, null, Payload("甲"), Token);
        await fixture.Sessions.WriteAsync(work.Id, doomed.Id, null, Payload("乙"), Token);

        RecordingConfirm confirm = new();

        ConversationViewModel viewModel = Create(fixture, out _, confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        string root = Path.GetDirectoryName(fixture.Layout.ConversationIndexFile(work.Id))!;
        string removed = fixture.Layout.SessionFile(work.Id, doomed.Id);

        Dictionary<string, string> before = Snapshot(root);

        viewModel.Catalog.SelectedNode = (await SessionsAsync(viewModel)).Single(node => node.SessionKey == doomed.Id);

        await viewModel.Catalog.DeleteConversationCommand.ExecuteAsync(null);

        ConfirmRequest asked = Assert.Single(confirm.Asked);

        Assert.Contains("乙", asked.Message, StringComparison.Ordinal);

        Assert.Contains(work.Id, (await fixture.Library.ListAsync(Token)).Select(item => item.Id));

        Assert.Equal([kept.Id], fixture.Sessions.Rows(work.Id).Select(row => row.Id));
        Assert.Equal(kept.Id, viewModel.Current?.SessionKey);

        Dictionary<string, string> after = Snapshot(root);

        Assert.DoesNotContain(removed, after.Keys);

        string index = fixture.Layout.ConversationIndexFile(work.Id);

        Assert.Equal(Lines(before, removed, index), Lines(after, removed, index));
    }

    [Fact]
    public async Task DeletingTheWholeWorkStillMeasuresItFirstAndSaysWhatGoesWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token);

        RecordingConfirm confirm = new();

        ConversationViewModel viewModel = Create(fixture, out _, confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkRemoval measured = await fixture.Removals.MeasureWorkAsync(work.Id, Token);

        viewModel.Catalog.SelectedNode = viewModel.Catalog.Roots[0];

        await viewModel.Catalog.DeleteCommand.ExecuteAsync(null);

        ConfirmRequest asked = Assert.Single(confirm.Asked);

        Assert.Equal(WorksText.MenuDeleteWork, asked.Title);

        Assert.Equal(
            WorksText.MessageDeleteWorkConversation(
                work.Title,
                measured.Volumes,
                measured.Chapters,
                measured.Entries,
                measured.Words),
            asked.Message);

        Assert.Empty(await fixture.Library.ListAsync(Token));
        Assert.Empty(viewModel.Catalog.Roots);
    }

    [Fact]
    public async Task ANumberThatWasUsedOnceIsNeverHandedOutAgain()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow first = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow last = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Catalog.SelectedNode = (await SessionsAsync(viewModel)).Single(node => node.SessionKey == last.Id);

        await viewModel.Catalog.DeleteConversationCommand.ExecuteAsync(null);

        await viewModel.Catalog.NewConversationCommand.ExecuteAsync(null);

        string[] ids = [.. fixture.Sessions.Rows(work.Id).Select(row => row.Id)];

        Assert.Equal(2, ids.Length);

        Assert.DoesNotContain(
            last.Id,
            ids);

        string created = Assert.Single(ids, id => id != first.Id);

        Assert.Equal(created, viewModel.Current?.SessionKey);
        Assert.Equal(2, (await SessionsAsync(viewModel)).Length);
    }

    [Fact]
    public async Task AStoppedPlanOffersToPickUpWhereItLeftOffAndThatButtonSendsAResume()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Mode = viewModel.Modes.Single(choice => choice.Key == GenerationModes.Plan);

        runner.Script.Add(new GenerationUpdate.Progress(1, 3, "第 1 章"));
        runner.Blocks = true;

        viewModel.Draft = "把这一卷写完";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (viewModel.Messages.All(bubble => bubble.Kind != ChatBubbleKind.Progress))
        {
            await Task.Delay(1, Token);
        }

        ChatBubble card = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Equal(WorksText.MenuStopHere, card.Action);

        runner.Blocks = false;

        await viewModel.ActCommand.ExecuteAsync(card);

        await sending;

        Assert.Equal(WorksText.MenuResumeHere, card.Action);

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Progress(2, 3, "第 2 章"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.ActCommand.ExecuteAsync(card);

        Assert.IsType<GenerationTurn.Resume>(runner.Requests[^1].Turn);
        Assert.Equal(GenerationModes.Plan, runner.Requests[^1].ModeKey);

        ChatBubble resumed = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Progress);

        Assert.Same(card, resumed);
        Assert.Equal(WorksText.SummaryProgressStep(2, 3, "第 2 章"), resumed.Header);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Skeleton);
    }

    [Fact]
    public async Task AnEmptyMessageAreaSaysSoAndTheHintFoldsAwayOnceSomethingArrives()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(viewModel.Messages);
        Assert.True(viewModel.HasNoMessages);

        List<bool> seen = [];

        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(ConversationViewModel.HasNoMessages))
            {
                seen.Add(viewModel.HasNoMessages);
            }
        };

        runner.Script.Add(new GenerationUpdate.Text("说了一句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasNoMessages);
        Assert.Contains(false, seen);

        string page = await File.ReadAllTextAsync(
            Path.Combine(SourceRoot(), "Modules", "Works", "Pages", "Conversation", "ConversationPage.xaml"),
            Token);

        Assert.Contains("ChatText.StatusEmpty", page, StringComparison.Ordinal);
        Assert.Contains("HasNoMessages", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OneToolCallIsOneBubbleAndItIsTitledWithTheToolNotTheCallId()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Tool("call_a1b2c3", GenerationTools.List, "domainKey"));
        runner.Script.Add(new GenerationUpdate.Tool("call_a1b2c3", string.Empty, "角色-0001 沈砚"));
        runner.Script.Add(new GenerationUpdate.Text("列好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "列一下角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep called = Assert.Single(activity.Steps, step => step.IsCall);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.List)),
            called.Header);
        Assert.DoesNotContain("call_", called.Header, StringComparison.Ordinal);
        Assert.Equal("角色-0001 沈砚", called.Body);
    }

    [Fact]
    public async Task TwoDifferentCallsStillGetTwoBubblesOfTheirOwn()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "domainKey"));
        runner.Script.Add(new GenerationUpdate.Tool("call-2", GenerationTools.Read, "entryId"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "第一条的结果"));
        runner.Script.Add(new GenerationUpdate.Tool("call-2", string.Empty, "第二条的结果"));
        runner.Script.Add(new GenerationUpdate.Text("两件事都查好了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "查两件事";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep[] calls = [.. activity.Steps.Where(step => step.IsCall)];

        Assert.Equal(2, calls.Length);

        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.List)),
            calls[0].Header);
        Assert.Equal(
            ChatText.SummaryTool(ConversationBubbles.ToolName(GenerationTools.Read)),
            calls[1].Header);

        Assert.Equal("第一条的结果", calls[0].Body);
        Assert.Equal("第二条的结果", calls[1].Body);
    }

    [Fact]
    public async Task TheMenuActsOnTheConversationAndKeepsTheWorkActionsApart()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<MenuEntry> menu = viewModel.Catalog.Menu;

        Assert.Equal(WorksText.MenuConversationGroup, menu[0].Title);
        Assert.Equal(
            [
                WorksText.MenuNewConversation,
                WorksText.MenuRenameConversation,
                WorksText.MenuDeleteConversation,
                WorksText.MenuClearAll
            ],
            menu[0].Children.Select(child => child.Title));
        Assert.Equal(WorksText.MenuWorkGroup, menu[1].Title);
        Assert.Equal(
            [WorksText.MenuNewWork, WorksText.MenuDeleteWork],
            menu[1].Children.Select(child => child.Title));

        Assert.False(viewModel.Catalog.RenameConversationCommand.CanExecute(null));
        Assert.False(viewModel.Catalog.DeleteConversationCommand.CanExecute(null));

        viewModel.Catalog.SelectedNode = Assert.Single(await SessionsAsync(viewModel));

        Assert.True(viewModel.Catalog.RenameConversationCommand.CanExecute(null));
        Assert.True(viewModel.Catalog.DeleteConversationCommand.CanExecute(null));

        Assert.False(viewModel.Catalog.RenameCommand.CanExecute(null));
        Assert.False(viewModel.Catalog.DeleteCommand.CanExecute(null));
    }

    [Fact]
    public async Task EachConversationKeepsItsOwnDraftAcrossASwitch()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow first = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow second = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkSessionNode[] nodes = await SessionsAsync(viewModel);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == first.Id));

        viewModel.Draft = "写到一半的话";

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == second.Id));

        Assert.Equal(string.Empty, viewModel.Draft);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == first.Id));

        Assert.Equal("写到一半的话", viewModel.Draft);

        // 草稿的落点是这条对话自己的显示快照，不再是全作品共用的 Index.json
        Assert.Equal("写到一半的话", fixture.Sessions.Transcript(work.Id, first.Id).Draft);
        Assert.Equal(string.Empty, fixture.Sessions.Transcript(work.Id, second.Id).Draft);
    }

    [Fact]
    public async Task ADraftKeepsItsReferencesAcrossASwitch()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow first = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow second = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkSessionNode[] nodes = await SessionsAsync(viewModel);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == first.Id));

        viewModel.ActivateReferenceCommand.Execute(new WorkEntryNode(
            work.Id,
            WorkDomains.CharacterKey,
            new WorkIndexEntry { Id = "Character-0001", Title = "林东", Order = 0 }));

        viewModel.Draft = "@林东 改性格";

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == second.Id));

        Assert.Empty(viewModel.References);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(nodes.Single(node => node.SessionKey == first.Id));

        Assert.Equal("@林东 改性格", viewModel.Draft);

        GenerationReference restored = Assert.Single(viewModel.References);

        Assert.Equal("Character-0001", restored.EntryId);
        Assert.Equal("林东", restored.Title);

        Assert.Equal(
            "Character-0001",
            fixture.Sessions.Transcript(work.Id, first.Id).DraftReferences.Single().EntryId);
    }

    [Fact]
    public async Task ClearingAsksFirstThenEmptiesTheScreenAndZeroesEveryRowsTurns()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow shown = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow other = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        await fixture.Sessions.TouchAsync(work.Id, shown.Id, 3, string.Empty, string.Empty, Token);
        await fixture.Sessions.TouchAsync(work.Id, other.Id, 5, string.Empty, string.Empty, Token);

        RecordingConfirm confirm = new();

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, confirm: confirm);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "说过的话"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Messages);

        runner.History.Clear();

        await viewModel.Catalog.ClearAllConversationsCommand.ExecuteAsync(null);

        ConfirmRequest asked = Assert.Single(confirm.Asked);

        Assert.Equal(WorksText.MenuClearAll, asked.Title);
        Assert.Contains(work.Title, asked.Message, StringComparison.Ordinal);

        Assert.Equal(work.Id, Assert.Single(runner.Cleared));

        Assert.Empty(viewModel.Messages);

        Assert.All(fixture.Sessions.Rows(work.Id), row => Assert.Equal(0, row.Turns));
    }

    [Fact]
    public async Task ClearingSweepsEverySessionFileNotOnlyTheOneOnScreen()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow shown = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow other = await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        await fixture.Sessions.WriteAsync(work.Id, shown.Id, null, Payload("甲"), Token);
        await fixture.Sessions.WriteAsync(work.Id, other.Id, null, Payload("乙"), Token);
        await fixture.Sessions.WriteAsync(work.Id, WorkDomains.CharacterKey, null, Payload("角色"), Token);

        Assert.True(File.Exists(fixture.Layout.SessionFile(work.Id, other.Id)));

        await fixture.Sessions.DeleteAllAsync(work.Id, Token);

        Assert.False(
            File.Exists(fixture.Layout.SessionFile(work.Id, shown.Id)),
            "清除全部对话要带走当前这条的会话");

        Assert.False(
            File.Exists(fixture.Layout.SessionFile(work.Id, other.Id)),
            "清除全部对话要带走另一条主对话的会话，否则它重开后还能读回旧内容");

        Assert.False(
            File.Exists(fixture.Layout.SessionFile(work.Id, WorkDomains.CharacterKey)),
            "清除全部对话要带走域会话");

        Assert.True(File.Exists(fixture.Layout.ConversationIndexFile(work.Id)), "对话清单本身不删");
    }

    [Fact]
    public async Task DecliningTheClearConfirmLeavesTheConversationAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        await fixture.Sessions.TouchAsync(work.Id, row.Id, 3, string.Empty, string.Empty, Token);

        RecordingConfirm confirm = new() { Answer = false };

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.Catalog.ClearAllConversationsCommand.ExecuteAsync(null);

        Assert.Single(confirm.Asked);
        Assert.Empty(runner.Cleared);
        Assert.Equal(3, fixture.Sessions.Rows(work.Id).Single(candidate => candidate.Id == row.Id).Turns);
    }

    [Fact]
    public async Task WhileAConversationIsRunningSwitchingToAnotherIsRefusedWithANotice()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        RecordingConfirm confirm = new();

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner, confirm: confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkSessionNode[] nodes = await SessionsAsync(viewModel);

        string pinned = viewModel.Current!.SessionKey;

        runner.Blocks = true;
        runner.Script.Add(new GenerationUpdate.Text("先说一句"));

        viewModel.Draft = "写一段";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (!viewModel.IsRunning)
        {
            await Task.Delay(1, Token);
        }

        viewModel.Catalog.SelectedNode = nodes.Single(node => node.SessionKey != pinned);

        while (confirm.Asked.Count == 0)
        {
            await Task.Delay(1, Token);
        }

        Assert.Equal(WorksText.StatusSwitchBlockedTitle, confirm.Asked[0].Title);
        Assert.False(confirm.Asked[0].ShowsCancelButton);
        Assert.Equal(pinned, viewModel.Current!.SessionKey);

        runner.Blocks = false;

        await sending;
    }

    [Fact]
    public async Task WhileRunningTheNewAndDeleteConversationActionsAreDisabled()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Catalog.SelectedNode = Assert.Single(await SessionsAsync(viewModel));

        Assert.True(viewModel.Catalog.NewConversationCommand.CanExecute(null));
        Assert.True(viewModel.Catalog.DeleteConversationCommand.CanExecute(null));

        runner.Blocks = true;
        runner.Script.Add(new GenerationUpdate.Text("先说一句"));

        viewModel.Draft = "写一段";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        while (!viewModel.IsRunning)
        {
            await Task.Delay(1, Token);
        }

        Assert.False(viewModel.Catalog.NewConversationCommand.CanExecute(null));
        Assert.False(viewModel.Catalog.DeleteConversationCommand.CanExecute(null));

        runner.Blocks = false;

        await sending;

        Assert.True(viewModel.Catalog.NewConversationCommand.CanExecute(null));
        Assert.True(viewModel.Catalog.DeleteConversationCommand.CanExecute(null));
    }

    private static async Task<WorkSessionNode[]> SessionsAsync(ConversationViewModel viewModel)
    {
        WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

        await root.EnsureChildrenAsync(Token);

        return [.. root.Children.OfType<WorkSessionNode>()];
    }

    private static Dictionary<string, string> Snapshot(string root)
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);

        foreach (string path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            files[path] = File.ReadAllText(path);
        }

        return files;
    }

    private static string[] Lines(Dictionary<string, string> files, string removed, string index)
    {
        return
        [
            .. files
                .Where(pair => !pair.Key.StartsWith(removed, StringComparison.Ordinal)
                    && !pair.Key.StartsWith(index, StringComparison.Ordinal))
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => string.Concat(Path.GetFileName(pair.Key), " → ", pair.Value))
        ];
    }

    private static System.Text.Json.JsonElement Payload(string body)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(
            "{\"body\":\"" + body + "\"}");

        return document.RootElement.Clone();
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        out RecordingRunner runner,
        RecordingConfirm? confirm = null,
        RecordingInput? input = null)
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
            input ?? new RecordingInput(),
            confirm ?? new RecordingConfirm(),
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

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }
}
