using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksActivationTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task NothingIsRememberedBeforeAnyWorkHasBeenActivated()
    {
        using WorksFixture fixture = new();

        Assert.Null(await fixture.Activation.RememberedAsync(Token));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task ActivatingTouchesNoDiskAndDisposeFlushesItOnce()
    {
        using WorksFixture fixture = new();

        Assert.Null(await fixture.Activation.RememberedAsync(Token));

        fixture.Activation.Remember("Work-0002", "星海");

        Assert.Empty(fixture.Store.Writes);
        Assert.Equal("Work-0002", await fixture.Activation.RememberedAsync(Token));

        fixture.Activation.Dispose();

        Assert.Equal(WorkActivation.ActivationFileName, Path.GetFileName(Assert.Single(fixture.Store.Writes)));

        fixture.Activation.Dispose();

        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public void RememberingTheSameWorkAgainLeavesNothingToFlush()
    {
        using WorksFixture fixture = new();

        fixture.Activation.Remember("Work-0001", "神秘");
        fixture.Activation.Dispose();

        Assert.Single(fixture.Store.Writes);

        fixture.Activation.Remember("Work-0001", "神秘");
        fixture.Activation.Dispose();

        Assert.Single(fixture.Store.Writes);
    }

    [Fact]
    public async Task TheRecordIsReadOnceAndSharedFromMemory()
    {
        using WorksFixture fixture = new();

        fixture.Activation.Remember("Work-0003", "长夜");
        fixture.Activation.Dispose();

        WorkActivation reopened = new(
            fixture.Paths,
            fixture.Store,
            fixture.Storage,
            new WorkScope(),
            new RecordingLogger<WorkActivation>());

        int reads = fixture.Store.Reads.Count;

        Assert.Equal("Work-0003", await reopened.RememberedAsync(Token));
        Assert.Equal("Work-0003", await reopened.RememberedAsync(Token));

        Assert.Equal(reads + 1, fixture.Store.Reads.Count);
    }

    [Fact]
    public void TheStoredWorkIsActivatedOnStartupWithoutListingTheLibrary()
    {
        using WorksFixture fixture = new();

        fixture.Storage.WriteRecord("Work-0007", new WorkRecord { Title = "星海" });

        fixture.Activation.Remember("Work-0007", "星海");
        fixture.Activation.Dispose();

        WorkScope scope = new();
        WorkActivation reopened = new(
            fixture.Paths,
            fixture.Store,
            new WorkStorage(fixture.Layout, fixture.Store),
            scope,
            new RecordingLogger<WorkActivation>());

        reopened.ApplyStored();

        Assert.Equal("Work-0007", scope.ActiveWorkId);
        Assert.Equal("星海", scope.ActiveTitle);
    }

    [Fact]
    public void ARememberedWorkWithoutItsInformationFileIsNotActivatedOnStartup()
    {
        using WorksFixture fixture = new();

        Directory.CreateDirectory(Path.Combine(fixture.Layout.WorkDirectory("Work-0005"), WorkLayout.ConversationFolderName));

        fixture.Activation.Remember("Work-0005", "残留");
        fixture.Activation.Dispose();

        WorkScope scope = new();
        RecordingLogger<WorkActivation> logger = new();
        WorkActivation reopened = new(
            fixture.Paths,
            fixture.Store,
            new WorkStorage(fixture.Layout, fixture.Store),
            scope,
            logger);

        reopened.ApplyStored();

        Assert.Null(scope.ActiveWorkId);
        Assert.Contains(logger.Messages, message => message.Contains("Work-0005", StringComparison.Ordinal));
        Assert.False(File.Exists(fixture.Layout.ConversationIndexFile("Work-0005")));
    }

    [Fact]
    public void AnEmptyRecordLeavesNothingActivatedOnStartup()
    {
        using WorksFixture fixture = new();

        WorkScope scope = new();
        WorkActivation activation = new(
            fixture.Paths,
            fixture.Store,
            fixture.Storage,
            scope,
            new RecordingLogger<WorkActivation>());

        activation.ApplyStored();

        Assert.Null(scope.ActiveWorkId);
    }

    [Fact]
    public void StartupNeverOverridesAWorkThatIsAlreadyActive()
    {
        using WorksFixture fixture = new();

        fixture.Activation.Remember("Work-0007", "星海");
        fixture.Activation.Dispose();

        WorkScope scope = new();

        scope.Activate("Work-0009", "长夜");

        WorkActivation reopened = new(
            fixture.Paths,
            fixture.Store,
            fixture.Storage,
            scope,
            new RecordingLogger<WorkActivation>());

        reopened.ApplyStored();

        Assert.Equal("Work-0009", scope.ActiveWorkId);
    }

    [Fact]
    public void AFailedFlushIsReportedInsteadOfBreakingTheExit()
    {
        string root = Path.Combine(Path.GetTempPath(), "天衍激活测试-" + Path.GetRandomFileName());

        try
        {
            StoragePathHelper paths = new(root, true);
            CountingJsonStore store = new() { FailWrites = true };
            RecordingLogger<WorkActivation> logger = new();
            WorkLayout layout = new(() => paths.ProjectsRoot, () => paths.GetFeaturePath(
                StorageLayer.Modules,
                WorkLayout.FeaturePath,
                StorageZone.Cache));

            WorkActivation activation = new(paths, store, new WorkStorage(layout, store), new WorkScope(), logger);

            activation.Remember("Work-0004", "空山");
            activation.Dispose();

            Assert.Single(store.Writes);
            Assert.Contains(logger.Messages, message => message.Contains("Work-0004"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}
