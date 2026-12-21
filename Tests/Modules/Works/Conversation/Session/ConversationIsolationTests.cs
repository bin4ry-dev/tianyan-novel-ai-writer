using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class HeldHistoryRunner : IGenerationRunner
{
    private readonly Dictionary<string, TaskCompletionSource> _held = new(StringComparer.Ordinal);

    public List<(string WorkId, string SessionKey)> Asked { get; } = [];

    public void Hold(string workId, string sessionKey)
    {
        _held[Key(workId, sessionKey)] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Release(string workId, string sessionKey)
    {
        if (_held.Remove(Key(workId, sessionKey), out TaskCompletionSource? gate))
        {
            gate.TrySetResult();
        }
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();

        yield return new GenerationUpdate.Completion(false, "stop");
    }

    public async ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        Asked.Add((workId, sessionKey));

        if (_held.TryGetValue(Key(workId, sessionKey), out TaskCompletionSource? gate))
        {
            await gate.Task;
        }

        return new GenerationHistory(true, []);
    }

    public ValueTask<GenerationRebuild> RebuildAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationMessage> messages,
        CancellationToken token)
    {
        return ValueTask.FromResult(GenerationRebuild.Skipped);
    }

    public ValueTask<GenerationRebuild> MendAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationGap> gaps,
        CancellationToken token)
    {
        return ValueTask.FromResult(GenerationRebuild.Skipped);
    }

    public ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask RememberAsync(GenerationRequest request, CancellationToken token)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask ClearAsync(string workId, CancellationToken token)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> RemoveAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token)
    {
        return ValueTask.FromResult(false);
    }

    private static string Key(string workId, string sessionKey)
    {
        return string.Concat(workId, "|", sessionKey);
    }
}

