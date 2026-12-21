using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Bootstrap;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Data.Backup;
using global::TY.Framework.Data.Cleanup;
using global::TY.Framework.Data.Defaults;
using global::TY.Framework.UI.Icons;
using global::TY.Framework.UI.Navigation;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.Data.Cleanup;

public class CleanupViewModelTests
{
    private const string AiCache = @"C:\存储\Services\Framework\AI\Cache";

    private const string WorksCache = @"C:\存储\Modules\Works\Cache";

    private readonly RecordingCacheCleaner _cleaner = new();

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingConfirm _confirm = new();

    private readonly RecordingNotifier _notifier = new();

    private CleanupViewModel Create()
    {
        return new CleanupViewModel(
            _cleaner,
            _shell,
            _confirm,
            _notifier,
            NullLogger<CleanupViewModel>.Instance);
    }

    private static List<string> Track(CleanupViewModel viewModel)
    {
        List<string> seen = [];

        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(CleanupViewModel.Status))
            {
                seen.Add(viewModel.Status);
            }
        };

        return seen;
    }

    [Fact]
    public void ConstructionTouchesNoDiskAndOffersNothingToClean()
    {
        CleanupViewModel viewModel = Create();

        Assert.Equal(0, _cleaner.Measures);
        Assert.Equal(0, _cleaner.Cleans);
        Assert.Empty(_shell.Opened);
        Assert.Equal(CleanupText.UsageUnknown, viewModel.UsageText);
        Assert.Empty(viewModel.Folders);
        Assert.Equal(CleanupText.DirectoryNone, viewModel.FoldersHint);
        Assert.False(viewModel.CleanCommand.CanExecute(null));
        Assert.False(viewModel.OpenFolderCommand.CanExecute(null));
        Assert.True(viewModel.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task MeasuringReportsTheReclaimableSpaceAndListsEveryCacheDirectory()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 3 * 1024 * 1024, 1200), new CacheFolder(WorksCache, 40 * 1024, 40));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(1, _cleaner.Measures);
        Assert.Equal(
            CleanupText.UsageSummary(CleanupText.SizeMegabytes(3.0390625), 1240),
            viewModel.UsageText);
        Assert.Equal([AiCache, WorksCache], viewModel.Folders.Select(folder => folder.Path));
        Assert.Equal(string.Empty, viewModel.FoldersHint);
        Assert.Equal(CleanupText.StatusMeasured, viewModel.Status);
        Assert.True(viewModel.CleanCommand.CanExecute(null));
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task EveryRowCarriesItsOwnSizeSoTheBigCacheIsVisible()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 5 * 1024 * 1024, 300), new CacheFolder(WorksCache, 2048, 2));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(
            CleanupText.FolderSummary(CleanupText.SizeMegabytes(5), 300),
            viewModel.Folders[0].Summary);
        Assert.Equal(
            CleanupText.FolderSummary(CleanupText.SizeKilobytes(2), 2),
            viewModel.Folders[1].Summary);
    }

    [Fact]
    public async Task AnEmptyCacheKeepsTheCleanButtonDisabled()
    {
        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(CleanupText.UsageNone, viewModel.UsageText);
        Assert.Equal(CleanupText.StatusNothingToClean, viewModel.Status);
        Assert.False(viewModel.CleanCommand.CanExecute(null));
    }

    [Fact]
    public async Task EntriesThatCouldNotBeReadAreCalledOutInTheSummary()
    {
        _cleaner.Fill(3, new CacheFolder(AiCache, 2048, 4));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(
            CleanupText.UsageSummaryWithSkips(CleanupText.SizeKilobytes(2), 4, 3),
            viewModel.UsageText);
    }

    [Fact]
    public async Task CleaningAsksFirstAndDoesNothingWhenTheAnswerIsNo()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1));
        _confirm.Answer = false;

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);
        await viewModel.CleanCommand.ExecuteAsync(null);

        Assert.Single(_confirm.Asked);
        Assert.Equal(0, _cleaner.Cleans);
        Assert.Empty(_notifier.Shown);
        Assert.Equal(CleanupText.StatusMeasured, viewModel.Status);
    }

    [Fact]
    public async Task CleaningReportsWhatItFreedNotifiesAndLeavesTheDirectoriesInPlace()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 5 * 1024 * 1024, 200));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);
        await viewModel.CleanCommand.ExecuteAsync(null);

        string freed = CleanupText.SizeMegabytes(5);

        Assert.Equal(1, _cleaner.Cleans);
        Assert.Equal(CleanupText.StatusCleaned(200, freed), viewModel.Status);
        Assert.Equal(CleanupText.UsageNone, viewModel.UsageText);
        Assert.False(viewModel.CleanCommand.CanExecute(null));
        Assert.Equal(AiCache, Assert.Single(viewModel.Folders).Path);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Equal(CleanupText.NotifyCleanedTitle, shown.Title);
        Assert.Equal(CleanupText.NotifyCleanedMessage(freed), shown.Message);
    }

    [Fact]
    public async Task CleaningProgressLandsInTheStatusTextInOrder()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1));
        _cleaner.Pushes = [0, 50, 100];

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        List<string> seen = Track(viewModel);

        await viewModel.CleanCommand.ExecuteAsync(null);

        Assert.True(_cleaner.GotProgress);
        Assert.Equal(
            [CleanupText.StatusCleaning(0), CleanupText.StatusCleaning(50), CleanupText.StatusCleaning(100)],
            seen.Take(3));
        Assert.Equal(CleanupText.StatusCleaned(1, CleanupText.SizeKilobytes(1)), seen[^1]);
    }

    [Fact]
    public async Task SkippedEntriesSurviveIntoTheStatusSoTheUserCanCleanAgain()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 2));
        _cleaner.Result = new CacheCleanResult(1024, 2, 1, 3);

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);
        await viewModel.CleanCommand.ExecuteAsync(null);

        Assert.Equal(
            CleanupText.StatusCleanedWithSkips(2, CleanupText.SizeKilobytes(1), 3),
            viewModel.Status);
    }

    [Fact]
    public async Task TheSelectedDirectoryOpensInTheFileManager()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        viewModel.SelectedFolder = viewModel.Folders[0];

        Assert.True(viewModel.OpenFolderCommand.CanExecute(null));

        await viewModel.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal(AiCache, Assert.Single(_shell.Opened));
        Assert.NotEqual(CleanupText.StatusOpenDirectoryFailed, viewModel.Status);
    }

    [Fact]
    public async Task AFileManagerThatWillNotOpenTurnsIntoAStatusLineNotACrash()
    {
        RecordingStorageShell failing = new() { Fails = true };

        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1));

        CleanupViewModel viewModel = new(
            _cleaner,
            failing,
            _confirm,
            _notifier,
            NullLogger<CleanupViewModel>.Instance);

        await viewModel.MeasureCommand.ExecuteAsync(null);

        viewModel.SelectedFolder = viewModel.Folders[0];

        await viewModel.OpenFolderCommand.ExecuteAsync(null);

        Assert.Equal(CleanupText.StatusOpenDirectoryFailed, viewModel.Status);
    }

    [Fact]
    public async Task TheSelectionSurvivesARefreshSoTheOpenButtonStaysUsable()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1), new CacheFolder(WorksCache, 2048, 2));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        viewModel.SelectedFolder = viewModel.Folders[1];

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(WorksCache, viewModel.SelectedFolder?.Path);
        Assert.True(viewModel.OpenFolderCommand.CanExecute(null));
    }

    [Fact]
    public async Task CancelingMeasurementReportsItAndReleasesThePage()
    {
        _cleaner.Blocks = true;

        CleanupViewModel viewModel = Create();

        Task running = viewModel.MeasureCommand.ExecuteAsync(null);

        viewModel.MeasureCancelCommand.Execute(null);

        await running;

        Assert.Equal(CleanupText.StatusCanceled, viewModel.Status);
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.MeasureCommand.CanExecute(null));
    }

    [Fact]
    public async Task AFailureIsReportedWithoutTakingThePageDown()
    {
        _cleaner.Failure = new UnauthorizedAccessException("没有权限");

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        Assert.Equal(CleanupText.StatusFailed, viewModel.Status);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(CleanupText.UsageUnknown, viewModel.UsageText);
    }

    [Fact]
    public async Task AFailedCleanIsReportedAndTheCleanerIsStillReachable()
    {
        _cleaner.Fill(0, new CacheFolder(AiCache, 1024, 1));

        CleanupViewModel viewModel = Create();

        await viewModel.MeasureCommand.ExecuteAsync(null);

        _cleaner.Failure = new IOException("文件被占用");

        await viewModel.CleanCommand.ExecuteAsync(null);

        Assert.Equal(1, _cleaner.Cleans);
        Assert.Equal(CleanupText.StatusFailed, viewModel.Status);
        Assert.Empty(_notifier.Shown);
        Assert.False(viewModel.IsBusy);
    }
}

