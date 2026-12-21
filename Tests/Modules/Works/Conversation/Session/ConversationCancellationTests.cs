using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Data.Defaults;
using global::TY.Framework.UI.Trees;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI.Dialogs;
using global::TY.Tests.Framework.UI.Shell;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public sealed class HeldRestoreRunner : IGenerationRunner
{
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Entered => _entered.Task;

    public bool Holds { get; private set; }

    public Exception? Fails { get; set; }

    public int Asked { get; private set; }

    public void Hold()
    {
        Holds = true;
    }

    public void Release()
    {
        _release.TrySetResult();
    }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        await Task.CompletedTask;

        yield break;
    }

    public async ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        Asked++;

        if (Fails is { } planned)
        {
            throw planned;
        }

        if (!Holds)
        {
            return new GenerationHistory(true, []);
        }

        Holds = false;

        _entered.TrySetResult();

        await _release.Task.WaitAsync(token);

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
        return ValueTask.FromResult(true);
    }
}

public class ConversationCancellationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ReopeningWhileTheFirstRestoreIsStillRunningConsumesTheCancellationInTheCommand()
    {
        using WorksFixture fixture = new();

        HeldRestoreRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner);

        await StartedAsync(fixture, viewModel);

        int loaded = runner.Asked;

        runner.Hold();

        Task first = viewModel.OpenCommand.ExecuteAsync(null);

        await runner.Entered;

        Task second = viewModel.OpenCommand.ExecuteAsync(null);

        runner.Release();

        await second;

        try
        {
            await first;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(TaskStatus.RanToCompletion, first.Status);
        Assert.Equal(TaskStatus.RanToCompletion, second.Status);
        Assert.Equal(loaded + 2, runner.Asked);
    }

    [Fact]
    public async Task SwitchingToAnotherNodeWhileTheFirstOneIsStillRestoringNeverFaultsTheCommand()
    {
        using WorksFixture fixture = new();

        HeldRestoreRunner runner = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        ConversationRow opened = await fixture.Sessions.CreateAsync(
            work.Id,
            "甲",
            string.Empty,
            string.Empty,
            Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        ConversationRow other = await fixture.Sessions.CreateAsync(
            work.Id,
            "乙",
            string.Empty,
            string.Empty,
            Token);

        ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        IReadOnlyList<WorkSessionNode> nodes = await SessionsAsync(viewModel);

        runner.Hold();

        Task first = viewModel.Catalog.OpenNodeCommand.ExecuteAsync(
            nodes.Single(node => node.SessionKey == opened.Id));

        await runner.Entered;

        Task second = viewModel.Catalog.OpenNodeCommand.ExecuteAsync(
            nodes.Single(node => node.SessionKey == other.Id));

        runner.Release();

        await second;

        try
        {
            await first;
        }
        catch (OperationCanceledException)
        {
        }

        Assert.Equal(TaskStatus.RanToCompletion, first.Status);
        Assert.Equal(TaskStatus.RanToCompletion, second.Status);
        Assert.Equal(other.Id, viewModel.Current!.SessionKey);
    }

    [Fact]
    public async Task ARealFailureDuringTheRestoreStillComesOutInsteadOfBeingSwallowedWithTheCancellation()
    {
        using WorksFixture fixture = new();

        HeldRestoreRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner);

        await StartedAsync(fixture, viewModel);

        runner.Fails = new InvalidOperationException("会话读坏了");

        InvalidOperationException surfaced = await Assert.ThrowsAsync<InvalidOperationException>(
            () => viewModel.OpenCommand.ExecuteAsync(null));

        Assert.Equal("会话读坏了", surfaced.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("退出前写了一半")]
    public async Task 全选清理后重新读取作品再退出仍能保存对话(string draft)
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            RecordingConfirm confirm = new();
            using ConversationViewModel viewModel = Create(fixture, new RecordingRunner(), confirm);
            WorkItem work = await StartedAsync(fixture, viewModel);
            string session = viewModel.Current!.SessionKey;
            string[] sessions = [.. fixture.Sessions.Rows(work.Id).Select(row => row.Id)];
            Assert.Contains(session, sessions);
            viewModel.Draft = draft;
            DefaultsPurge purge = new(fixture.Paths, NullLogger<DefaultsPurge>.Instance);

            await purge.PurgeAsync(purge.Areas().Select(area => area.Key).ToHashSet(), null, Token);
            fixture.Storage.Forget();

            Assert.NotNull(fixture.Storage.ReadRecord(work.Id));
            Assert.Equal(sessions, fixture.Sessions.Rows(work.Id).Select(row => row.Id));
            Assert.True(await viewModel.StopAsync(Token));
            viewModel.Dispose();
            Assert.Empty(confirm.Asked);
            Assert.Equal(draft, fixture.Sessions.Transcript(work.Id, session).Draft);
        });
    }

    [Fact]
    public async Task 草稿保存失败取消退出并允许修改后重试且只释放一次()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            RecordingConfirm confirm = new();
            using ConversationViewModel viewModel = Create(fixture, new RecordingRunner(), confirm);
            WorkItem work = await StartedAsync(fixture, viewModel);
            string session = viewModel.Current!.SessionKey;
            Assert.True(fixture.Sessions.SaveTranscriptDraft(work.Id, session, "上次已保存", []));
            viewModel.Draft = "尚未保存的修改";
            viewModel.References.Add(new GenerationReference(WorkDomains.CharacterKey, "Character-0001", "甲"));
            int releases = 0;
            global::TY.Framework.UI.Shell.ShellShutdown shutdown = new([
                new AppShutdownStep(100, TryStop: viewModel.StopAsync),
                new AppShutdownStep(200, _ =>
                {
                    releases++;

                    return Task.CompletedTask;
                })
            ], NullLogger<global::TY.Framework.UI.Shell.ShellShutdown>.Instance);

            fixture.Store.FailWrites = true;

            try
            {
                Assert.False(await shutdown.StopAsync(Token));
                Assert.False(shutdown.IsReady);
                Assert.Equal(0, releases);
                Assert.Equal(WorksText.StatusDraftSaveFailed, viewModel.Status);
                Assert.Equal(WorksText.StatusDraftSaveFailed, Assert.Single(confirm.Asked).Message);
                Assert.Equal("尚未保存的修改", viewModel.Draft);
                Assert.Equal("上次已保存", fixture.Sessions.Transcript(work.Id, session).Draft);
            }
            finally
            {
                fixture.Store.FailWrites = false;
            }

            viewModel.Draft = "重试前继续修改";

            Assert.True(await shutdown.StopAsync(Token));
            Assert.True(await shutdown.StopAsync(Token));
            viewModel.Dispose();
            Assert.Equal(1, releases);
            ConversationRecord stored = fixture.Sessions.Transcript(work.Id, session);
            Assert.Equal("重试前继续修改", stored.Draft);
            Assert.Equal("甲", Assert.Single(stored.DraftReferences).Title);
        });
    }

    [Fact]
    public async Task 保存失败取消退出后仍能发送对话()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            RecordingRunner runner = new();
            using ConversationViewModel viewModel = Create(fixture, runner);
            await StartedAsync(fixture, viewModel);
            viewModel.Draft = "退出取消后继续生成";
            fixture.Store.FailWrites = true;

            try
            {
                Assert.False(await viewModel.StopAsync(Token));
            }
            finally
            {
                fixture.Store.FailWrites = false;
            }

            await viewModel.SendCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(5), Token);

            Assert.NotEmpty(runner.Requests);
            Assert.True(await viewModel.StopAsync(Token));
        });
    }

    [Fact]
    public async Task ShutdownWaitsForTheWholeTurnAndItsConclusionBeforeDisposingTheViewModel()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RecordingRunner runner = new()
            {
                Blocks = true,
                During = () =>
                {
                    entered.TrySetResult();

                    return release.Task;
                }
            };
            using ConversationViewModel viewModel = Create(fixture, runner);
            await StartedAsync(fixture, viewModel);
            viewModel.Draft = "待生成的正文";
            Task sending = viewModel.SendCommand.ExecuteAsync(null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            Task stopping = viewModel.StopAsync(Token);

            try
            {
                Assert.False(stopping.IsCompleted);
                Assert.True(fixture.Scope.Holds(viewModel.Current!.WorkId));
                await System.Windows.Threading.Dispatcher.Yield();
            }
            finally
            {
                release.TrySetResult();
            }

            await Task.WhenAll(sending, stopping).WaitAsync(TimeSpan.FromSeconds(5), Token);
            Assert.False(viewModel.IsRunning);
            Assert.False(fixture.Scope.HoldsAny());
            Assert.Single(runner.Concluded);
            viewModel.Draft = "退出后不应发送";
            await viewModel.SendCommand.ExecuteAsync(null);
            Assert.Single(runner.Requests);
        });
    }

    [Fact]
    public async Task ShutdownKeepsLateWrittenResultsBeforeConcludingTheOperation()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();
            TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            RecordingRunner runner = new()
            {
                Blocks = true,
                During = () =>
                {
                    entered.TrySetResult();

                    return Task.CompletedTask;
                }
            };
            runner.Trailing.Add(new GenerationUpdate.Domain(WorkDomains.CharacterKey,
                [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "已保存角色")]));
            runner.Trailing.Add(new GenerationUpdate.Completion(true, string.Empty));
            using ConversationViewModel viewModel = Create(fixture, runner);
            await StartedAsync(fixture, viewModel);
            viewModel.Draft = "写一个角色";
            Task sending = viewModel.SendCommand.ExecuteAsync(null);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            await viewModel.StopAsync(Token).WaitAsync(TimeSpan.FromSeconds(5), Token);
            await sending;
            Assert.True(Assert.Single(runner.Concluded).Produced);
            Assert.Single(runner.Requests);
            Assert.False(fixture.Scope.HoldsAny());
        });
    }

    private static async Task<IReadOnlyList<WorkSessionNode>> SessionsAsync(ConversationViewModel viewModel)
    {
        WorkNode root = (WorkNode)viewModel.Catalog.Roots[0];

        await root.EnsureChildrenAsync(Token);

        return [.. root.Children.OfType<WorkSessionNode>()];
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture, ConversationViewModel viewModel)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await (viewModel.ReloadCommand.ExecutionTask ?? Task.CompletedTask);

        return work;
    }

    private static ConversationViewModel Create(WorksFixture fixture, IGenerationRunner runner, RecordingConfirm? confirm = null)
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
}
