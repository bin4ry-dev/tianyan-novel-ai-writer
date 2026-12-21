using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.UI.Documents;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using global::TY.Tests.Modules.Works.Conversation;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksDeletionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DeletingAWorkTakesItsCachesWithItWithoutWaitingForTheNextCreate()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string source = fixture.Layout.SourceDirectory(work.Id);
        string index = fixture.Layout.IndexDirectory(work.Id);
        string package = fixture.Layout.PackageDirectory(work.Id);

        foreach (string directory in (string[])[source, index, package])
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "留下的.json"), "{}");
        }

        Assert.True(await fixture.Deletion.RemoveAsync(work.Id, Token));

        Assert.False(Directory.Exists(fixture.Layout.WorkDirectory(work.Id)));
        Assert.False(Directory.Exists(source), "抽样原文不能留在盘上等下一次新建来扫");
        Assert.False(Directory.Exists(index), "向量索引不能留在盘上等下一次新建来扫");
        Assert.False(Directory.Exists(package), "打包产物不能留在盘上等下一次新建来扫");
    }

    [Fact]
    public async Task DeletingAWorkThatIsNeverFollowedByACreateStillLeavesTheCacheRootEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string staging = fixture.Layout.PackageDirectory(work.Id) + WorkPackages.StagingSuffix;
        string retired = fixture.Layout.PackageDirectory(work.Id) + WorkPackages.RetiredSuffix;

        Directory.CreateDirectory(staging);
        Directory.CreateDirectory(retired);

        Assert.True(await fixture.Deletion.RemoveAsync(work.Id, Token));

        Assert.False(Directory.Exists(staging), "半成品打包目录也要跟着走");
        Assert.False(Directory.Exists(retired), "退休的打包目录也要跟着走");
        Assert.Empty(fixture.Layout.CachedDirectories(work.Id));
    }

    [Fact]
    public async Task DeletingTheActiveWorkDropsTheActivationRecordSoTheNextStartDoesNotPointAtIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);
        fixture.Activation.Remember(work.Id, work.Title);

        Assert.Equal(work.Id, await fixture.Activation.RememberedAsync(Token));

        Assert.True(await fixture.Deletion.RemoveAsync(work.Id, Token));

        Assert.Null(await fixture.Activation.RememberedAsync(Token));
        Assert.Null(fixture.Scope.ActiveWorkId);

        fixture.Activation.Dispose();

        Assert.False(
            File.Exists(fixture.Activation.FilePath),
            "退出时不能把指向已删作品的激活记录又写回盘上");
    }

    [Fact]
    public async Task DeletingOneWorkLeavesAnotherWorksActivationRecordAlone()
    {
        using WorksFixture fixture = new();

        WorkItem kept = await fixture.CreateAsync(Token);
        WorkItem doomed = await fixture.CreateAsync(Token);

        fixture.Activation.Remember(kept.Id, kept.Title);

        Assert.True(await fixture.Deletion.RemoveAsync(doomed.Id, Token));

        Assert.Equal(kept.Id, await fixture.Activation.RememberedAsync(Token));
    }

    [Fact]
    public async Task DeletingAWorkTellsTheRunnerToDropEverythingItHeldForThatWork()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        Assert.True(await fixture.Deletion.RemoveAsync(work.Id, Token));

        Assert.Equal([work.Id], fixture.Runner.Cleared);
    }

    [Fact]
    public async Task AWorkThatIsNotThereClearsNothingAndSaysSo()
    {
        using WorksFixture fixture = new();

        WorkItem kept = await fixture.CreateAsync(Token);

        fixture.Activation.Remember(kept.Id, kept.Title);

        Assert.False(await fixture.Deletion.RemoveAsync("Work-0404", Token));

        Assert.Empty(fixture.Runner.Cleared);
        Assert.Equal(kept.Id, await fixture.Activation.RememberedAsync(Token));
    }

    [Fact]
    public async Task ADeletedNumberIsReusedWithoutOldConversationsOrCaches()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.CreateAsync(Token);
        WorkItem second = await fixture.CreateAsync(Token);

        string stale = fixture.Layout.SourceDirectory(second.Id);

        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, WorkLayout.SourceCatalogFileName), "{}");

        ConversationRow oldRow = await fixture.Sessions.CreateAsync(second.Id, "甲", string.Empty, string.Empty, Token);
        Assert.True(fixture.Sessions.SaveTranscript(second.Id, oldRow.Id, new ConversationRecord
        {
            Notes = [new ConversationNote { Kind = ConversationNoteKinds.User, Body = "旧作品正文" }]
        }));

        Assert.True(await fixture.Deletion.RemoveAsync(second.Id, Token));

        WorkItem next = await fixture.CreateAsync(Token);

        Assert.Equal(second.Id, next.Id);
        Assert.Equal(WorksText.DefaultWorkName(2), next.Title);

        Assert.False(Directory.Exists(stale));
        Assert.Empty(fixture.Sessions.Rows(next.Id));
        ConversationRow newRow = await fixture.Sessions.CreateAsync(next.Id, "新对话", string.Empty, string.Empty, Token);
        Assert.Equal(oldRow.Id, newRow.Id);
        Assert.Empty(fixture.Sessions.Transcript(next.Id, newRow.Id).Notes);
        Assert.Equal([first.Id, next.Id], (await fixture.Library.ListAsync(Token)).Select(item => item.Id));
    }

    [Fact]
    public async Task DeletingAWorkClosesItsOwnPagesAndLeavesTheOtherWorksAlone()
    {
        await UIThread.RunAsync(async () =>
        {
            using WorksFixture fixture = new();

            WorkItem doomed = await fixture.CreateAsync(Token);
            WorkItem kept = await fixture.CreateAsync(Token);

            WorkIndexEntry gone = (await fixture.Structure.CreateAsync(doomed.Id, WorkDomains.PlaceKey, token: Token))!;
            WorkIndexEntry stays = (await fixture.Structure.CreateAsync(kept.Id, WorkDomains.PlaceKey, token: Token))!;

            await fixture.Sheets.OpenAsync(doomed.Id, WorkDomains.PlaceKey, gone.Id, gone.Title, Token);
            await fixture.Sheets.OpenAsync(kept.Id, WorkDomains.PlaceKey, stays.Id, stays.Title, Token);

            Assert.True(await fixture.Deletion.RemoveAsync(doomed.Id, Token));

            DocumentTab left = Assert.Single(fixture.Documents.Tabs, tab => !tab.IsHome);

            Assert.Equal(SheetPages.TabId(kept.Id, WorkDomains.PlaceKey, stays.Id), left.Id);
            Assert.False(Directory.Exists(fixture.Layout.WorkDirectory(doomed.Id)));
        });
    }

    [Fact]
    public async Task AWorkThatIsStillHeldByARunIsNotDeleted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        using (fixture.Scope.Hold(work.Id))
        {
            Assert.False(await fixture.Deletion.RemoveAsync(work.Id, Token));
        }

        Assert.True(Directory.Exists(fixture.Layout.WorkDirectory(work.Id)));
        Assert.False(fixture.Scope.IsRetiring(work.Id));
        Assert.Empty(fixture.Runner.Cleared);
    }

    [Fact]
    public async Task RetiringWaitsForAnAdmittedWriteAndRejectsEveryLaterWrite()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> active = Task.Run(() => fixture.Storage.TryWrite(work.Id, () =>
        {
            entered.TrySetResult();
            release.Task.GetAwaiter().GetResult();
        }), Token);

        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

        TaskCompletionSource retiring = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task retire = Task.Run(() =>
        {
            retiring.TrySetResult();
            fixture.Storage.Retire(work.Id);
        }, Token);

        await retiring.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.False(retire.IsCompleted);

        release.TrySetResult();

        Assert.True(await active);
        await retire;
        Assert.False(fixture.Storage.TryWrite(work.Id, () => throw new InvalidOperationException()));
        Assert.False(fixture.Storage.TryWrite(work.Id, () => throw new InvalidOperationException()));
    }

    [Fact]
    public async Task ALateWriteAfterTheDeletionCannotBringTheWorkBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        ConversationRow row = await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        Assert.True(await fixture.Deletion.RemoveAsync(work.Id, Token));

        ConversationRecord late = new()
        {
            Notes = [new ConversationNote { Kind = ConversationNoteKinds.User, Body = "迟到的一句" }]
        };

        Assert.False(await fixture.Sessions.SaveTranscriptAsync(work.Id, row.Id, late, token: Token));
        Assert.False(fixture.Sessions.SaveTranscriptDraft(work.Id, row.Id, "迟到的草稿", []));

        await fixture.Sessions.WriteAsync(work.Id, row.Id, null, System.Text.Json.JsonDocument.Parse("{}").RootElement, Token);
        await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        Assert.False(Directory.Exists(fixture.Layout.WorkDirectory(work.Id)));
        Assert.Empty(await fixture.Library.ListAsync(Token));
    }

    [Fact]
    public async Task AFailedDeletionOfTheActiveWorkDoesNotReactivateAHalfDeletedFolder()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        string locked = Path.Combine(fixture.Layout.ConversationDirectory(work.Id), "占用.txt");

        Directory.CreateDirectory(Path.GetDirectoryName(locked)!);
        File.WriteAllText(locked, "占用");

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(await fixture.Deletion.RemoveAsync(work.Id, Token));
        }

        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.False(fixture.Scope.IsRetiring(work.Id));
        Assert.True(Assert.Single(await fixture.Library.ListAsync(Token)).Orphaned);
    }
}
