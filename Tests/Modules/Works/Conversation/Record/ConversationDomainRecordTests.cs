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

public class ConversationDomainRecordTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void EveryDomainKeyReachesATranscriptPathWithoutThrowing()
    {
        using WorksFixture fixture = new();

        IReadOnlyList<string> keys =
        [
            .. WorkDomains.All
                .Where(row => row.Key != WorkDomains.ConversationKey)
                .Select(row => row.Key)
        ];

        Assert.Equal(13, keys.Count);

        foreach (string key in keys)
        {
            string path = fixture.Layout.TranscriptFile("Work-0001", key);

            Assert.Equal(key + WorkLayout.EntryExtension, Path.GetFileName(path));
        }
    }

    [Fact]
    public void TheTwoVolumeScopedDomainsTakeAVolumeIdentifierAndTheOthersRefuseIt()
    {
        using WorksFixture fixture = new();

        foreach (string key in new[] { WorkDomains.ChapterKey, WorkDomains.BlueprintKey })
        {
            string path = fixture.Layout.TranscriptFile("Work-0001", key, "Volume-0001");

            Assert.Equal(key + "-Volume-0001" + WorkLayout.EntryExtension, Path.GetFileName(path));
        }

        Assert.Throws<ArgumentException>(() =>
            fixture.Layout.TranscriptFile("Work-0001", WorkDomains.CharacterKey, "Volume-0001"));
    }

    [Fact]
    public void TheMainConversationStillRefusesAVolumeIdentifier()
    {
        using WorksFixture fixture = new();

        Assert.Throws<ArgumentException>(() =>
            fixture.Layout.TranscriptFile("Work-0001", "Conversation-0001", "Volume-0001"));

        Assert.Throws<ArgumentException>(() =>
            fixture.Layout.TranscriptFile("Work-0001", WorkDomains.ConversationKey));
    }

    [Fact]
    public async Task ADomainSnapshotLandsUnderTheSameFolderAsTheMainOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        Assert.True(await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.CharacterKey,
            Spoken("角色域问", "角色域答"),
            token: Token));

        string path = fixture.Layout.TranscriptFile(work.Id, WorkDomains.CharacterKey);

        Assert.True(File.Exists(path));

        Assert.Equal(
            fixture.Layout.TranscriptDirectory(work.Id),
            Path.GetDirectoryName(path));
    }

    [Fact]
    public async Task RenamingTheWorkDoesNotMoveTheDomainSnapshot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.OutlineKey,
            Spoken("大纲域问", "大纲域答"),
            token: Token);

        string before = fixture.Layout.TranscriptFile(work.Id, WorkDomains.OutlineKey);

        Assert.True(await fixture.Library.RenameAsync(work.Id, "改了名字的书", Token));

        Assert.Equal(before, fixture.Layout.TranscriptFile(work.Id, WorkDomains.OutlineKey));
        Assert.True(File.Exists(before));

        Assert.Equal(
            "大纲域答",
            fixture.Sessions.Transcript(work.Id, WorkDomains.OutlineKey).Notes[^1].Body);
    }

    [Fact]
    public async Task ABrokenDomainSessionIsRebuiltFromItsSnapshot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.CharacterKey,
            Spoken("角色域问", "角色域答"),
            token: Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.CharacterKey] = [];

        await Opened(viewModel, fixture, work, WorkDomains.CharacterKey);

        (string sessionKey, IReadOnlyList<GenerationMessage> messages) = Assert.Single(runner.Rebuilt);

        Assert.Equal(WorkDomains.CharacterKey, sessionKey);
        Assert.Equal(["角色域问", "角色域答"], messages.Select(message => message.Body));
    }

    [Fact]
    public async Task AHealthyDomainSessionIsNotRebuiltAndStillRendersFromHistory()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.PlotKey,
            Spoken("旧的问", "旧的答"),
            token: Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.PlotKey] =
        [
            new GenerationMessage(GenerationRoles.User, "活着的问"),
            new GenerationMessage(GenerationRoles.Assistant, "活着的答")
        ];

        await Opened(viewModel, fixture, work, WorkDomains.PlotKey);

        Assert.Empty(runner.Rebuilt);

        Assert.Contains(
            viewModel.Messages,
            bubble => bubble.Markdown.Contains("活着的答", StringComparison.Ordinal));
    }

    private const string Envelope =
        "```json\n{\"text\":\"那只手按在玻璃上。\\n\\n它敲门永远只敲三下。\", \"changes\":{\n\n\n  \"PlotPoints\":[]\n}}\n```";

    private const string Chapter = "那只手按在玻璃上。\n\n它敲门永远只敲三下。";

    [Fact]
    public async Task AProseSnapshotShowsOnlyTheChapterWhileTheRecordAndTheRebuildKeepTheWholeEnvelope()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.ManuscriptKey,
            Spoken("写第一章", Envelope),
            token: Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.ManuscriptKey] = [];

        await Opened(viewModel, fixture, work, WorkDomains.ManuscriptKey);

        ChatBubble answer = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal(Chapter, answer.Markdown);

        (_, IReadOnlyList<GenerationMessage> rebuilt) = Assert.Single(runner.Rebuilt);

        Assert.Equal(Envelope, rebuilt[^1].Body);
        Assert.Equal(Envelope, fixture.Sessions.Transcript(work.Id, WorkDomains.ManuscriptKey).Notes[^1].Body);
    }

    [Fact]
    public async Task AProseHistoryReplaysAsTheChapterAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.ManuscriptKey] =
        [
            new GenerationMessage(GenerationRoles.User, "写第一章"),
            new GenerationMessage(GenerationRoles.Assistant, Envelope)
        ];

        await Opened(viewModel, fixture, work, WorkDomains.ManuscriptKey);

        ChatBubble answer = Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);

        Assert.Equal(Chapter, answer.Markdown);
    }

    [Fact]
    public async Task AnEnvelopeWithAnEmptyChapterLeavesNoEmptyBubbleBehindOnEitherPath()
    {
        const string empty = "{\"text\":\"\", \"changes\":{\n\n\n  \"PlotPoints\":[]\n}}";

        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.ManuscriptKey,
            Spoken("写第一章", empty),
            token: Token);

        ConversationViewModel restored = Create(fixture, out RecordingRunner first);

        first.Sessions[WorkDomains.ManuscriptKey] = [];

        await Opened(restored, fixture, work, WorkDomains.ManuscriptKey);

        Assert.DoesNotContain(restored.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);

        ConversationViewModel replayed = Create(fixture, out RecordingRunner second);

        second.Sessions[WorkDomains.ManuscriptKey] =
        [
            new GenerationMessage(GenerationRoles.User, "写第一章"),
            new GenerationMessage(GenerationRoles.Assistant, empty)
        ];

        await Opened(replayed, fixture, work, WorkDomains.ManuscriptKey);

        Assert.DoesNotContain(replayed.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant);
    }

    [Fact]
    public async Task ADesignDomainReplyThatLooksLikeAnEnvelopeIsShownUntouched()
    {
        const string lookalike = "{\"text\":\"角色小传\",\"changes\":{}}";

        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.CharacterKey] =
        [
            new GenerationMessage(GenerationRoles.User, "写一个反派"),
            new GenerationMessage(GenerationRoles.Assistant, lookalike)
        ];

        await Opened(viewModel, fixture, work, WorkDomains.CharacterKey);

        Assert.Equal(
            lookalike,
            Assert.Single(viewModel.Messages, bubble => bubble.Kind == ChatBubbleKind.Assistant).Markdown);
    }

    [Fact]
    public async Task ADomainConversationStaysReadOnlyEvenWithASnapshotBehindIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.CharacterKey,
            Spoken("角色域问", "角色域答"),
            token: Token);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.CharacterKey] = [];

        await Opened(viewModel, fixture, work, WorkDomains.CharacterKey);

        Assert.True(viewModel.IsDomainConversation);
        Assert.False(viewModel.CanCompose);

        Assert.DoesNotContain(viewModel.Messages, bubble => bubble.CanDelete);

        Assert.False(fixture.Sessions.SaveTranscriptDraft(
            work.Id,
            WorkDomains.CharacterKey,
            "不该存下来的草稿",
            []));
    }

    [Fact]
    public async Task ClearingTheConversationsTakesEveryDomainSnapshotWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string sessionKey = fixture.Sessions.Rows(work.Id)[0].Id;

        await fixture.Sessions.SaveTranscriptAsync(work.Id, sessionKey, Spoken("主问", "主答"), token: Token);

        foreach (WorkDomainRow row in WorkDomains.All.Where(row => row.Key != WorkDomains.ConversationKey))
        {
            await fixture.Sessions.SaveTranscriptAsync(
                work.Id,
                row.Key,
                Spoken(row.Key + "问", row.Key + "答"),
                token: Token);
        }

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.ChapterKey,
            Spoken("按卷的问", "按卷的答"),
            "Volume-0001",
            Token);

        Assert.Equal(15, fixture.Layout.AllTranscriptFiles(work.Id).Count);

        await fixture.Sessions.DeleteTranscriptsAsync(work.Id, Token);

        Assert.Empty(fixture.Layout.AllTranscriptFiles(work.Id));

        Assert.Empty(fixture.Sessions.Transcript(work.Id, WorkDomains.CharacterKey).Notes);
        Assert.Empty(fixture.Sessions.Transcript(work.Id, sessionKey).Notes);
    }

    [Fact]
    public async Task ADomainTouchedByATurnGetsItsSnapshotWritten()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.CharacterKey] =
        [
            new GenerationMessage(GenerationRoles.User, "写一个反派法师"),
            new GenerationMessage(GenerationRoles.Assistant, "写好了")
        ];

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "沈砚")]));
        runner.Script.Add(new GenerationUpdate.Text("交给角色域了"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "生成一个反派法师";

        await viewModel.SendCommand.ExecuteAsync(null);

        ConversationRecord written = fixture.Sessions.Transcript(work.Id, WorkDomains.CharacterKey);

        Assert.Equal(ConversationRecord.FormatVersion, written.Version);

        Assert.Equal(
            ["写一个反派法师", "写好了"],
            written.Notes
                .Where(note => note.Kind is ConversationNoteKinds.User or ConversationNoteKinds.Assistant)
                .Select(note => note.Body));
    }

    [Fact]
    public async Task ADomainThatRanButWroteNothingStillGetsItsSnapshot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Sessions[WorkDomains.MaterialKey] =
        [
            new GenerationMessage(GenerationRoles.User, "找点素材"),
            new GenerationMessage(GenerationRoles.Assistant, "没找到合用的")
        ];

        runner.Script.Add(new GenerationUpdate.Tool("call-1", WorkDomains.MaterialKey, "素材：恐怖复苏"));
        runner.Script.Add(new GenerationUpdate.Text("素材域没产出"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "找点素材";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Contains(
            "没找到合用的",
            fixture.Sessions.Transcript(work.Id, WorkDomains.MaterialKey).Notes.Select(note => note.Body));
    }

    [Fact]
    public async Task ATurnThatTouchedNoDomainWritesNoDomainSnapshot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        runner.Script.Add(new GenerationUpdate.Text("就聊两句"));
        runner.Script.Add(new GenerationUpdate.Completion(false, "stop"));

        await viewModel.LoadCommand.ExecuteAsync(null);

        viewModel.Draft = "聊两句";

        await viewModel.SendCommand.ExecuteAsync(null);

        Assert.Single(fixture.Layout.AllTranscriptFiles(work.Id));
    }

    [Fact]
    public void AStrayFileInTheTranscriptFolderIsNotCountedAsASnapshot()
    {
        using WorksFixture fixture = new();

        string directory = fixture.Layout.TranscriptDirectory("Work-0001");

        Directory.CreateDirectory(directory);

        File.WriteAllText(Path.Combine(directory, "Nonsense.json"), "{}");
        File.WriteAllText(Path.Combine(directory, "Conversation-0001.json"), "{}");
        File.WriteAllText(Path.Combine(directory, WorkDomains.CharacterKey + ".json"), "{}");

        Assert.Equal(
            ["Character.json", "Conversation-0001.json"],
            fixture.Layout.AllTranscriptFiles("Work-0001")
                .Select(Path.GetFileName)
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task ADomainSessionThatBrokeHandsBackItsSnapshotToBeSalvaged()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        await fixture.Sessions.SaveTranscriptAsync(
            work.Id,
            WorkDomains.CharacterKey,
            Spoken("坏之前问的", "坏之前答的"),
            token: Token);

        IReadOnlyList<GenerationMessage> salvaged = await fixture.SessionStore.BrokeAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            Token);

        Assert.Equal(["坏之前问的", "坏之前答的"], salvaged.Select(message => message.Body));

        Assert.Equal(
            [GenerationRoles.User, GenerationRoles.Assistant],
            salvaged.Select(message => message.Role));
    }

    [Fact]
    public async Task ASnapshotFromANewerVersionIsNotHandedBackForSalvage()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        string path = fixture.Layout.TranscriptFile(work.Id, WorkDomains.CharacterKey);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        await File.WriteAllTextAsync(
            path,
            $$"""
            {
              "Version": {{ConversationRecord.FormatVersion + 1}},
              "Notes": [ { "Kind": "User", "Body": "来自新版的问" } ]
            }
            """,
            Token);

        Assert.Equal(
            ConversationFormat.Ahead,
            fixture.Sessions.Snapshot(work.Id, WorkDomains.CharacterKey).Format);

        Assert.Empty(await fixture.SessionStore.BrokeAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            Token));
    }

    [Fact]
    public async Task ADomainWithNoSnapshotHandsBackNothingToSalvage()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        Assert.Empty(await fixture.SessionStore.BrokeAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            Token));
    }

    private static ConversationRecord Spoken(string asked, string answered)
    {
        return new ConversationRecord
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.User,
                    Id = "d1",
                    Body = asked
                },
                new ConversationNote
                {
                    Kind = ConversationNoteKinds.Assistant,
                    Id = "d2",
                    Body = answered
                }
            ]
        };
    }

    private static async Task Opened(
        ConversationViewModel viewModel,
        WorksFixture fixture,
        WorkItem work,
        string domainKey)
    {
        await viewModel.LoadCommand.ExecuteAsync(null);

        WorkDomainRow row = WorkDomains.Find(domainKey)!;

        await viewModel.Catalog.OpenNodeCommand.ExecuteAsync(new WorkDomainNode(work.Id, row, []));

        _ = fixture;
    }

    [Fact]
    public async Task TheProseCardCarriesAPolishButtonThatRunsThePolishDomainWithoutTheMainModel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.ManuscriptKey,
            [new AgentEntryRef(WorkDomains.ManuscriptKey, "Chapter-0007", "第七章")]));

        viewModel.Draft = "写第七章";

        await viewModel.SendCommand.ExecuteAsync(null);

        ChatBubble card = Assert.Single(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Domain);

        ChatEntry entry = Assert.Single(card.Entries);

        Assert.True(entry.HasAction);
        Assert.Equal(WorksText.ActionPolishChapter, entry.ActionLabel);

        int before = runner.Requests.Count;
        int bubbles = viewModel.Messages.Count;

        runner.Script.Clear();
        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.PolishKey,
            [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0007", "第七章")]));

        await entry.ActCommand.ExecuteAsync(null);

        GenerationRequest polished = runner.Requests[before];

        Assert.Equal(WorkDomains.PolishKey, polished.TargetKey);
        Assert.Equal("Chapter-0007", Assert.Single(polished.EntryIds));
        Assert.Equal(GenerationModes.Plan, polished.ModeKey);
        Assert.Equal(work.Id, polished.WorkId);

        Assert.Equal(
            string.Empty,
            Assert.IsType<GenerationTurn.Message>(polished.Turn).Body);

        Assert.DoesNotContain(
            viewModel.Messages.Skip(bubbles),
            bubble => bubble.Kind == ChatBubbleKind.User);

        Assert.Contains(
            viewModel.Messages,
            bubble => bubble.Kind == ChatBubbleKind.Domain
                && bubble.Entries.Any(row => row.DomainKey == WorkDomains.PolishKey));
    }

    [Fact]
    public async Task OnlyTheProseCardCarriesThePolishButton()
    {
        using WorksFixture fixture = new();

        await StartedAsync(fixture);

        ConversationViewModel viewModel = Create(fixture, out RecordingRunner runner);

        await viewModel.LoadCommand.ExecuteAsync(null);

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.CharacterKey,
            [new AgentEntryRef(WorkDomains.CharacterKey, "Character-0001", "林昭")]));

        runner.Script.Add(new GenerationUpdate.Domain(
            WorkDomains.PolishKey,
            [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0007", "第七章")]));

        viewModel.Draft = "铺一个角色";

        await viewModel.SendCommand.ExecuteAsync(null);

        foreach (ChatBubble card in viewModel.Messages.Where(bubble => bubble.Kind == ChatBubbleKind.Domain))
        {
            Assert.All(card.Entries, entry => Assert.False(entry.HasAction));
        }
    }

    private static async Task<WorkItem> StartedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        return work;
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
