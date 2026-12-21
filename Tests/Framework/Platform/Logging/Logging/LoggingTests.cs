using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog.Core;
using Serilog.Events;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Logging;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Platform.Logging;

public class LogOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly LogOptionsStore _store;

    private readonly RecordingNotifier _notifier = new();

    private readonly RecordingCrashReports _crashes = new();

    private readonly RecordingClipboard _clipboard = new();

    public LogOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new LogOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(LogBootstrapper.LevelOverrideVariable, null);

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void ConsoleOutputRequiresAnActualConsoleOrAnExplicitRequest()
    {
        string? before = Environment.GetEnvironmentVariable(LogBootstrapper.ConsoleVariable);

        try
        {
            Environment.SetEnvironmentVariable(LogBootstrapper.ConsoleVariable, null);
            Assert.Equal(LogBootstrapper.HasConsoleWindow(), LogBootstrapper.HasConsole());
            Environment.SetEnvironmentVariable(LogBootstrapper.ConsoleVariable, "true");
            Assert.Equal(LogBootstrapper.HasConsoleWindow(), LogBootstrapper.HasConsole());
            Environment.SetEnvironmentVariable(LogBootstrapper.ConsoleVariable, "1");
            Assert.True(LogBootstrapper.HasConsole());
        }
        finally
        {
            Environment.SetEnvironmentVariable(LogBootstrapper.ConsoleVariable, before);
        }
    }

    [Fact]
    public void MissingFileFallsBackToDefaults()
    {
        LogOptions options = _store.Current;

        Assert.Equal(LogOptions.DefaultLevel, options.Level);
        Assert.Equal(LogOptions.DefaultRetainedDays, options.RetainedDays);
        Assert.Equal(LogOptions.DefaultFileSizeLimitMegabytes, options.FileSizeLimitMegabytes);
    }

    [Fact]
    public async Task SavedOptionsRoundTrip()
    {
        await _store.SaveAsync(new LogOptions { Level = "Warning", RetainedDays = 3, FileSizeLimitMegabytes = 5 });

        LogOptions options = NewStore().Current;

        Assert.Equal("Warning", options.Level);
        Assert.Equal(3, options.RetainedDays);
        Assert.Equal(5, options.FileSizeLimitMegabytes);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(_root, "Framework", "Platform", "Logging", "Settings", LogOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Fact]
    public async Task CorruptedOptionsFileFallsBackToDefaults()
    {
        await _store.SaveAsync(new LogOptions { Level = "Error" });
        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(LogOptions.DefaultLevel, NewStore().Current.Level);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        LogOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new LogOptions { RetainedDays = 4 }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.Equal(4, store.Current.RetainedDays);
    }

    [Fact]
    public async Task OptionsFileIsReadOnceAndSharedFromMemory()
    {
        CountingJsonStore json = new();
        LogOptionsStore store = new(new StoragePathHelper(_root, true), json);

        LoggingViewModel viewModel = new(
            store,
            new RecordingLogFiles(),
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        viewModel.RetainedDays = 5;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(5, store.Current.RetainedDays);
        Assert.Single(json.Reads);
    }

    [Fact]
    public void EnvironmentVariableOverridesConfiguredLevel()
    {
        Environment.SetEnvironmentVariable(LogBootstrapper.LevelOverrideVariable, "Debug");

        Assert.Equal(LogEventLevel.Debug, LogBootstrapper.ResolveLevel("Error"));
    }

    [Fact]
    public void ConfiguredLevelIsUsedWhenNoOverride()
    {
        Assert.Equal(LogEventLevel.Warning, LogBootstrapper.ResolveLevel("Warning"));
    }

    [Fact]
    public void UnknownLevelFallsBackToInformation()
    {
        Assert.Equal(LogEventLevel.Information, LogBootstrapper.ResolveLevel("乱写的级别"));
    }

    [Fact]
    public void SaveIsDisabledUntilSomethingChanges()
    {
        LoggingViewModel viewModel = CreateViewModel();

        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.RetainedDays = 3;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void RetentionDefaultsToOneWeek()
    {
        Assert.Equal(7, LogOptions.DefaultRetainedDays);
        Assert.Equal(7, _store.Current.RetainedDays);
    }

    [Fact]
    public void TotalSizeBelowSingleFileLimitIsRejected()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.TotalSizeLimitMegabytes = viewModel.FileSizeLimitMegabytes - 1;

        Assert.Equal(LoggingText.ValidationTotalLimit, viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void ModuleLevelIsAddedReplacedAndRemoved()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.NewModulePrefix = "TY.Services";
        viewModel.NewModuleLevel = "Debug";
        viewModel.AddModuleCommand.Execute(null);

        ModuleLevel added = Assert.Single(viewModel.ModuleLevels);
        Assert.Equal("TY.Services", added.Prefix);
        Assert.Equal("Debug", added.Level);
        Assert.True(viewModel.SaveCommand.CanExecute(null));

        viewModel.NewModulePrefix = "TY.Services";
        viewModel.NewModuleLevel = "Warning";
        viewModel.AddModuleCommand.Execute(null);

        Assert.Equal("Warning", Assert.Single(viewModel.ModuleLevels).Level);

        viewModel.RemoveModuleCommand.Execute(viewModel.ModuleLevels[0]);

        Assert.Empty(viewModel.ModuleLevels);
    }

    [Fact]
    public async Task ModuleLevelsSurviveSaveAndReload()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.NewModulePrefix = "TY.Modules.Works";
        viewModel.NewModuleLevel = "Verbose";
        viewModel.AddModuleCommand.Execute(null);

        await viewModel.SaveCommand.ExecuteAsync(null);

        ModuleLevel stored = Assert.Single(NewStore().Current.ModuleLevels);

        Assert.Equal("TY.Modules.Works", stored.Prefix);
        Assert.Equal("Verbose", stored.Level);
    }

    [Fact]
    public void VerboseToggleRaisesAndRestoresSwitch()
    {
        LoggingLevelSwitch levelSwitch = new();
        LoggingViewModel viewModel = new(
            _store,
            new LogFileManager(new StoragePathHelper(_root, true)),
            _crashes,
            levelSwitch,
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        viewModel.ToggleVerboseCommand.Execute(null);

        Assert.True(viewModel.VerboseTemporary);
        Assert.Equal(LogEventLevel.Verbose, levelSwitch.MinimumLevel);
        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.ToggleVerboseCommand.Execute(null);

        Assert.False(viewModel.VerboseTemporary);
        Assert.Equal(LogEventLevel.Information, levelSwitch.MinimumLevel);
    }

    [Fact]
    public void SaveIsDisabledWhileValueOutOfRange()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.RetainedDays = 0;

        Assert.Equal(LoggingText.ValidationRetainedDays, viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.RetainedDays = 7;
        viewModel.FileSizeLimitMegabytes = 0;

        Assert.Equal(LoggingText.ValidationFileLimit, viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SaveBecomesDisabledAgainAfterSaving()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.RetainedDays = 3;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(3, NewStore().Current.RetainedDays);
    }

    [Fact]
    public void ConstructorDoesNoDiskWorkForFileStatistics()
    {
        RecordingLogFiles files = new();

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        Assert.Empty(files.Calls);
        Assert.Equal(LoggingViewModel.PendingSummary, viewModel.FileSummary);
        Assert.Equal(0, viewModel.FileCount);
        Assert.Equal(string.Empty, viewModel.Preview);
    }

    [Fact]
    public async Task ClearFilesPassesACancelableTokenToTheFileLayer()
    {
        RecordingLogFiles files = new() { DeletedCount = 2 };

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        await viewModel.ClearFilesCommand.ExecuteAsync(null);

        Assert.Contains(nameof(ILogFiles.DeleteAll), files.Calls);
        Assert.Contains(nameof(ILogFiles.Summarize), files.Calls);
        Assert.NotEmpty(files.Tokens);
        Assert.All(files.Tokens, token => Assert.True(token.CanBeCanceled));
    }

    [Fact]
    public async Task CanceledClearFilesReportsItInsteadOfFailing()
    {
        RecordingLogFiles files = new() { CancelOnDelete = true };

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        await viewModel.ClearFilesCommand.ExecuteAsync(null);

        Assert.Equal(LoggingText.StatusClearCanceled, viewModel.Status);
    }

    [Fact]
    public async Task RefreshFillsFileStatisticsOffTheCallingPath()
    {
        File.WriteAllText(Path.Combine(new StoragePathHelper(_root, true).LogRoot, "天衍-20260825.log"), "一行日志");

        LoggingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.FileCount);
        Assert.Contains("一行日志", viewModel.Preview);
        Assert.Equal(LoggingText.StatusRefreshed, viewModel.Status);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        RecordingStorageShell shell = new();
        LoggingViewModel viewModel = CreateViewModel(shell);

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_store.DirectoryPath, Assert.Single(shell.Opened));
    }

    [Fact]
    public async Task OpenDirectoryTargetsLogFolder()
    {
        RecordingStorageShell shell = new();
        StoragePathHelper paths = new(_root, true);
        LoggingViewModel viewModel = new(
            _store,
            new LogFileManager(paths),
            _crashes,
            new LoggingLevelSwitch(),
            shell,
            _clipboard,
            _notifier);

        await viewModel.OpenDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(paths.LogRoot, Assert.Single(shell.Opened));
    }

    [Fact]
    public async Task UnopenableDirectoryTellsTheUserInsteadOfFailingSilently()
    {
        RecordingStorageShell shell = new() { Fails = true };
        LoggingViewModel viewModel = CreateViewModel(shell);

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Contains("打不开", viewModel.Status);
    }

    private LogOptionsStore NewStore()
    {
        return new LogOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    [Fact]
    public async Task SavingLogSettingsAlsoNotifies()
    {
        LoggingViewModel viewModel = CreateViewModel();

        viewModel.RetainedDays = 3;

        await viewModel.SaveCommand.ExecuteAsync(null);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Equal(LoggingText.NotifySavedTitle, shown.Title);
    }

    [Fact]
    public async Task ClearingLogsNotifiesHowManyWereDeleted()
    {
        RecordingLogFiles files = new() { DeletedCount = 2 };

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        await viewModel.ClearFilesCommand.ExecuteAsync(null);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Contains("2", shown.Message);
    }

    [Fact]
    public async Task CleanupNotificationCanOpenTheLogFolderWhenClicked()
    {
        RecordingLogFiles files = new() { DeletedCount = 1 };
        RecordingStorageShell shell = new();

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            shell,
            _clipboard,
            _notifier);

        await viewModel.ClearFilesCommand.ExecuteAsync(null);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.NotNull(shown.OnClick);

        shown.OnClick!();

        await viewModel.OpenDirectoryCommand.ExecutionTask!;

        Assert.Equal(files.Root, Assert.Single(shell.Opened));
    }

    [Fact]
    public async Task CancelingTheCleanupNotifiesAsAWarning()
    {
        RecordingLogFiles files = new() { CancelOnDelete = true };

        LoggingViewModel viewModel = new(
            _store,
            files,
            _crashes,
            new LoggingLevelSwitch(),
            new RecordingStorageShell(),
            _clipboard,
            _notifier);

        await viewModel.ClearFilesCommand.ExecuteAsync(null);

        Assert.Equal(NotificationLevel.Warning, Assert.Single(_notifier.Shown).Level);
    }

    private LoggingViewModel CreateViewModel(IStorageShell? shell = null)
    {
        return new LoggingViewModel(
            _store,
            new LogFileManager(new StoragePathHelper(_root, true)),
            _crashes,
            new LoggingLevelSwitch(),
            shell ?? new RecordingStorageShell(),
            _clipboard,
            _notifier);
    }
}

public class LogFileManagerTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly LogFileManager _manager;

    public LogFileManagerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
        _manager = new LogFileManager(_paths);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void EmptyDirectoryReportsNoFiles()
    {
        LogFileSummary summary = _manager.Summarize(Token);

        Assert.Equal(0, summary.Count);
        Assert.Equal(LoggingText.NoFiles, summary.Describe());
    }

    [Fact]
    public void OnlyLogFilesAreCounted()
    {
        string directory = _paths.LogRoot;
        File.WriteAllText(Path.Combine(directory, "天衍-20260825.log"), new string('a', 2048));
        File.WriteAllText(Path.Combine(directory, "天衍-20260824.log"), new string('b', 1024));
        File.WriteAllText(Path.Combine(directory, "调试输出-20260825.log"), "不该被统计");
        File.WriteAllText(Path.Combine(directory, "说明.txt"), "不该被统计");

        LogFileSummary summary = _manager.Summarize(Token);

        Assert.Equal(2, summary.Count);
        Assert.Equal(3072, summary.TotalBytes);
    }

    [Fact]
    public void DeleteAllRemovesOnlyLogFiles()
    {
        string directory = _paths.LogRoot;
        File.WriteAllText(Path.Combine(directory, "天衍-20260825.log"), "a");
        File.WriteAllText(Path.Combine(directory, "天衍-20260824.log"), "b");
        File.WriteAllText(Path.Combine(directory, "说明.txt"), "保留");

        int deleted = _manager.DeleteAll(Token);

        Assert.Equal(2, deleted);
        Assert.Equal(0, _manager.Summarize(Token).Count);
        Assert.True(File.Exists(Path.Combine(directory, "说明.txt")));
    }

    [Fact]
    public void LockedFileIsSkippedInsteadOfThrowing()
    {
        string directory = _paths.LogRoot;
        string locked = Path.Combine(directory, "天衍-20260825.log");
        File.WriteAllText(Path.Combine(directory, "天衍-20260824.log"), "b");

        using FileStream hold = new(locked, FileMode.Create, FileAccess.Write, FileShare.None);

        int deleted = _manager.DeleteAll(Token);

        Assert.Equal(1, deleted);
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void SummaryDescribesSizeInMegabytes()
    {
        LogFileSummary summary = new(3, 5L * 1024 * 1024);

        Assert.Equal(LoggingText.FileSummary(3, 5), summary.Describe());
    }

    [Fact]
    public void TailIsEmptyWhenNoFiles()
    {
        Assert.Equal(string.Empty, _manager.ReadTail(10, Token));
    }

    [Fact]
    public void TailReturnsNewestFileLastLines()
    {
        string directory = _paths.LogRoot;
        File.WriteAllLines(Path.Combine(directory, "天衍-20260824.log"), new[] { "旧文件" });

        string newest = Path.Combine(directory, "天衍-20260825.log");
        File.WriteAllLines(newest, new[] { "第一行", "第二行", "第三行", "第四行" });
        File.SetLastWriteTimeUtc(newest, DateTime.UtcNow);

        string tail = _manager.ReadTail(2, Token);

        Assert.Equal($"第三行{Environment.NewLine}第四行", tail);
    }

    [Fact]
    public void TailReadsFileThatIsStillBeingWritten()
    {
        string path = Path.Combine(_paths.LogRoot, "天衍-20260825.log");

        using FileStream stream = new(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
        using StreamWriter writer = new(stream);

        writer.WriteLine("写入中的一行");
        writer.Flush();

        Assert.Contains("写入中的一行", _manager.ReadTail(10, Token));
    }

    [Fact]
    public void SweepDeletesFilesOlderThanRetention()
    {
        string directory = _paths.LogRoot;

        string old = Path.Combine(directory, "天衍-20260810.log");
        File.WriteAllText(old, "过期");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-9));

        string fresh = Path.Combine(directory, "天衍-20260825.log");
        File.WriteAllText(fresh, "还在保留期");

        int deleted = _manager.DeleteOlderThan(7, Token);

        Assert.Equal(1, deleted);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public void SweepKeepsFilesInsideRetention()
    {
        string path = Path.Combine(_paths.LogRoot, "天衍-20260824.log");
        File.WriteAllText(path, "昨天");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-1));

        Assert.Equal(0, _manager.DeleteOlderThan(7, Token));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void TotalSizeTrimDropsOldestButKeepsNewest()
    {
        string directory = _paths.LogRoot;

        for (int day = 20; day <= 23; day++)
        {
            string path = Path.Combine(directory, $"天衍-202608{day}.log");
            File.WriteAllText(path, new string('x', 1024 * 1024));
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(day - 24));
        }

        int deleted = _manager.TrimToTotalSize(2, Token);

        Assert.Equal(2, deleted);
        Assert.Equal(2, _manager.Summarize(Token).Count);
        Assert.True(File.Exists(Path.Combine(directory, "天衍-20260823.log")));
    }

    [Fact]
    public void CanceledTokenStopsSweepBeforeDeletingAnything()
    {
        string path = Path.Combine(_paths.LogRoot, "天衍-20260810.log");
        File.WriteAllText(path, "过期");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-30));

        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => _manager.Sweep(7, 1, cancellation.Token));
        Assert.True(File.Exists(path));
    }
}

