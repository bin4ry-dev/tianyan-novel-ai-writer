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

public sealed class ContinuingRunner : IGenerationRunner
{
    private readonly TaskCompletionSource _second = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int _rounds;

    public List<GenerationMessage> History { get; } = [];

    public Task Second => _second.Task;

    public bool Blocks { get; set; } = true;

    public async IAsyncEnumerable<GenerationUpdate> RunAsync(
        GenerationRequest request,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token)
    {
        int round = ++_rounds;

        if (round == 1)
        {
            yield return new GenerationUpdate.Tool("call-fetch", WorkFetchTool.ToolName, "找这本书");
            yield return new GenerationUpdate.Tool("call-fetch", string.Empty, "抓回来了");

            yield break;
        }

        _second.TrySetResult();

        while (Blocks)
        {
            await Task.Delay(1, token);
        }

        yield return new GenerationUpdate.Text("续跑说的话");
        yield return new GenerationUpdate.Completion(false, "stop");
    }

    public ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return ValueTask.FromResult(new GenerationHistory(true, [.. History]));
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

public class ConversationRestoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EachModelCallLeavesTheTurnOnDiskInsteadOfWaitingForTheWholeTurnToEnd()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        ContinuingRunner runner = new();

        ConversationViewModel viewModel = Create(fixture, runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "去抓这本书";

        Task sending = viewModel.SendCommand.ExecuteAsync(null);

        await runner.Second;

        ConversationSnapshot midway = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(
            "去抓这本书",
            Assert.Single(
                midway.Record.Notes,
                note => note.Kind == ConversationNoteKinds.User).Body);

        Assert.Equal(
            "抓回来了",
            Assert.Single(
                midway.Record.Notes
                    .Where(note => note.Kind == ConversationNoteKinds.Activity)
                    .SelectMany(note => note.Steps),
                step => step.Kind == ConversationStepKinds.Tool).Body);

        runner.Blocks = false;

        await sending;

        ConversationSnapshot settled = fixture.Sessions.Snapshot(work.Id, sessionKey);

        Assert.Equal(
            "续跑说的话",
            Assert.Single(
                settled.Record.Notes,
                note => note.Kind == ConversationNoteKinds.Assistant).Body);
    }

