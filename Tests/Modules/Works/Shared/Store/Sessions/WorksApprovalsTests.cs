using System;
using System.IO;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public sealed class WorksApprovalsTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly JsonStore _store;

    public WorksApprovalsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍授权测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
        _store = new JsonStore();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void AFreshStoreDoesNotApprovePermanently()
    {
        WorkApprovalStore store = new(_paths, _store);

        Assert.False(store.Permanent);
    }

    [Fact]
    public void RememberingSurvivesIntoANewStoreSoARestartStaysApproved()
    {
        WorkApprovalStore first = new(_paths, _store);

        first.Remember();

        Assert.True(first.Permanent);

        WorkApprovalStore second = new(_paths, _store);

        Assert.True(second.Permanent);
    }

    [Fact]
    public void DeletingTheStoredFileSendsItBackToFactoryOnNextLaunch()
    {
        WorkApprovalStore first = new(_paths, _store);

        first.Remember();

        Assert.True(File.Exists(first.FilePath));

        File.Delete(first.FilePath);

        WorkApprovalStore second = new(_paths, _store);

        Assert.False(second.Permanent);
    }

    [Fact]
    public void ForgettingClearsBothTheMemoryAndTheDiskSoTheNextLaunchAsksAgain()
    {
        WorkApprovalStore store = new(_paths, _store);

        store.Remember();
        store.Forget();

        Assert.False(store.Permanent);
        Assert.False(File.Exists(store.FilePath));
        Assert.False(new WorkApprovalStore(_paths, _store).Permanent);
    }

    [Fact]
    public void AStaleBackupCannotBringAClearedConsentBack()
    {
        WorkApprovalStore store = new(_paths, _store);

        File.WriteAllText(store.FilePath + JsonStore.BackupSuffix, "{\"Permanent\":true}");

        Assert.True(new WorkApprovalStore(_paths, _store).Permanent);

        store.Forget();

        Assert.False(File.Exists(store.FilePath + JsonStore.BackupSuffix));
        Assert.False(new WorkApprovalStore(_paths, _store).Permanent);
    }

    [Fact]
    public void RememberingAgainAfterForgettingWritesTheConsentBack()
    {
        WorkApprovalStore store = new(_paths, _store);

        store.Remember();
        store.Forget();
        store.Remember();

        Assert.True(store.Permanent);
        Assert.True(new WorkApprovalStore(_paths, _store).Permanent);
    }

    [Fact]
    public void ThePermanentSettingLandsInTheWorksSettingsMirror()
    {
        WorkApprovalStore store = new(_paths, _store);

        string expected = Path.Combine(_root, "Modules", "Works", "Settings");

        Assert.Equal(expected, store.DirectoryPath);
    }
}
