using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksLibraryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AFreshInstallHasNoWorks()
    {
        using WorksFixture fixture = new();

        Assert.Empty(await fixture.Library.ListAsync(Token));
    }

    [Fact]
    public async Task NewWorksGetConsecutiveIdsAndDefaultNames()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", first.Id);
        Assert.Equal("Work-0002", second.Id);
        Assert.NotEqual(first.Title, second.Title);
        Assert.Contains("1", first.Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANewWorkOnlyCreatesItsOwnDirectoryAndMetadataFile()
    {
        using WorksFixture fixture = new();

        WorkItem created = await fixture.Library.CreateAsync(Token);

        string directory = fixture.Layout.WorkDirectory(created.Id);

        Assert.True(File.Exists(fixture.Layout.WorkFile(created.Id)));
        Assert.Empty(Directory.GetDirectories(directory));
    }

    [Fact]
    public async Task WorksComeBackAfterAColdRead()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);
        await fixture.Library.CreateAsync(Token);

        fixture.Structure.Forget();

        Assert.Equal(2, (await fixture.Library.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task RenamingLeavesTheDirectoryNameAloneAndKeepsTheContentReadable()
    {
        using WorksFixture fixture = new();

        WorkItem created = await fixture.Library.CreateAsync(Token);

        await fixture.Structure.CreateAsync(
            created.Id,
            "Character",
            token: Token);

        Assert.True(await fixture.Library.RenameAsync(created.Id, "神秘", Token));

        Assert.True(Directory.Exists(fixture.Layout.WorkDirectory(created.Id)));
        Assert.Equal("神秘", (await fixture.Library.ListAsync(Token))[0].Title);

        fixture.Structure.Forget();

        var snapshot = await fixture.Structure.SnapshotAsync(created.Id, Token);

        Assert.Single(snapshot["Character"]);
    }

    [Fact]
    public async Task RenamingTrimsAndRefusesBlankTitles()
    {
        using WorksFixture fixture = new();

        WorkItem created = await fixture.Library.CreateAsync(Token);

        Assert.False(await fixture.Library.RenameAsync(created.Id, "   ", Token));
        Assert.True(await fixture.Library.RenameAsync(created.Id, "  星海  ", Token));
        Assert.Equal("星海", (await fixture.Library.ListAsync(Token))[0].Title);
    }

    [Fact]
    public async Task TwoWorksMayShareADisplayName()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        await fixture.Library.RenameAsync(first.Id, "神秘", Token);
        await fixture.Library.RenameAsync(second.Id, "神秘", Token);

        string[] titles = [.. (await fixture.Library.ListAsync(Token)).Select(item => item.Title)];

        Assert.Equal(["神秘", "神秘"], titles);
    }

    [Fact]
    public async Task DirectoriesThatAreNotWorkIdsAreIgnored()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);

        Directory.CreateDirectory(Path.Combine(fixture.Layout.ProjectsRoot, "随手建的目录"));
        Directory.CreateDirectory(Path.Combine(fixture.Layout.ProjectsRoot, "Work-1"));

        Assert.Single(await fixture.Library.ListAsync(Token));
    }

    [Fact]
    public async Task AWorkWithAnUnreadableRecordStillShowsUpWithAWarning()
    {
        using WorksFixture fixture = new();

        WorkItem created = await fixture.Library.CreateAsync(Token);

        File.WriteAllText(fixture.Layout.WorkFile(created.Id), "{ 这不是合法的 json");
        File.Delete(fixture.Layout.WorkFile(created.Id) + ".bak");

        fixture.Structure.Forget();

        Assert.Single(await fixture.Library.ListAsync(Token));
        Assert.Contains(fixture.LibraryLog.Messages, message => message.Contains(created.Id, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheSameRecordIsOnlyReadFromDiskOnce()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);
        await fixture.Library.CreateAsync(Token);

        fixture.Store.Reads.Clear();

        await fixture.Library.ListAsync(Token);

        int first = fixture.Store.Reads.Count;

        await fixture.Library.ListAsync(Token);
        await fixture.Library.ListAsync(Token);

        Assert.Equal(first, fixture.Store.Reads.Count);
    }

    [Fact]
    public async Task ForgettingTheCacheSendsTheNextListBackToDisk()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);
        await fixture.Library.ListAsync(Token);

        fixture.Store.Reads.Clear();
        fixture.Structure.Forget();

        await fixture.Library.ListAsync(Token);

        Assert.NotEmpty(fixture.Store.Reads);
    }

    [Fact]
    public async Task RenamingAWorkThatIsNotThereFailsWithoutThrowing()
    {
        using WorksFixture fixture = new();

        Assert.False(await fixture.Library.RenameAsync("Work-0404", "神秘", Token));
    }

    [Fact]
    public void TheDiskWorkNeverRunsOnTheCallingThread()
    {
        using WorksFixture fixture = new();

        int caller = Environment.CurrentManagedThreadId;

        Blocking.Result(fixture.Library.CreateAsync(Token));

        Assert.NotEmpty(fixture.Store.WriteThreads);
        Assert.All(fixture.Store.WriteThreads, thread => Assert.NotEqual(caller, thread));
    }

    [Fact]
    public async Task TheNumberOfADeletedWorkIsAvailableAgain()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        Assert.True(await fixture.Library.RemoveAsync(second.Id, Token));

        WorkItem next = await fixture.Library.CreateAsync(Token);

        Assert.Equal(second.Id, next.Id);
        Assert.Equal(WorksText.DefaultWorkName(2), next.Title);
        Assert.Equal(2, (await fixture.Library.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task DeletingTheFirstWorkFillsTheLowestGap()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem kept = await fixture.Library.CreateAsync(Token);
        Assert.True(await fixture.Library.RemoveAsync(first.Id, Token));

        WorkItem next = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", next.Id);
        Assert.Equal(WorksText.DefaultWorkName(1), next.Title);
        Assert.Equal(kept.Title, (await fixture.Library.ListAsync(Token)).Single(item => item.Id == kept.Id).Title);
    }

    [Fact]
    public async Task AColdStartUsesTheSameLowestAvailableNumber()
    {
        using WorksFixture fixture = new();

        await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        await fixture.Library.RemoveAsync(second.Id, Token);

        WorkLibrary reopened = new(
            new WorkStorage(fixture.Layout, fixture.Store),
            fixture.Scope,
            fixture.Store,
            fixture.Clock,
            new RecordingLogger<WorkLibrary>());

        Assert.Equal("Work-0002", (await reopened.CreateAsync(Token)).Id);
    }

    [Fact]
    public async Task AllDeletedWorksStartAgainAtOne()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);
        Assert.True(await fixture.Deletion.RemoveAsync(first.Id, Token));
        Assert.True(await fixture.Deletion.RemoveAsync(second.Id, Token));

        WorkItem next = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", next.Id);
        Assert.Equal(WorksText.DefaultWorkName(1), next.Title);
    }

    [Fact]
    public void WorkIdentifiersPastFourDigitsRemainReadable()
    {
        Assert.Equal("Work-10000", WorkIdentity.Compose(WorkIdentity.WorkPrefix, 10000));
        Assert.True(WorkIdentity.TryParse("Work-10000", WorkIdentity.WorkPrefix, out int number));
        Assert.Equal(10000, number);
    }

    [Fact]
    public async Task AFolderWithoutItsInformationFileIsListedAsMissingAndNeverClaimed()
    {
        using WorksFixture fixture = new();

        Directory.CreateDirectory(fixture.Layout.ConversationDirectory("Work-0004"));

        WorkItem listed = Assert.Single(await fixture.Library.ListAsync(Token));

        Assert.Equal("Work-0004", listed.Id);
        Assert.True(listed.Orphaned);
        Assert.Equal(WorksText.OrphanedWorkName("Work-0004"), listed.Title);
        Assert.True(fixture.Library.IsOrphaned("Work-0004"));
        Assert.False(File.Exists(fixture.Layout.WorkFile("Work-0004")));
    }

    [Fact]
    public async Task RenamingAMissingWorkRestoresItAndKeepsItsContent()
    {
        using WorksFixture fixture = new();

        string index = fixture.Layout.ConversationIndexFile("Work-0004");

        Directory.CreateDirectory(Path.GetDirectoryName(index)!);
        File.WriteAllText(index, "{ \"NextNumber\": 2, \"Rows\": [] }");

        Assert.True(await fixture.Library.RenameAsync("Work-0004", "找回来的", Token));

        WorkItem listed = Assert.Single(await fixture.Library.ListAsync(Token));

        Assert.False(listed.Orphaned);
        Assert.Equal("找回来的", listed.Title);
        Assert.Equal("{ \"NextNumber\": 2, \"Rows\": [] }", File.ReadAllText(index));
        Assert.True(File.Exists(fixture.Layout.WorkFile("Work-0004")));
    }

    [Fact]
    public async Task ListingAnOldRecordDoesNotRewriteItsMetadata()
    {
        using WorksFixture fixture = new();

        string path = fixture.Layout.WorkFile("Work-0002");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string before = "{ \"Title\": \"老作品\", \"Order\": 0 }";
        File.WriteAllText(path, before);

        Assert.Equal("老作品", Assert.Single(await fixture.Library.ListAsync(Token)).Title);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task AFailedDeletionNeverLeavesSomethingThatLooksLikeAHealthyWork()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        string locked = Path.Combine(fixture.Layout.ConversationDirectory(work.Id), "占用.txt");

        Directory.CreateDirectory(Path.GetDirectoryName(locked)!);
        File.WriteAllText(locked, "占用");

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(await fixture.Library.RemoveAsync(work.Id, Token));
        }

        WorkItem listed = Assert.Single(await fixture.Library.ListAsync(Token));

        Assert.True(listed.Orphaned);
        Assert.False(fixture.Storage.IsRetired(work.Id));
    }

    [Fact]
    public async Task TheIdAndTheDefaultNameCarryTheSameNumber()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);
        WorkItem second = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", first.Id);
        Assert.Equal(WorksText.DefaultWorkName(1), first.Title);
        Assert.Equal("Work-0002", second.Id);
        Assert.Equal(WorksText.DefaultWorkName(2), second.Title);
    }

    [Fact]
    public async Task AWorkDirectoryDeletedByHandMakesItsNumberAvailable()
    {
        using WorksFixture fixture = new();

        WorkItem only = await fixture.Library.CreateAsync(Token);

        Directory.Delete(fixture.Layout.WorkDirectory(only.Id), true);

        fixture.Structure.Forget();

        WorkItem next = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", next.Id);
        Assert.Equal(WorksText.DefaultWorkName(1), next.Title);
    }

    [Fact]
    public async Task ARenamedWorkStillHoldsItsNumber()
    {
        using WorksFixture fixture = new();

        WorkItem first = await fixture.Library.CreateAsync(Token);

        await fixture.Library.RenameAsync(first.Id, "星海", Token);

        WorkItem second = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0002", second.Id);
        Assert.Equal(WorksText.DefaultWorkName(2), second.Title);
    }

    [Fact]
    public async Task ANewWorkNeverInheritsACacheLeftUnderItsNumber()
    {
        using WorksFixture fixture = new();

        string stale = fixture.Layout.SourceDirectory("Work-0001");

        Directory.CreateDirectory(stale);
        File.WriteAllText(Path.Combine(stale, "Catalog.json"), "{}");

        WorkItem created = await fixture.Library.CreateAsync(Token);

        Assert.Equal("Work-0001", created.Id);
        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public async Task AReusedNumberWaitsUntilTheOldCacheCanBeRemoved()
    {
        using WorksFixture fixture = new();

        WorkItem old = await fixture.Library.CreateAsync(Token);
        Assert.True(await fixture.Deletion.RemoveAsync(old.Id, Token));

        string stale = fixture.Layout.SourceDirectory(old.Id);
        Directory.CreateDirectory(stale);
        string locked = Path.Combine(stale, "占用.txt");
        File.WriteAllText(locked, "旧原文");

        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => fixture.Library.CreateAsync(Token));
            Assert.False(Directory.Exists(fixture.Layout.WorkDirectory(old.Id)));
        }

        WorkItem next = await fixture.Library.CreateAsync(Token);

        Assert.Equal(old.Id, next.Id);
        Assert.False(Directory.Exists(stale));
    }

    [Fact]
    public async Task EightWorksAskedForAtTheSameTimeGetEightDifferentNumbers()
    {
        using WorksFixture fixture = new();

        Task<WorkItem>[] asked =
        [
            .. Enumerable
                .Range(0, 8)
                .Select(_ => Task.Run(() => fixture.Library.CreateAsync(Token), Token))
        ];

        WorkItem[] created = await Task.WhenAll(asked);

        string[] ids = [.. created.Select(item => item.Id)];

        Assert.Equal(8, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(8, (await fixture.Library.ListAsync(Token)).Count);
    }
}
