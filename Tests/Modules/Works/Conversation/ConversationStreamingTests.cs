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

public sealed class ScriptedRunner : IGenerationRunner
{
    public List<GenerationUpdate> Script { get; } = [];

    public Action? Peek { get; set; }

    public Action<int>? Tick { get; set; }

    public FixedClock? Clock { get; set; }

    public TimeSpan Step { get; set; }

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        Peek?.Invoke();

        for (int index = 0; index < Script.Count; index++)
        {
            token.ThrowIfCancellationRequested();

            if (Clock is { } clock && Step > TimeSpan.Zero)
            {
                clock.Advance(Step);
            }

            yield return Script[index];

            Tick?.Invoke(index);
        }

        await Task.CompletedTask;
    }

    public ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token)
    {
        return ValueTask.CompletedTask;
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

public sealed record RetryAttempt(bool Throws, IReadOnlyList<GenerationUpdate> Updates)
{
    public Exception? Failure { get; init; }

    public static RetryAttempt Fails(Exception? failure = null)
    {
        return new RetryAttempt(true, []) { Failure = failure };
    }

    public static RetryAttempt Empty()
    {
        return new RetryAttempt(false, [new GenerationUpdate.Completion(false, "stop")]);
    }

    public static RetryAttempt Answers(string body)
    {
        return new RetryAttempt(
            false,
            [new GenerationUpdate.Text(body), new GenerationUpdate.Completion(false, "stop")]);
    }
}

public sealed class RetryRunner : IGenerationRunner
{
    private readonly IReadOnlyList<RetryAttempt> _attempts;

    private int _calls;

    public RetryRunner(params RetryAttempt[] attempts)
    {
        _attempts = attempts;
    }

    public List<GenerationTurn> Seen { get; } = [];

    public List<string> Operations { get; } = [];

    public List<(string OperationId, bool Produced)> Concluded { get; } = [];

    public List<GenerationDiagnostic> Diagnostics { get; } = [];

    public ValueTask DiagnoseAsync(GenerationRequest request, GenerationDiagnostic diagnostic, CancellationToken token)
    {
        Diagnostics.Add(diagnostic);

        return ValueTask.CompletedTask;
    }

    public int Calls => _calls;

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        int index = Math.Min(_calls, _attempts.Count - 1);

        _calls++;

        Seen.Add(request.Turn);
        Operations.Add(request.OperationId);

        RetryAttempt attempt = _attempts[index];

        foreach (GenerationUpdate update in attempt.Updates)
        {
            token.ThrowIfCancellationRequested();

            yield return update;
        }

        if (attempt.Throws)
        {
            throw attempt.Failure ?? new InvalidOperationException("发送失败");
        }

        await Task.CompletedTask;
    }

    public ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token)
    {
        Concluded.Add((request.OperationId, produced));

        return ValueTask.CompletedTask;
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

public partial class ConversationStreamingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AWaitingTurnShowsASkeletonUntilTheFirstDeltaTakesItsPlace()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        List<ChatBubbleKind> waiting = [];

        runner.Peek = () => waiting.AddRange(viewModel.Messages.Select(bubble => bubble.Kind));

        runner.Script.Add(new GenerationUpdate.Text("好的"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal([ChatBubbleKind.User, ChatBubbleKind.Skeleton], waiting);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));
    }

    [Fact]
    public async Task TheSkeletonStaysNeutralUntilReasoningArrives()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        string waiting = string.Empty;
        string thinking = string.Empty;

        runner.Peek = () => waiting = viewModel.Messages[^1].Header;
        runner.Tick = index =>
        {
            if (index == 0)
            {
                thinking = viewModel.Messages[^1].Header;
            }
        };

        runner.Script.Add(new GenerationUpdate.Reasoning("先想一下"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(ChatText.StatusRunning, waiting);
        Assert.Equal(ChatText.StatusThinking, thinking);
    }

    [Fact]
    public async Task ATurnThatEndsWithoutSayingAnythingLeavesNoSkeletonBehind()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Skeleton);
        Assert.Single(viewModel.Messages, bubble => bubble.IsUser);
        ChatNotice notice = Assert.Single(viewModel.Messages.SelectMany(bubble => bubble.Notices));
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoReply)), notice.Body);
    }

    [Fact]
    public async Task AModelThatNeverReasonsOutLoudStillGetsAPanelThatSaysNoReasoningCameBack()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Text("第一句"));
        runner.Script.Add(new GenerationUpdate.Text("第二句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [ChatBubbleKind.User, ChatBubbleKind.Reasoning, ChatBubbleKind.Assistant],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = viewModel.Messages[1];

        Assert.False(panel.HadThinking);
        Assert.True(panel.WithheldThinking);
        Assert.Equal(ChatText.NoticeThoughtWithheld, Assert.Single(panel.Steps).Body);
        Assert.Equal("第一句第二句", viewModel.Messages[^1].Body);
    }

    [Fact]
    public async Task TheThinkingBubbleClosesItselfWhenTheAnswerStartsAndSaysHowLongItTook()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out FixedClock clock, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Clock = clock;
        runner.Step = TimeSpan.FromSeconds(2);

        runner.Script.Add(new GenerationUpdate.Reasoning("先想一下"));
        runner.Script.Add(new GenerationUpdate.Thought(4));
        runner.Script.Add(new GenerationUpdate.Text("答案"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble thinking = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.False(thinking.IsExpanded, "正文已经开始了思考还摊着，屏幕全被过程占满");
        Assert.Equal(ChatText.SummaryReasoned(4), thinking.Header);

        ChatStep note = Assert.Single(thinking.Steps);

        Assert.Equal(ChatText.Thought, note.Header);
        Assert.False(note.IsExpanded, "面板展开后思考正文还得自己点一下，和多轮一致");
        Assert.Equal("先想一下", note.Body);
    }

    [Fact]
    public async Task AModelThatOnlyThinksAndNeverAnswersStillGetsItsBubbleClosed()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out FixedClock clock, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Clock = clock;
        runner.Step = TimeSpan.FromSeconds(6);

        runner.Script.Add(new GenerationUpdate.Reasoning("想了很久"));
        runner.Script.Add(new GenerationUpdate.Thought(12));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble thinking = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.False(thinking.IsExpanded);
        Assert.Equal(ChatText.SummaryReasoned(12), thinking.Header);
    }

    [Fact]
    public async Task InterstitialNarrationFoldsSoOneTurnLeavesOnePanelAndOneAnswer()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out FixedClock clock, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Clock = clock;
        runner.Step = TimeSpan.FromSeconds(1);

        runner.Script.Add(new GenerationUpdate.Reasoning("先想") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Text("先答") { MessageId = "m1" });
        runner.Script.Add(new GenerationUpdate.Reasoning("再想") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Text("再答") { MessageId = "m2" });
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                ChatBubbleKind.User,
                ChatBubbleKind.Reasoning,
                ChatBubbleKind.Assistant
            ],
            viewModel.Messages.Select(bubble => bubble.Kind));

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        Assert.False(panel.IsExpanded);
        Assert.NotEqual(ChatText.Reasoning, panel.Header);
        Assert.Equal(3, panel.Steps.Count);
        Assert.All(panel.Steps, step => Assert.True(step.IsNote));
        Assert.Equal("先想", panel.Steps[0].Body);
        Assert.Equal("先答", panel.Steps[1].Body);
        Assert.Equal("再想", panel.Steps[2].Body);

        ChatBubble answer = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("再答", answer.Body);
    }

    [Fact]
    public async Task EachThinkingRoundGetsItsOwnDurationLabelNotAGenericOne()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out FixedClock clock, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Clock = clock;
        runner.Step = TimeSpan.FromSeconds(1);

        runner.Script.Add(new GenerationUpdate.Reasoning("先定位"));
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", GenerationTools.List, "query"));
        runner.Script.Add(new GenerationUpdate.Tool("call-1", string.Empty, "结果"));
        runner.Script.Add(new GenerationUpdate.Reasoning("再判断"));
        runner.Script.Add(new GenerationUpdate.Thought(1));
        runner.Script.Add(new GenerationUpdate.Text("答复"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "查一件事";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble panel = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep[] notes = [.. panel.Steps.Where(step => step.IsNote)];

        Assert.Equal(2, notes.Length);
        Assert.All(notes, note => Assert.Equal(ChatText.Thought, note.Header));
        Assert.All(notes, note => Assert.Equal(ChatText.SummarySeconds(note.Seconds), note.Suffix));
        Assert.All(notes, note => Assert.NotEqual(string.Empty, note.Suffix));
        Assert.Contains(panel.Steps, step => step.Kind == ChatStepKind.Tool);
    }

    [Fact]
    public async Task TwoSearchesInARowFoldIntoOneRowThatKeepsBothSetsOfKeywords()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], ["三省六部  https://example.com/song"]));
        runner.Script.Add(new GenerationUpdate.Search(["唐代兵制"], ["府兵  https://example.com/tang"]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "查两件事";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep searched = Assert.Single(activity.Steps, step => step.IsCall);

        Assert.True(searched.IsMerged);
        Assert.Equal(2, searched.Calls);
        Assert.Equal(ChatText.Searched, searched.Header);
        Assert.Contains("宋代官制", searched.Summary, StringComparison.Ordinal);
        Assert.Contains("唐代兵制", searched.Summary, StringComparison.Ordinal);

        Assert.Equal(2, searched.Parts.Count);
        Assert.Contains("https://example.com/song", searched.Parts[0].Body, StringComparison.Ordinal);
        Assert.Contains("https://example.com/tang", searched.Parts[1].Body, StringComparison.Ordinal);
        Assert.Contains("宋代官制", searched.Parts[0].Caption, StringComparison.Ordinal);

        Assert.Contains(ChatText.SummaryActed(2), activity.Header, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSameSearchArrivingTwiceStillFoldsIntoOneBubble()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], []));
        runner.Script.Add(new GenerationUpdate.Search(["宋代官制"], ["三省六部  https://example.com/song"]));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "查一件事";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble activity = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Reasoning);

        ChatStep folded = Assert.Single(activity.Steps, step => step.IsCall);

        Assert.Contains("https://example.com/song", folded.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAnswerIsRenderedWhileItArrivesAndTheUnfinishedParagraphStaysPlain()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out FixedClock clock, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Clock = clock;
        runner.Step = TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 1);

        runner.Script.Add(new GenerationUpdate.Text("# 第一章\n\n"));
        runner.Script.Add(new GenerationUpdate.Text("正文还没写完"));

        List<string> rendered = [];
        List<string> plain = [];

        runner.Tick = _ =>
        {
            ChatBubble? answering = viewModel.Messages
                .FirstOrDefault(bubble => bubble.Kind == ChatBubbleKind.Assistant);

            rendered.Add(answering?.Markdown ?? string.Empty);
            plain.Add(answering?.Tail ?? string.Empty);
        };

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, rendered[0]);
        Assert.Equal(string.Empty, plain[0]);

        Assert.Equal("# 第一章\n\n", rendered[1]);
        Assert.Equal("正文还没写完", plain[1]);

        ChatBubble answer = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("# 第一章\n\n正文还没写完", answer.Markdown);
        Assert.Equal(string.Empty, answer.Tail);
    }

    [Fact]
    public async Task CopyingABubbleHandsItsOwnTextToTheClipboard()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out RecordingClipboard clipboard);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Text("叶重霄一剑破云"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        viewModel.Draft = "写一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble answer = viewModel.Messages.Single(bubble => bubble.Kind == ChatBubbleKind.Assistant);

        await viewModel.CopyCommand.ExecuteAsync(answer);

        Assert.Equal(["叶重霄一剑破云"], clipboard.Texts);
        Assert.Equal(string.Empty, viewModel.Status);
    }

    [Fact]
    public async Task ACopyThatTheClipboardRefusedSaysSoInsteadOfGoingQuiet()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RecordingClipboard clipboard = new() { Fails = true };
        ScriptedRunner runner = new();

        ConversationViewModel viewModel = Create(fixture, runner, new RecordingModelChoices(), clipboard, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble spoken = new(ChatBubbleKind.User, fixture.Clock, body: "抄这一句");

        await viewModel.CopyCommand.ExecuteAsync(spoken);

        Assert.Equal(["抄这一句"], clipboard.Texts);
        Assert.Equal(ChatText.StatusCopyFailed, viewModel.Status);
    }

    [Fact]
    public async Task AnEmptyBubbleNeverReachesTheClipboardAtAll()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ScriptedRunner runner = new();
        ConversationViewModel viewModel = Create(fixture, runner, out _, out RecordingClipboard clipboard);

        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.CopyCommand.ExecuteAsync(null);
        await viewModel.CopyCommand.ExecuteAsync(new ChatBubble(ChatBubbleKind.Skeleton, fixture.Clock));

        Assert.Empty(clipboard.Texts);
    }

    [Fact]
    public async Task CopyingASelectionUsesTheSameClipboardAndLeavesWholeMessageCopyUnchanged()
    {
        using WorksFixture fixture = new();
        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, new ScriptedRunner(), out _, out RecordingClipboard clipboard);
        await viewModel.LoadCommand.ExecuteAsync(null);

        ChatBubble bubble = new(ChatBubbleKind.User, fixture.Clock, body: "叶重霄一剑破云");

        await viewModel.CopySelectionCommand.ExecuteAsync("一剑");
        await viewModel.CopyCommand.ExecuteAsync(bubble);
        await viewModel.CopySelectionCommand.ExecuteAsync(string.Empty);
        await viewModel.CopySelectionCommand.ExecuteAsync(null);

        Assert.Equal(["一剑", "叶重霄一剑破云"], clipboard.Texts);
    }

    [Fact]
    public async Task ASelectionCopyFailureUsesTheExistingPageStatus()
    {
        using WorksFixture fixture = new();
        await StartedAsync(fixture);

        RecordingClipboard clipboard = new() { Fails = true };
        ConversationViewModel viewModel = Create(fixture, new ScriptedRunner(), new RecordingModelChoices(), clipboard, out _);
        await viewModel.LoadCommand.ExecuteAsync(null);

        await viewModel.CopySelectionCommand.ExecuteAsync("所选的一段");

        Assert.Equal(["所选的一段"], clipboard.Texts);
        Assert.Equal(ChatText.StatusCopyFailed, viewModel.Status);
    }

    [Fact]
    public void TheConversationPageNoLongerCoversItselfWithABusyOverlay()
    {
        string page = File.ReadAllText(Path.Combine(
            SourceRoot(),
            "Modules",
            "Works",
            "Pages",
            "Conversation",
            "ConversationPage.xaml"));

        Assert.DoesNotContain("BusyOverlay", page, StringComparison.Ordinal);

        Assert.False(
            File.Exists(Path.Combine(SourceRoot(), "Framework", "UI", "Controls", "BusyOverlay.cs")),
            "遮罩已经没有调用方了，留着就是死代码");
    }

    [Fact]
    public async Task ASendThatFailsBeforeAnyOutputRetriesUntilAnAnswerLands()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Fails(new System.Net.Http.HttpRequestException("暂时无法连接")), RetryAttempt.Answers("续上了"));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble answer = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("续上了", answer.Body);

        Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.User);

        Assert.Equal(2, runner.Calls);

        Assert.Collection(
            runner.Seen,
            turn => Assert.IsType<GenerationTurn.Message>(turn),
            turn => Assert.IsType<GenerationTurn.Resume>(turn));
    }

    [Fact]
    public async Task 抓取触及旧保护标记时不会自动重启本轮()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(
            new RetryAttempt(
                false,
                [
                    new GenerationUpdate.Tool("call-1", "FetchSource", "query"),
                    new GenerationUpdate.Completion(false, "stop") { Exhausted = true }
                ]),
            RetryAttempt.Answers("原文已就位，拆书完成"));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "拆这本书";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.IsType<GenerationTurn.Message>(Assert.Single(runner.Seen));
        Assert.DoesNotContain(viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant && bubble.Body == "原文已就位，拆书完成");
        ChatNotice notice = Assert.Single(viewModel.Messages.SelectMany(bubble => bubble.Notices));
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), notice.Body);
    }

    [Fact]
    public async Task AnEmptyFirstAttemptRetriesAndKeepsWhateverTheRetryFinallySays()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Empty(), RetryAttempt.Answers("这次有话"));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble answer = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal("这次有话", answer.Body);

        Assert.Equal(2, runner.Calls);
    }

    [Fact]
    public async Task WhenEveryAttemptComesBackEmptyItGivesUpAndHandsTheDraftBack()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Empty());
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(3, runner.Calls);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal(WorkFeedback.Body(new(GenerationCause.NoReply)), viewModel.Status);

        Assert.Equal("写一段", viewModel.Draft);
    }

    [Fact]
    public async Task EveryRetryOfOneSendCarriesTheSameOperationIdSoItIsChargedOnce()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Empty());
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(3, runner.Calls);
        Assert.Equal(3, runner.Operations.Count);
        Assert.All(runner.Operations, one => Assert.False(string.IsNullOrWhiteSpace(one)));

        string first = runner.Operations[0];

        Assert.All(runner.Operations, one => Assert.Equal(first, one));
    }

    [Fact]
    public async Task ASendThatNeverAnswersIsConcludedOnceAsUnproducedAfterAllRetries()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Empty());
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(3, runner.Calls);

        (string operationId, bool produced) = Assert.Single(runner.Concluded);

        Assert.Equal(runner.Operations[0], operationId);
        Assert.False(produced);
    }

    [Fact]
    public async Task ARetryThatEventuallyAnswersIsConcludedOnceAsProducedUnderTheSameOperationId()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Empty(), RetryAttempt.Answers("写好了"));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(2, runner.Calls);
        Assert.Equal(runner.Operations[0], runner.Operations[1]);

        (string operationId, bool produced) = Assert.Single(runner.Concluded);

        Assert.Equal(runner.Operations[0], operationId);
        Assert.True(produced);
    }

    [Fact]
    public async Task TwoSeparateSendsEachCarryTheirOwnOperationId()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Answers("第一次"), RetryAttempt.Answers("第二次"));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "第一句";

        await viewModel.SendCommand.ExecuteAsync(null);

        viewModel.Draft = "第二句";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Equal(2, runner.Operations.Count);
        Assert.NotEqual(runner.Operations[0], runner.Operations[1]);
    }

    [Fact]
    public async Task AFailedTurnShowsAnErrorBubbleRightAwayInsteadOfGoingSilent()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(RetryAttempt.Fails());
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "写一段";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble issue = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, issue.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), Assert.Single(issue.Notices).Body);
        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);
    }

    [Fact]
    public async Task AToolCallFollowedByAFailureOnlySaysTheTurnFailed()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        RetryRunner runner = new(new RetryAttempt(
            true,
            [new GenerationUpdate.Tool("call-1", GenerationTools.List, "query")]));
        ConversationViewModel viewModel = Create(fixture, runner, out _);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "列一下角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble issue = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Issue);

        Assert.Equal(WorkFeedback.Title, issue.Header);
        Assert.Equal(WorkFeedback.Body(new(GenerationCause.Unknown)), Assert.Single(issue.Notices).Body);

        Assert.Equal(1, runner.Calls);
    }

    [Theory]
    [InlineData(GenerationCause.NoReply, 2)]
    [InlineData(GenerationCause.FirstResponseTimeout, 2)]
    [InlineData(GenerationCause.RequestTimeout, 2)]
    [InlineData(GenerationCause.NetworkFailure, 2)]
    [InlineData(GenerationCause.Unknown, 1)]
    [InlineData(GenerationCause.ToolCallLimit, 1)]
    [InlineData(GenerationCause.AuthorizationDenied, 1)]
    [InlineData(GenerationCause.ModelUnavailable, 1)]
    [InlineData(GenerationCause.OutputLimit, 1)]
    [InlineData(GenerationCause.ContentFiltered, 1)]
    [InlineData(GenerationCause.ModelIdleTimeout, 1)]
    public async Task 重试按实际结构化原因决策且将原因写入历史(GenerationCause cause, int calls)
    {
        using WorksFixture fixture = new();
        await StartedAsync(fixture);
        GenerationDiagnostic diagnostic = new(cause) { Limit = 600 };
        RetryRunner runner = new(new RetryAttempt(false,
            [new GenerationUpdate.Completion(false, "stop") { Stop = diagnostic }]), RetryAttempt.Answers("本次恢复"));
        using ConversationViewModel viewModel = Create(fixture, runner, out _);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Draft = "继续";
        await viewModel.SendCommand.ExecuteAsync(null);
        Assert.Equal(calls, runner.Calls);
        Assert.Contains(diagnostic, runner.Diagnostics);

        if (calls == 2)
        {
            Assert.Equal(diagnostic, Assert.IsType<GenerationTurn.Resume>(runner.Seen[1]).Previous);
            Assert.Contains(viewModel.Messages, message => message.Body == "本次恢复");
        }
        else
        {
            Assert.DoesNotContain(viewModel.Messages, message => message.Body == "本次恢复");
            Assert.Equal(WorkFeedback.Body(diagnostic), viewModel.Status);
        }
    }

    [Fact]
    public async Task 未知异常不自动重试且原文不进入显示或保存的原因()
    {
        using WorksFixture fixture = new();
        await StartedAsync(fixture);
        RetryRunner runner = new(RetryAttempt.Fails(new InvalidOperationException("api_key=secret-value")), RetryAttempt.Answers("不应重试"));
        using ConversationViewModel viewModel = Create(fixture, runner, out _);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Draft = "继续";
        await viewModel.SendCommand.ExecuteAsync(null);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(GenerationCause.Unknown, Assert.Single(runner.Diagnostics).Cause);
        Assert.DoesNotContain("secret-value", viewModel.Status, StringComparison.Ordinal);
        Assert.All(viewModel.Messages.SelectMany(message => message.Notices), notice =>
            Assert.DoesNotContain("secret-value", notice.Body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task 仅有工具失败事件而无结束原因时仍保存实际工具原因()
    {
        using WorksFixture fixture = new();
        await StartedAsync(fixture);
        GenerationDiagnostic diagnostic = new(GenerationCause.Prerequisite) { Tool = WorkDomains.ChapterKey, Detail = "缺少大纲" };
        RetryRunner runner = new(new RetryAttempt(false,
        [
            new GenerationUpdate.Diagnostic(diagnostic),
            new GenerationUpdate.Text("这次没有生成章节。"),
            new GenerationUpdate.Completion(false, "stop")
        ]));
        using ConversationViewModel viewModel = Create(fixture, runner, out _);
        await viewModel.LoadCommand.ExecuteAsync(null);
        viewModel.Draft = "生成章节";
        await viewModel.SendCommand.ExecuteAsync(null);
        Assert.Equal(1, runner.Calls);
        Assert.Equal(diagnostic, Assert.Single(runner.Diagnostics));
        Assert.Contains(viewModel.Messages.SelectMany(message => message.Notices), notice => notice.Body.Contains("缺少大纲", StringComparison.Ordinal));
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        IGenerationRunner runner,
        out FixedClock clock)
    {
        clock = new FixedClock();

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
            clock,
            NullLogger<ConversationViewModel>.Instance);
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        ScriptedRunner runner,
        out FixedClock clock,
        out RecordingClipboard clipboard)
    {
        clipboard = new RecordingClipboard();

        return Create(fixture, runner, new RecordingModelChoices(), clipboard, out clock);
    }

    private static ConversationViewModel Create(
        WorksFixture fixture,
        ScriptedRunner runner,
        RecordingModelChoices models,
        RecordingClipboard clipboard,
        out FixedClock clock)
    {
        clock = new FixedClock();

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
            clipboard,
            new RecordingDocumentPicker(),
            fixture.Gates,
            fixture.Prompts,
            new global::TY.Framework.Common.Helpers.Tokens.TokenCounter(),
            fixture.Planning,
            clock,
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
