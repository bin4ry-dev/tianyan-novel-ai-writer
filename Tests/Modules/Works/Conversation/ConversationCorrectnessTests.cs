using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class GatedRunner : IGenerationRunner
{
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<GenerationUpdate> Early { get; } = [];

    public List<GenerationUpdate> Late { get; } = [];

    public Task Reached => _reached.Task;

    public bool Stopped { get; private set; }

    public void Open()
    {
        _opened.TrySetResult();
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        foreach (GenerationUpdate update in Early)
        {
            yield return update;
        }

        _reached.TrySetResult();

        await _opened.Task;

        Stopped = token.IsCancellationRequested;

        foreach (GenerationUpdate update in Late)
        {
            yield return update;
        }
    }

    public ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return ValueTask.FromResult(new GenerationHistory(true, []));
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
}

public class ConversationCorrectnessTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SwitchingWorksStopsTheRunAndKeepsItsLateUpdatesOutOfTheMessages()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(first.Id, first.Title);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        runner.Late.Add(new GenerationUpdate.Text("上一部作品的正文"));
        runner.Late.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "叶重霄")]));
        runner.Late.Add(new GenerationUpdate.Progress(1, 1, "第一章"));
        runner.Late.Add(new GenerationUpdate.Completion(false, "stop"));

        using ConversationViewModel viewModel = Create(fixture, runner);

        List<ChatBubble> arrived = Watch(viewModel);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        fixture.Scope.Activate(second.Id, second.Title);

        runner.Open();

        await sending;

        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.True(runner.Stopped, "切作品没有取消正在跑的生成");

        Assert.DoesNotContain(arrived, bubble => bubble.Kind == ChatBubbleKind.Domain);
        Assert.DoesNotContain(arrived, bubble => bubble.Kind == ChatBubbleKind.Progress);
        Assert.DoesNotContain(
            arrived,
            bubble => bubble.Body.Contains("上一部作品的正文", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SwitchingWorksIsNotReportedAsTheUserStoppingIt()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(first.Id, first.Title);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        using ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        fixture.Scope.Activate(second.Id, second.Title);

        runner.Open();

        await sending;

        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        Assert.NotEqual(ChatText.StatusCancelled, viewModel.Status);
        Assert.Equal(string.Empty, viewModel.Draft);
    }

    [Fact]
    public async Task StoppingKeepsTheSentenceInTheConversationRatherThanHandingItBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        runner.Late.Add(new GenerationUpdate.Completion(true, "cancelled"));

        using ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一个反派法师";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        Assert.Equal(string.Empty, viewModel.Draft);

        viewModel.StopCommand.Execute(null);

        runner.Open();

        await sending;

        Assert.Equal(string.Empty, viewModel.Draft);
        Assert.Single(viewModel.Messages, bubble => bubble.IsUser && bubble.Body == "写一个反派法师");
        Assert.Equal(ChatText.StatusCancelled, viewModel.Status);
        Assert.True(viewModel.CanCompose);
    }

    [Fact]
    public async Task AStoppedDomainCallSaysItWasStoppedInsteadOfClaimingItProducedNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        runner.Early.Add(new GenerationUpdate.Tool("call-1", WorkDomains.PolishKey, "query"));
        runner.Late.Add(new GenerationUpdate.Completion(true, "cancelled"));

        using ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "润色第一章";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        viewModel.StopCommand.Execute(null);

        runner.Open();

        await sending;

        ChatBubble notice = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Header == WorkFeedback.Title);

        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Cancelled)), notice.Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Header == WorksText.StatusDomainEmptyTitle);
        Assert.Equal(ChatText.StatusCancelled, viewModel.Status);
    }

    [Fact]
    public async Task StoppingAPlainToolRunAddsNoNoticeBeyondTheCancelledStatus()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        runner.Early.Add(new GenerationUpdate.Tool("call-1", "FetchSource", "query"));
        runner.Late.Add(new GenerationUpdate.Completion(true, "cancelled"));

        using ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Reached;

        viewModel.StopCommand.Execute(null);

        runner.Open();

        await sending;

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Header == WorksText.StatusRunStalledTitle);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Header == WorksText.StatusRunCancelledTitle);
        Assert.Equal(ChatText.StatusCancelled, viewModel.Status);
    }

    [Fact]
    public async Task ATurnThatRanToTheEndLeavesTheInputBoxAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        GatedRunner runner = new();

        runner.Late.Add(new GenerationUpdate.Text("好的"));
        runner.Late.Add(new GenerationUpdate.Completion(false, "stop"));
        runner.Open();

        using ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, viewModel.Draft);
        Assert.NotEqual(ChatText.StatusCancelled, viewModel.Status);
    }

    [Fact]
    public async Task ALostSessionRaisedOffTheInterfaceThreadStillLandsInTheConversation()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        await UIThread.RunAsync(async () =>
        {
            using ConversationViewModel viewModel = Create(fixture, new GatedRunner());

            UIThread.Watch(viewModel.Messages);

            await Task.Run(() => fixture.Sessions.Lost(WorkDomains.CharacterKey), Token);

            await Settled();

            ChatBubble lost = Assert.Single(
                viewModel.Messages,
                bubble => bubble.Kind == ChatBubbleKind.Issue);

            Assert.Equal(WorksText.StatusSessionLostTitle, lost.Header);
            Assert.Contains(WorkDomains.CharacterKey, lost.Body, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task ADisposedConversationStopsHearingAboutLostSessions()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        ConversationViewModel abandoned = Create(fixture, new GatedRunner());

        using ConversationViewModel kept = Create(fixture, new GatedRunner());

        abandoned.Dispose();

        fixture.Sessions.Lost(WorkDomains.CharacterKey);

        Assert.Empty(abandoned.Messages);
        Assert.Single(kept.Messages, bubble => bubble.Kind == ChatBubbleKind.Issue);
    }

    [Fact]
    public async Task ADisposedConversationStopsFollowingTheActiveWork()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(first.Id, first.Title);

        await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);

        ConversationViewModel abandoned = Create(fixture, new GatedRunner());

        await abandoned.LoadCommand.ExecuteAsync(null);

        abandoned.Dispose();

        fixture.Scope.Activate(second.Id, second.Title);

        Assert.Null(abandoned.ReloadCommand.ExecutionTask);
        Assert.Equal(first.Id, ((WorkNode)abandoned.Catalog.SelectedNode!).Id);

        fixture.Scope.Retitle(second.Id, "星海沉钟");

        WorkNode listed = abandoned.Catalog.Roots.OfType<WorkNode>().Single(node => node.Id == second.Id);

        Assert.Equal(second.Title, listed.Title);
    }

    private static List<ChatBubble> Watch(ConversationViewModel viewModel)
    {
        List<ChatBubble> arrived = [];

        viewModel.Messages.CollectionChanged += (_, args) =>
        {
            if (args.Action != NotifyCollectionChangedAction.Add || args.NewItems is null)
            {
                return;
            }

            arrived.AddRange(args.NewItems.OfType<ChatBubble>());
        };

        return arrived;
    }

    private static async Task Settled()
    {
        await Dispatcher.CurrentDispatcher
            .InvokeAsync(() => { }, DispatcherPriority.Background)
            .Task;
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
            new FixedClock(),
            NullLogger<ConversationViewModel>.Instance);
    }
}
