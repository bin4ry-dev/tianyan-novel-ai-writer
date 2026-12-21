using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationDraftsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task QueuedDraftsUseTheirCapturedOwnerAndReferencesAndTheLatestWriteWins()
    {
        using WorksFixture fixture = new();
        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        ConversationRow a = await fixture.Sessions.CreateAsync(first.Id, "甲", string.Empty, string.Empty, Token);
        ConversationRow b = await fixture.Sessions.CreateAsync(second.Id, "乙", string.Empty, string.Empty, Token);
        ConversationDrafts drafts = Create(fixture);
        ConversationDraftReference reference = new() { DomainKey = WorkDomains.CharacterKey, EntryId = "Character-0001", Title = "林昭" };

        drafts.Queue(first.Id, a.Id, "旧草稿", [reference]);
        reference.Title = "不能写进去";
        drafts.Queue(second.Id, b.Id, "另一本书", []);
        drafts.Queue(first.Id, a.Id, "新草稿", [new ConversationDraftReference { DomainKey = reference.DomainKey, EntryId = reference.EntryId, Title = "林昭" }]);

        await drafts.WaitAsync(Token);

        Assert.False(drafts.HasFailures);
        Assert.Equal("新草稿", fixture.Sessions.Transcript(first.Id, a.Id).Draft);
        Assert.Equal("林昭", Assert.Single(fixture.Sessions.Transcript(first.Id, a.Id).DraftReferences).Title);
        Assert.Equal("另一本书", fixture.Sessions.Transcript(second.Id, b.Id).Draft);
        Assert.False(fixture.Scope.HoldsAny());
    }

    [Fact]
    public async Task SavingAHeldTranscriptLeavesTheUiResponsiveAndHoldsTheWorkUntilWritten()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        ConversationDrafts drafts = Create(fixture);
        string path = fixture.Layout.TranscriptFile(work.Id, session.Id);
        TaskCompletionSource<int> entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();

        fixture.Store.AfterRead = file =>
        {
            if (file == path)
            {
                entered.TrySetResult(Environment.CurrentManagedThreadId);
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "草稿写入未获释放");
            }
        };

        try
        {
            await UIThread.RunAsync(async () =>
            {
                int ui = Environment.CurrentManagedThreadId;

                drafts.Queue(work.Id, session.Id, "写到一半", []);

                int writer = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

                Assert.NotEqual(ui, writer);
                Assert.False(drafts.WaitAsync(Token).IsCompleted);
                Assert.True(fixture.Scope.Holds(work.Id));
                Assert.False(fixture.Scope.TryRetire(work.Id));

                release.Set();

                await drafts.WaitAsync(Token);
            });
        }
        finally
        {
            release.Set();
            await drafts.WaitAsync(Token);
            fixture.Store.AfterRead = null;
        }

        Assert.True(drafts.TryFlush());

        Assert.Equal("写到一半", fixture.Sessions.Transcript(work.Id, session.Id).Draft);
        Assert.False(fixture.Scope.HoldsAny());
    }

    [Fact]
    public async Task FailedDraftsStayInMemoryAndFlushRetriesThemWithoutLosingTheOldFile()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        ConversationDrafts drafts = Create(fixture);

        fixture.Sessions.SaveTranscriptDraft(work.Id, session.Id, "已保存", []);
        fixture.Store.FailWrites = true;

        drafts.Queue(work.Id, session.Id, "尚未保存", []);
        await drafts.WaitAsync(Token);

        Assert.True(drafts.HasFailures);
        Assert.Equal("已保存", fixture.Sessions.Transcript(work.Id, session.Id).Draft);

        ConversationRecord restored = new();

        drafts.Overlay(work.Id, session.Id, restored);

        Assert.Equal("尚未保存", restored.Draft);
        Assert.False(drafts.TryFlush());
        Assert.True(drafts.HasFailures);

        fixture.Store.FailWrites = false;
        Assert.True(drafts.TryFlush());

        Assert.False(drafts.HasFailures);
        Assert.Equal("尚未保存", fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    [Fact]
    public async Task 作品目录消失时不重新建目录且保留真实未保存内容()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        using ConversationDrafts drafts = Create(fixture);
        string directory = fixture.Layout.WorkDirectory(work.Id);
        string moved = directory + "-暂移";

        Directory.Move(directory, moved);
        drafts.Queue(work.Id, session.Id, string.Empty, []);

        Assert.True(drafts.TryFlush());
        Assert.False(Directory.Exists(directory));

        drafts.Queue(work.Id, session.Id, "保留这段话", []);

        Assert.False(drafts.TryFlush());
        Assert.False(Directory.Exists(directory));

        Directory.Move(moved, directory);

        Assert.True(drafts.TryFlush());
        Assert.Equal("保留这段话", fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    [Fact]
    public async Task 只剩作品目录时不靠缓存重建对话且保留未保存的引用()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        using ConversationDrafts drafts = Create(fixture);
        string record = fixture.Layout.WorkFile(work.Id);
        string moved = record + ".暂移";
        ConversationDraftReference reference = new() { DomainKey = WorkDomains.CharacterKey, EntryId = "Character-0001", Title = "甲" };

        File.Move(record, moved);
        drafts.Queue(work.Id, session.Id, string.Empty, [reference]);

        Assert.False(drafts.TryFlush());
        Assert.False(File.Exists(fixture.Layout.TranscriptFile(work.Id, session.Id)));

        File.Move(moved, record);

        Assert.True(drafts.TryFlush());
        Assert.Equal("甲", Assert.Single(fixture.Sessions.Transcript(work.Id, session.Id).DraftReferences).Title);
    }

    [Fact]
    public async Task 清空输入框后仍可清除已保存的旧草稿和引用()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        using ConversationDrafts drafts = Create(fixture);
        ConversationDraftReference reference = new() { DomainKey = WorkDomains.CharacterKey, EntryId = "Character-0001", Title = "甲" };

        Assert.True(fixture.Sessions.SaveTranscriptDraft(work.Id, session.Id, "之前保存的文字", [reference]));
        drafts.Queue(work.Id, session.Id, string.Empty, []);

        Assert.True(drafts.TryFlush());
        ConversationRecord stored = fixture.Sessions.Transcript(work.Id, session.Id);
        Assert.Empty(stored.Draft);
        Assert.Empty(stored.DraftReferences);
    }

    [Fact]
    public async Task AQueuedDraftCannotRecreateARemovedConversation()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        ConversationDrafts drafts = Create(fixture);

        Assert.True(await fixture.Sessions.RemoveAsync(work.Id, session.Id, Token));

        drafts.Queue(work.Id, session.Id, "旧任务", []);
        await drafts.WaitAsync(Token);

        Assert.False(drafts.HasFailures);
        Assert.False(File.Exists(fixture.Layout.TranscriptFile(work.Id, session.Id)));
    }

    [Fact]
    public async Task RestoringTheComposerUsesOneSnapshotAndDoesNotReadAgain()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        ConversationComposer composer = new(
            fixture.Sessions,
            fixture.Builder,
            new RecordingDocumentPicker(),
            fixture.Confirm,
            fixture.Scope,
            new RecordingLogger<ConversationComposer>());
        ConversationChoice choice = new(work.Id, session.Title, session.Id, null, false);

        fixture.Sessions.SaveTranscriptDraft(work.Id, session.Id, "草稿", [new ConversationDraftReference
        {
            DomainKey = WorkDomains.CharacterKey,
            EntryId = "Character-0001",
            Title = "林昭"
        }]);

        fixture.Store.Reads.Clear();

        ConversationSnapshot snapshot = await composer.ReadDraftAsync(work.Id, choice, Token);
        string text = composer.RestoreDraft(work.Id, choice, snapshot.Record);

        Assert.Equal("草稿", text);
        Assert.Single(composer.References);
        Assert.Equal(fixture.Layout.TranscriptFile(work.Id, session.Id), Assert.Single(fixture.Store.Reads));

        fixture.Store.Reads.Clear();
        composer.PersistDraft("草稿续写");
        await composer.Drafts.WaitAsync(Token);

        Assert.Equal("草稿续写", fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    [Fact]
    public async Task DisposingWaitsForThePendingWriteEvenWhenCalledOnTheUiThread()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        ConversationDrafts drafts = Create(fixture);
        string path = fixture.Layout.TranscriptFile(work.Id, session.Id);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using ManualResetEventSlim release = new();

        fixture.Store.AfterRead = file =>
        {
            if (file == path && entered.TrySetResult())
            {
                Assert.True(release.Wait(TimeSpan.FromSeconds(10)), "退出写入未获释放");
            }
        };

        try
        {
            await UIThread.RunAsync(async () =>
            {
                drafts.Queue(work.Id, session.Id, "退出前的草稿", []);
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

                Task unblock = Task.Run(() => release.Set(), Token);
                drafts.Dispose();
                await unblock;

                Assert.False(fixture.Scope.Holds(work.Id));
            });
        }
        finally
        {
            release.Set();
            await drafts.WaitAsync(Token);
            fixture.Store.AfterRead = null;
        }

        Assert.Equal("退出前的草稿", fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    [Fact]
    public async Task RetiringAndReinstatingAWorkDropsFailedDraftsFromTheOldGeneration()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        using ConversationDrafts drafts = Create(fixture);

        fixture.Store.FailWrites = true;
        drafts.Queue(work.Id, session.Id, "还原前失败的草稿", []);
        await drafts.WaitAsync(Token);
        fixture.Store.FailWrites = false;

        Assert.True(drafts.HasFailures);
        Assert.True(fixture.Scope.TryRetire(work.Id));

        fixture.Scope.Reinstate(work.Id);
        Assert.True(drafts.TryFlush());

        ConversationRecord record = new();
        drafts.Overlay(work.Id, session.Id, record);

        Assert.False(drafts.HasFailures);
        Assert.Empty(record.Draft);
        Assert.Empty(fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    [Fact]
    public async Task ADraftRefusedDuringRetirementCannotReappearAfterTheWorkIsReinstated()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        ConversationRow session = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);
        using ConversationDrafts drafts = Create(fixture);

        Assert.True(fixture.Scope.TryRetire(work.Id));

        drafts.Queue(work.Id, session.Id, "退役时捕获的旧草稿", []);
        fixture.Scope.Reinstate(work.Id);
        await drafts.WaitAsync(Token);

        Assert.False(drafts.HasFailures);
        Assert.Empty(fixture.Sessions.Transcript(work.Id, session.Id).Draft);
    }

    private static ConversationDrafts Create(WorksFixture fixture)
    {
        return new ConversationDrafts(fixture.Sessions, fixture.Scope, new RecordingLogger<ConversationDrafts>());
    }
}