    [Fact]
    public async Task ARecordThatTrailsTheModelsHistoryGivesWayAndSaysSo()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "m1", "Body": "第一问" },
                { "Kind": "Assistant", "Id": "m2", "Body": "第一答" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "第一问") { Id = "m1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "第一答") { Id = "m2" });
        runner.History.Add(new GenerationMessage(GenerationRoles.User, "第二问") { Id = "m3" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "第二答") { Id = "m4" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.NoticeTranscriptBehind, viewModel.Status);

        Assert.Equal(
            ["第一问", "第一答", "第二问", "第二答"],
            viewModel.Messages
                .Where(bubble => bubble.Kind is ChatBubbleKind.User or ChatBubbleKind.Assistant)
                .Select(bubble => bubble.Body));
    }

    [Fact]
    public async Task ARecordThatLinesUpWithTheModelsHistoryIsUsedWithoutASecondThought()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "m1", "Body": "只问一句" },
                { "Kind": "Assistant", "Id": "m2", "Body": "只答一句" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "只问一句") { Id = "m1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "只答一句") { Id = "m2" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.NotEqual(WorksText.NoticeTranscriptBehind, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptDrift, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptAhead, viewModel.Status);

        Assert.Equal(["只问一句", "只答一句"], viewModel.Messages.Select(bubble => bubble.Body));
    }

    [Fact]
    public async Task ARecordThatCannotBeLinedUpAtAllIsUsedButNotPassedOffAsSettled()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "x1", "Body": "只在记录里的问" },
                { "Kind": "Assistant", "Id": "x2", "Body": "只在记录里的答" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "会话记得的问") { Id = "m1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "会话记得的答") { Id = "m2" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.NoticeTranscriptDrift, viewModel.Status);

        Assert.Equal(
            ["只在记录里的问", "只在记录里的答"],
            viewModel.Messages.Select(bubble => bubble.Body));
    }

    [Fact]
    public async Task ARecordFromANewerVersionStepsAsideForTheModelsHistoryAndSaysSo()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion + 1}},
              "Notes": [ { "Kind": "User", "Id": "m1", "Body": "新版本写的" } ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "会话记得的问") { Id = "m1" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksText.NoticeTranscriptAhead, viewModel.Status);
        Assert.Equal("会话记得的问", Assert.Single(viewModel.Messages).Body);
    }

    [Fact]
    public async Task AnOlderFormatRecordThatLinesUpIsUsedQuietlyAndNotTakenForAnEmptyOne()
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
                { "Kind": "User", "Id": "m1", "Body": "旧格式的问" },
                { "Kind": "Assistant", "Id": "m2", "Body": "旧格式的答" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.History.Add(new GenerationMessage(GenerationRoles.User, "旧格式的问") { Id = "m1" });
        runner.History.Add(new GenerationMessage(GenerationRoles.Assistant, "旧格式的答") { Id = "m2" });

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(["旧格式的问", "旧格式的答"], viewModel.Messages.Select(bubble => bubble.Body));

        Assert.NotEqual(WorksText.NoticeTranscriptAhead, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptBehind, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptDrift, viewModel.Status);
    }

    [Fact]
    public void AnEmptyRecordLeavesTheModelsHistoryInCharge()
    {
        ConversationVerdict verdict = ConversationPriority.Judge(
            ConversationSnapshot.Blank(),
            new GenerationHistory(true, [new GenerationMessage(GenerationRoles.User, "会话里的问")]));

        Assert.Equal(ConversationSource.History, verdict.Source);
        Assert.Equal(string.Empty, verdict.Notice);
    }

    [Fact]
    public void WithNoSessionToCompareAgainstTheRecordIsUsedQuietly()
    {
        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes = [new ConversationNote { Kind = ConversationNoteKinds.User, Id = "m1", Body = "记录里的问" }]
        };

        ConversationVerdict verdict = ConversationPriority.Judge(
            new ConversationSnapshot(record, ConversationFormat.Current),
            GenerationHistory.Unavailable);

        Assert.Equal(ConversationSource.Transcript, verdict.Source);
        Assert.Equal(string.Empty, verdict.Notice);
    }

    [Fact]
    public void ATurnThatEndedOnToolsWithNoReplyStaysWithTheRecordInsteadOfTheModelHistory()
    {
        ConversationRecord record = new()
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u1", Body = "拆这本书" },
                new ConversationNote { Kind = ConversationNoteKinds.Assistant, Id = "a1", Body = "定位到了" },
                new ConversationNote { Kind = ConversationNoteKinds.User, Id = "u2", Body = "确认" }
            ]
        };

        GenerationHistory history = new(
            true,
            [
                new GenerationMessage(GenerationRoles.User, "拆这本书") { Id = "u1" },
                new GenerationMessage(GenerationRoles.Assistant, "定位到了") { Id = "a1" },
                new GenerationMessage(GenerationRoles.User, "确认") { Id = "u2" },
                new GenerationMessage(GenerationRoles.Assistant, string.Empty) { Id = "a2" }
            ]);

        ConversationVerdict verdict = ConversationPriority.Judge(
            new ConversationSnapshot(record, ConversationFormat.Current),
            history);

        Assert.Equal(ConversationSource.Transcript, verdict.Source);
        Assert.Equal(string.Empty, verdict.Notice);
    }

    [Fact]
    public async Task AModelHistoryThatForgotTheLastTurnGetsItBackFromTheRecord()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "u1", "Body": "第一问" },
                { "Kind": "Assistant", "Id": "a1", "Body": "第一答" },
                { "Kind": "User", "Id": "", "Body": "重新生成第一章" },
                { "Kind": "Assistant", "Id": "", "Body": "已经重新生成" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "第一问") { Id = "u1" },
            new GenerationMessage(GenerationRoles.Assistant, "第一答") { Id = "a1" }
        ];

        await viewModel.LoadCommand.ExecuteAsync(null);

        (string mended, IReadOnlyList<GenerationMessage> messages) = Assert.Single(runner.Mended);

        Assert.Equal(sessionKey, mended);
        Assert.Equal(["重新生成第一章", "已经重新生成"], messages.Select(message => message.Body));

        Assert.Empty(runner.Rebuilt);

        Assert.Equal(
            ["第一问", "第一答", "重新生成第一章", "已经重新生成"],
            runner.Sessions[sessionKey].Select(message => message.Body));
    }

    [Fact]
    public async Task AModelHistoryThatMatchesTheRecordIsLeftAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "u1", "Body": "第一问" },
                { "Kind": "Assistant", "Id": "a1", "Body": "第一答" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "第一问") { Id = "u1" },
            new GenerationMessage(GenerationRoles.Assistant, "第一答") { Id = "a1" }
        ];

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Empty(runner.Mended);
        Assert.Empty(runner.Rebuilt);
    }

    [Fact]
    public async Task TheFieldRecordWithAStolenIdentityAndALostTurnIsPutRightOnTheWayIn()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "u-one", "Body": "拆这本" },
                { "Kind": "Assistant", "Id": "", "Body": "计划已全部跑完" },
                { "Kind": "User", "Id": "mode-one", "Body": "生成第一章" },
                { "Kind": "Assistant", "Id": "a-recap", "Body": "第一章没能生成" },
                { "Kind": "User", "Id": "u-two", "Body": "已经打包过了，现在生成第一章" },
                { "Kind": "Domain", "DomainKey": "Manuscript", "Entries": [] },
                { "Kind": "User", "Id": "mode-two", "Body": "现在生成第一章" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "拆这本") { Id = "u-one" },
            new GenerationMessage(GenerationRoles.Assistant, "计划已全部跑完") { Id = "a-recap" },
            new GenerationMessage(GenerationRoles.User, "生成第一章") { Id = "u-two" },
            new GenerationMessage(GenerationRoles.Assistant, "第一章没能生成") { Id = "a-fail" },
            new GenerationMessage(GenerationRoles.User, "现在生成第一章") { Id = "u-three" }
        ];

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.NotEqual(WorksText.NoticeTranscriptCarries, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptBehind, viewModel.Status);
        Assert.NotEqual(WorksText.NoticeTranscriptDrift, viewModel.Status);

        GenerationGap gap = Assert.Single(runner.Gaps);

        Assert.Equal("u-three", gap.BeforeId);
        Assert.Equal("已经打包过了，现在生成第一章", Assert.Single(gap.Messages).Body);

        Assert.Equal(
            ["拆这本", "计划已全部跑完", "生成第一章", "第一章没能生成", "已经打包过了，现在生成第一章", "现在生成第一章"],
            runner.Sessions[sessionKey].Select(message => message.Body));

        ConversationRecord healed = fixture.Sessions.Transcript(work.Id, sessionKey);

        Assert.Equal(
            ["u-one", "a-recap", "u-two", "a-fail", "u-three"],
            healed.Notes
                .Where(note => note.Kind == ConversationNoteKinds.User
                    || note.Kind == ConversationNoteKinds.Assistant)
                .Where(note => note.Body != "已经打包过了，现在生成第一章")
                .Select(note => note.Id));

        Assert.NotEmpty(
            Assert.Single(healed.Notes, note => note.Body == "已经打包过了，现在生成第一章").Id);
    }

    [Fact]
    public async Task ReopeningTheMendedRecordASecondTimeAsksForNothingFurther()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "u-one", "Body": "第一问" },
                { "Kind": "Assistant", "Id": "a-one", "Body": "第一答" },
                { "Kind": "User", "Id": "", "Body": "缺的那一问" },
                { "Kind": "User", "Id": "u-two", "Body": "第二问" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "第一问") { Id = "u-one" },
            new GenerationMessage(GenerationRoles.Assistant, "第一答") { Id = "a-one" },
            new GenerationMessage(GenerationRoles.User, "第二问") { Id = "u-two" }
        ];

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Single(runner.Gaps);

        runner.Gaps.Clear();
        runner.Mended.Clear();

        await viewModel.OpenCommand.ExecuteAsync(null);

        Assert.Empty(runner.Gaps);
        Assert.Empty(runner.Mended);
        Assert.Empty(runner.Rebuilt);
    }

    [Fact]
    public async Task ATurnMendedBackIsAlsoOnThePageWhenThePageIsDrawnFromTheModelHistory()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await WriteRawAsync(
            fixture,
            work.Id,
            sessionKey,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion}},
              "Notes": [
                { "Kind": "User", "Id": "u-one", "Body": "第一问" },
                { "Kind": "User", "Id": "", "Body": "缺的那一问" },
                { "Kind": "User", "Id": "u-two", "Body": "第二问" }
              ]
            }
            """);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[sessionKey] =
        [
            new GenerationMessage(GenerationRoles.User, "第一问") { Id = "u-one" },
            new GenerationMessage(GenerationRoles.User, "第二问") { Id = "u-two" },
            new GenerationMessage(GenerationRoles.Assistant, "记录没赶上的答") { Id = "a-two" }
        ];

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Single(runner.Gaps);

        Assert.Equal(
            ["第一问", "缺的那一问", "第二问", "记录没赶上的答"],
            viewModel.Messages
                .Where(bubble => bubble.Kind is ChatBubbleKind.User or ChatBubbleKind.Assistant)
                .Select(bubble => bubble.Body));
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
