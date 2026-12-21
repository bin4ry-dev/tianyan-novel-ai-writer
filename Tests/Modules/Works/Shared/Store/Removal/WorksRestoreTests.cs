using System.IO;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRestoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARestoreIsRefusedWhileAnyWorkIsStillRunning()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkRestoreGuard guard = new(fixture.Scope, fixture.Storage, fixture.Runner, new RecordingLogger<WorkRestoreGuard>());

        Assert.Null(guard.Refusal());

        using (fixture.Scope.Hold(work.Id))
        {
            Assert.Equal(WorksText.StatusRestoreBusy, guard.Refusal());
        }

        Assert.Null(guard.Refusal());
    }

    [Fact]
    public async Task DuringARestoreNoWorkCanBeActivatedOrWrittenAndAfterwardsEverythingComesBack()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        WorkRestoreGuard guard = new(fixture.Scope, fixture.Storage, fixture.Runner, new RecordingLogger<WorkRestoreGuard>());

        int reopened = 0;

        using System.IDisposable ticket = fixture.Scope.OnReopened(() => reopened++);

        guard.Prepare();

        Assert.Null(fixture.Scope.ActiveWorkId);
        Assert.True(fixture.Scope.IsSealed);
        Assert.False(fixture.Scope.Activate(work.Id, work.Title));
        Assert.False(fixture.Storage.TryWrite(work.Id, () => throw new InvalidOperationException()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Library.CreateAsync(Token));

        WorkSwitch workSwitch = new(fixture.Scope, fixture.Library, fixture.Confirm);

        Assert.Equal(WorkSwitchOutcome.Blocked, workSwitch.Request(work.Id, work.Title));

        guard.Settle();

        Assert.False(fixture.Scope.IsSealed);
        Assert.False(fixture.Scope.IsRetiring(work.Id));
        Assert.Equal(1, reopened);
        Assert.Equal(1, fixture.Runner.Forgotten);
        Assert.True(fixture.Scope.Activate(work.Id, work.Title));
    }

    [Fact]
    public async Task SettlingARestoreClearsEveryCacheBucketForExistingWorks()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string[] caches =
        [
            fixture.Layout.PackageDirectory(work.Id),
            fixture.Layout.SourceDirectory(work.Id),
            fixture.Layout.IndexDirectory(work.Id)
        ];

        foreach (string directory in caches)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, "stale.json"), "{}");
        }

        WorkRestoreGuard guard = new(
            fixture.Scope,
            fixture.Storage,
            fixture.Runner,
            new RecordingLogger<WorkRestoreGuard>());

        guard.Prepare();
        guard.Settle();

        Assert.All(caches, directory => Assert.False(Directory.Exists(directory)));
    }

    [Fact]
    public async Task AfterARestoreTheRestoredFilesAreReadInsteadOfWhatWasCached()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await fixture.Sessions.CreateAsync(work.Id, "甲", string.Empty, string.Empty, Token);

        string index = fixture.Layout.ConversationIndexFile(work.Id);
        string before = File.ReadAllText(index);

        await fixture.Sessions.CreateAsync(work.Id, "乙", string.Empty, string.Empty, Token);

        Assert.Equal(2, fixture.Sessions.Rows(work.Id).Count);

        WorkRestoreGuard guard = new(fixture.Scope, fixture.Storage, fixture.Runner, new RecordingLogger<WorkRestoreGuard>());

        guard.Prepare();

        File.WriteAllText(index, before);

        guard.Settle();

        Assert.Single(fixture.Sessions.Rows(work.Id));
    }

    [Fact]
    public async Task RestoreIsRefusedWhileWorkDeletionIsInProgress()
    {
        using WorksFixture fixture = new();

        WorkItem doomed = await fixture.Library.CreateAsync(Token);
        fixture.Scope.Retire(doomed.Id);
        fixture.Storage.Retire(doomed.Id);

        WorkRestoreGuard guard = new(fixture.Scope, fixture.Storage, fixture.Runner, new RecordingLogger<WorkRestoreGuard>());

        Assert.Equal(WorksText.StatusRestoreBusy, guard.Refusal());
        Assert.Throws<InvalidOperationException>(guard.Prepare);
        Assert.True(fixture.Scope.IsRetiring(doomed.Id));
        Assert.True(fixture.Storage.IsRetired(doomed.Id));
    }
}