public class CleanupEntryTests
{
    [Fact]
    public void TheDataCategoryListsBackupCleanupThenReset()
    {
        IServiceProvider provider = DependencyInjection.Build();

        string[] titles = NavigationGroups
            .Populate(provider.GetServices<NavigationLeaf>())
            .Single(group => group.Key == NavigationGroups.Data)
            .Children
            .Cast<NavigationLeaf>()
            .Select(leaf => leaf.Title)
            .ToArray();

        Assert.Equal([BackupText.NavigationTitle, CleanupText.NavigationTitle, DefaultsText.NavigationTitle], titles);
    }

    [Fact]
    public void TheEntryCarriesAnIconOfItsOwn()
    {
        IServiceProvider provider = DependencyInjection.Build();

        NavigationLeaf[] data = provider
            .GetServices<NavigationLeaf>()
            .Where(leaf => leaf.GroupKey == NavigationGroups.Data)
            .ToArray();

        NavigationLeaf cleanup = Assert.Single(data, leaf => leaf.Title == CleanupText.NavigationTitle);

        Assert.Equal(IconKeys.Cleanup, cleanup.IconKey);
        Assert.Equal(data.Length, data.Select(leaf => leaf.IconKey).Distinct().Count());
        Assert.Equal(data.Length, data.Select(leaf => leaf.Order).Distinct().Count());
    }
}