public class ConversationIsolationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ClickingAnOlderConversationUnderAnotherWorkOpensThatOneAfterTheSwitch()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);

        ConversationRow older = await fixture.Sessions.CreateAsync(second.Id, "旧", string.Empty, string.Empty, Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        await fixture.Sessions.CreateAsync(second.Id, "新", string.Empty, string.Empty, Token);

        fixture.Scope.Activate(first.Id, first.Title);

        RecordingConfirm confirm = new();

        ConversationViewModel viewModel = Create(fixture, new HeldHistoryRunner(), confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode other = viewModel.Catalog.Roots.OfType<WorkNode>().Single(node => node.Id == second.Id);

        await other.EnsureChildrenAsync(Token);

        WorkSessionNode wanted = other.Children.OfType<WorkSessionNode>().Single(node => node.SessionKey == older.Id);

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(wanted);
        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(WorksText.MenuSwitchWork, Assert.Single(confirm.Asked).Title);
        Assert.Equal(second.Id, fixture.Scope.ActiveWorkId);
        Assert.Equal(second.Id, viewModel.Current?.WorkId);
        Assert.Equal(older.Id, viewModel.Current?.SessionKey);
        Assert.Equal(older.Id, Assert.IsType<WorkSessionNode>(viewModel.Catalog.SelectedNode).SessionKey);
    }

    [Fact]
    public async Task AnUnsentDraftStaysWithItsOwnConversationWhenTheWorkChanges()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        ConversationRow mine = await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        ConversationRow theirs = await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        fixture.Scope.Activate(first.Id, first.Title);

        ConversationViewModel viewModel = Create(fixture, new HeldHistoryRunner(), new RecordingConfirm());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写到一半的话";

        fixture.Scope.Activate(second.Id, second.Title);

        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal(string.Empty, viewModel.Draft);
        Assert.Equal("写到一半的话", fixture.Sessions.Transcript(first.Id, mine.Id).Draft);
        Assert.Equal(string.Empty, fixture.Sessions.Transcript(second.Id, theirs.Id).Draft);

        fixture.Scope.Activate(first.Id, first.Title);

        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.Equal("写到一半的话", viewModel.Draft);
    }

    [Fact]
    public async Task ARunCutOffBySwitchingWorksNeverWritesTheNewWorksTranscriptIntoTheOldOne()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem first = await fixture.CreateAsync(Token);
            WorkItem second = await fixture.CreateAsync(Token);

            ConversationRow mine = await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
            ConversationRow theirs = await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

            await fixture.Sessions.SaveTranscriptAsync(second.Id, theirs.Id, Said("第二部作品自己的话"), token: Token);

            fixture.Scope.Activate(first.Id, first.Title);

            GatedRunner runner = new();

            using ConversationViewModel viewModel = Create(fixture, runner, new RecordingConfirm());

            await viewModel.LoadCommand.ExecuteAsync(null);

            viewModel.Draft = "写一段";

            Task sending = viewModel.SendCommand.ExecuteAsync(null);

            await runner.Reached;

            fixture.Scope.Activate(second.Id, second.Title);

            await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

            runner.Open();

            await sending;

            Assert.DoesNotContain(
                fixture.Sessions.Transcript(first.Id, mine.Id).Notes,
                note => note.Body.Contains("第二部作品自己的话", StringComparison.Ordinal));

            Assert.Contains(
                fixture.Sessions.Transcript(second.Id, theirs.Id).Notes,
                note => note.Body.Contains("第二部作品自己的话", StringComparison.Ordinal));

            Assert.Contains(viewModel.Messages, bubble => bubble.Body.Contains("第二部作品自己的话", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task WhileAWorkIsRunningClickingAnotherWorksConversationIsRefusedWithTheBusyNotice()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem first = await fixture.CreateAsync(Token);
            WorkItem second = await fixture.CreateAsync(Token);

            ConversationRow mine = await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
            ConversationRow theirs = await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

            fixture.Scope.Activate(first.Id, first.Title);

            RecordingConfirm confirm = new();
            RecordingRunner runner = new() { Blocks = true };

            runner.Script.Add(new GenerationUpdate.Text("先说一句"));

            ConversationViewModel viewModel = Create(fixture, runner, confirm);

            await viewModel.LoadCommand.ExecuteAsync(null);

            WorkNode other = viewModel.Catalog.Roots.OfType<WorkNode>().Single(node => node.Id == second.Id);

            await other.EnsureChildrenAsync(Token);

            viewModel.Draft = "写一段";

            Task sending = viewModel.SendCommand.ExecuteAsync(null);

            while (!viewModel.IsRunning)
            {
                await Task.Delay(1, Token);
            }

            viewModel.Catalog.SelectedNode = other.Children
                .OfType<WorkSessionNode>()
                .Single(node => node.SessionKey == theirs.Id);

            ConfirmRequest told = Assert.Single(confirm.Asked);

            Assert.Equal(WorksText.StatusWorkBusyTitle, told.Title);
            Assert.False(told.ShowsCancelButton);
            Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);
            Assert.Equal(first.Id, viewModel.Current?.WorkId);
            Assert.Equal(mine.Id, viewModel.Current?.SessionKey);

            runner.Blocks = false;

            await sending;
        });
    }

    [Fact]
    public async Task AnOlderRestoreThatFinishesLateDoesNotPaintOverTheNewerOne()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem work = await fixture.CreateAsync(Token);

            ConversationRow early = await fixture.Sessions.CreateAsync(work.Id, "一号", string.Empty, string.Empty, Token);

            fixture.Clock.Advance(TimeSpan.FromMinutes(1));

            ConversationRow latest = await fixture.Sessions.CreateAsync(work.Id, "二号", string.Empty, string.Empty, Token);

            await fixture.Sessions.SaveTranscriptAsync(work.Id, early.Id, Said("一号的话"), token: Token);
            await fixture.Sessions.SaveTranscriptAsync(work.Id, latest.Id, Said("二号的话"), token: Token);

            fixture.Scope.Activate(work.Id, work.Title);

            HeldHistoryRunner runner = new();

            ConversationViewModel viewModel = Create(fixture, runner, new RecordingConfirm());

            await viewModel.LoadCommand.ExecuteAsync(null);

            WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

            await root.EnsureChildrenAsync(Token);

            WorkSessionNode older = root.Children.OfType<WorkSessionNode>().Single(node => node.SessionKey == early.Id);

            runner.Hold(work.Id, early.Id);

            Task stale = viewModel.Catalog.OpenNodeCommand.ExecuteAsync(older);

            await viewModel.LoadCommand.ExecuteAsync(null);

            runner.Release(work.Id, early.Id);

            await stale;

            Assert.Equal(latest.Id, viewModel.Current?.SessionKey);
            Assert.Contains(viewModel.Messages, bubble => bubble.Body.Contains("二号的话", StringComparison.Ordinal));
            Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Body.Contains("一号的话", StringComparison.Ordinal));
        });
    }

    [Fact]
    public async Task AChoiceThatBelongsToAnotherWorkFallsBackToTheActiveWorksMainConversation()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        ConversationRow mine = await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        ConversationRow theirs = await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        await fixture.Sessions.SaveTranscriptAsync(first.Id, mine.Id, Said("甲的话"), token: Token);
        await fixture.Sessions.SaveTranscriptAsync(second.Id, theirs.Id, Said("乙的话"), token: Token);

        fixture.Scope.Activate(first.Id, first.Title);

        ConversationViewModel viewModel = Create(fixture, new HeldHistoryRunner(), new RecordingConfirm());

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Current = new ConversationChoice(second.Id, theirs.Title, theirs.Id, null, false);

        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.Equal(first.Id, fixture.Scope.ActiveWorkId);
        Assert.Equal(first.Id, viewModel.Current?.WorkId);
        Assert.Contains(viewModel.Messages, bubble => bubble.Body.Contains("甲的话", StringComparison.Ordinal));
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Body.Contains("乙的话", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANewConversationAlwaysLandsInTheActiveWorkWhateverNodeIsSelected()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        fixture.Scope.Activate(first.Id, first.Title);

        ConversationViewModel viewModel = Create(fixture, new HeldHistoryRunner(), new RecordingConfirm());

        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkNode other = viewModel.Catalog.Roots.OfType<WorkNode>().Single(node => node.Id == second.Id);

        viewModel.Catalog.Selection.Show(other, null);

        await viewModel.Catalog.NewConversationCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.Sessions.Rows(first.Id).Count);
        Assert.Single(fixture.Sessions.Rows(second.Id));
        Assert.Equal(first.Id, viewModel.Current?.WorkId);
    }

    private static ConversationRecord Said(string body)
    {
        return new ConversationRecord
        {
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u-" + body, Body = body },
                new ConversationNote { Kind = ConversationNoteKinds.Assistant, Id = "a-" + body, Body = "收到：" + body }
            ]
        };
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        IGenerationRunner runner,
        RecordingConfirm confirm)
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
            confirm,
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