public class LogMaintenanceTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _root;

    private readonly LogOptionsStore _store;

    public LogMaintenanceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new LogOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task StartupSweepRunsOffTheCallingThreadWithACancelableToken()
    {
        RecordingLogFiles files = new() { DeletedCount = 3 };

        using LogMaintenance maintenance = new(files, _store, NullLogger<LogMaintenance>.Instance);

        await maintenance.Start();

        Assert.Equal(nameof(ILogFiles.Sweep), Assert.Single(files.Calls));
        Assert.True(Assert.Single(files.Tokens).CanBeCanceled);
    }

    [Fact]
    public void DisposeCancelsTheTokenHandedToTheSweep()
    {
        RecordingLogFiles files = new();
        LogMaintenance maintenance = new(files, _store, NullLogger<LogMaintenance>.Instance);

        Blocking.Wait(maintenance.Start());
        maintenance.Dispose();

        Assert.All(files.Tokens, token => Assert.True(token.IsCancellationRequested));
    }

    [Fact]
    public void DisposeWaitsForTheRunningSweepToFinish()
    {
        RecordingLogFiles files = new() { BlockSweepUntilCanceled = true };
        LogMaintenance maintenance = new(files, _store, NullLogger<LogMaintenance>.Instance);

        maintenance.Start();

        Assert.True(files.SweepEntered.Wait(TimeSpan.FromSeconds(5), Token));

        maintenance.Dispose();

        Assert.True(files.SweepFinished);
    }
}
