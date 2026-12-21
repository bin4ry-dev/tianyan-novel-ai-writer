using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Serilog.Core;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Common.Helpers.Versioning;
using global::TY.Framework.Platform.Logging;
using global::TY.Framework.UI.Dialogs;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.Platform.Logging;

public class CrashReportStoreTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _root;

    private readonly StoragePathHelper _paths;

    private readonly FixedClock _clock = new();

    private readonly CrashReportStore _store;

    public CrashReportStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
        _store = new CrashReportStore(_paths, _clock, NullLogger<CrashReportStore>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ReportsLandInTheMirroredDataZoneNotInTheLogFolder()
    {
        string expected = Path.Combine(_root, "Framework", "Platform", "Logging", "Data");

        Assert.Equal(expected, _store.Root);
        Assert.NotEqual(_paths.LogRoot, _store.Root);
    }

    [Fact]
    public void TheFirstLineIsAPrivateSummarySoTheListNeedsNoSeparateIndex()
    {
        CrashReport report = Write(new InvalidOperationException("界面炸了"));

        string first = File.ReadLines(report.Path).First();

        Assert.Equal(report.Failure, first);
        Assert.Contains(nameof(InvalidOperationException), first);
        Assert.DoesNotContain("界面炸了", first);
        Assert.Contains("错误码", first);
    }

    [Fact]
    public void AMultiLineMessageStillLeavesTheSummaryOnOneLine()
    {
        CrashReport report = Write(new InvalidOperationException("第一行" + Environment.NewLine + "第二行"));

        Assert.DoesNotContain(Environment.NewLine, report.Failure);
        Assert.Equal(report.Failure, File.ReadLines(report.Path).First());
    }

    [Fact]
    public void TheHeaderCarriesVersionOriginAndTheFullStack()
    {
        CrashReport report = Write(Thrown());

        string text = _store.ReadText(report.Path);

        Assert.Contains(AppVersion.Current.ToString(), text);
        Assert.Contains(LoggingText.CrashOriginDispatcher, text);
        Assert.Contains(nameof(CrashReportStoreTests), text);
    }

    [Fact]
    public void ExceptionMessagesAndDataNeverEnterTheReportOrItsSummary()
    {
        InvalidOperationException failure = new("https://private.example.test key=opaque-secret 私有稿件");
        failure.Data["ApiKey"] = "data-secret";

        CrashReport report = Write(failure);
        string text = _store.ReadText(report.Path);

        Assert.Contains(nameof(InvalidOperationException), text);
        Assert.DoesNotContain("private.example.test", text);
        Assert.DoesNotContain("opaque-secret", text);
        Assert.DoesNotContain("私有稿件", text);
        Assert.DoesNotContain("data-secret", text);
        Assert.DoesNotContain("private.example.test", Assert.Single(_store.List(Token)).Summary);
        Assert.InRange(new FileInfo(report.Path).Length, 1, LogLimits.EventBytes);
    }

    [Fact]
    public void ASecondCrashInTheSameSecondGetsItsOwnFile()
    {
        CrashReport first = Write(new InvalidOperationException("第一次"));
        CrashReport second = Write(new InvalidOperationException("第二次"));

        Assert.NotEqual(first.Path, second.Path);
        Assert.Equal(2, _store.List(Token).Count);
    }

    [Fact]
    public void ListIsNewestFirst()
    {
        CrashReport older = Write(new InvalidOperationException("旧的"));
        File.SetLastWriteTimeUtc(older.Path, DateTime.UtcNow.AddHours(-1));

        CrashReport newer = Write(new InvalidOperationException("新的"));

        Assert.Equal(newer.Path, _store.List(Token)[0].Path);
    }

    [Fact]
    public void TheOldestReportIsDroppedOnceTheKeepCountIsPassed()
    {
        string oldest = Fill(CrashReportStore.RetainedCount);

        Write(new InvalidOperationException("最新一次"));

        Assert.Equal(CrashReportStore.RetainedCount, _store.List(Token).Count);
        Assert.False(File.Exists(oldest));
    }

    [Fact]
    public void ReadTextRefusesAnythingOutsideTheReportFolder()
    {
        string wrongName = Path.Combine(_store.Root, "说明.txt");
        File.WriteAllText(wrongName, "不该被读到");

        string outside = Path.Combine(_root, "越界.log");
        File.WriteAllText(outside, "更不该被读到");

        Assert.Equal(string.Empty, _store.ReadText(outside));
        Assert.Equal(string.Empty, _store.ReadText(wrongName));
        Assert.Equal(string.Empty, _store.ReadText(string.Empty));
    }

    [Fact]
    public void DeleteAllRemovesOnlyCrashReports()
    {
        Write(new InvalidOperationException("一次崩溃"));

        string keeper = Path.Combine(_store.Root, "说明.txt");
        File.WriteAllText(keeper, "保留");

        Assert.Equal(1, _store.DeleteAll(Token));
        Assert.Empty(_store.List(Token));
        Assert.True(File.Exists(keeper));
    }

    [Fact]
    public void AnEmptyFolderListsNothingInsteadOfThrowing()
    {
        Assert.Empty(_store.List(Token));
    }

    private CrashReport Write(Exception exception)
    {
        CrashReport? report = _store.Write(exception, CrashOrigin.Dispatcher);

        Assert.NotNull(report);

        return report!;
    }

    private string Fill(int count)
    {
        string oldest = string.Empty;

        for (int index = 0; index < count; index++)
        {
            string path = Path.Combine(_store.Root, $"崩溃-2026082{index % 10}-1200{index:D2}.log");

            File.WriteAllText(path, "旧的崩溃报告");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-count + index));

            if (index == 0)
            {
                oldest = path;
            }
        }

        return oldest;
    }

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("带堆栈的异常");
        }
        catch (InvalidOperationException failure)
        {
            return failure;
        }
    }
}

public class GlobalExceptionLoggerTests : IDisposable
{
    private readonly string _root;

    private readonly LogOptionsStore _options;

    private readonly Logger _sink = new Serilog.LoggerConfiguration().CreateLogger();

    private readonly RecordingCrashReports _reports = new();

    private readonly RecordingConfirm _confirm = new();

    private readonly RecordingClipboard _clipboard = new();

    private readonly RecordingStorageShell _shell = new();

    public GlobalExceptionLoggerTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _options = new LogOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        _sink.Dispose();

        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ACrashWritesAReportAndAsksBeforeTouchingTheClipboard()
    {
        CrashReport? report = Create().Handle(new InvalidOperationException("崩了"), CrashOrigin.Background);

        Assert.NotNull(report);
        Assert.Equal(CrashOrigin.Background, Assert.Single(_reports.Origins));

        ConfirmRequest asked = Assert.Single(_confirm.Asked);

        Assert.Equal(LoggingText.CrashPromptTitle, asked.Title);
        Assert.Equal(LoggingText.CrashPromptConfirm, asked.ConfirmText);
        Assert.Contains(report!.Path, asked.Message);

        Assert.Equal(_reports.Text, Assert.Single(_clipboard.Texts));
        Assert.Equal(_reports.Root, Assert.Single(_shell.Opened));
    }

    [Fact]
    public void DecliningThePromptCopiesNothingAndOpensNothing()
    {
        _confirm.Answer = false;

        Assert.NotNull(Create().Handle(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher));
        Assert.Single(_confirm.Asked);
        Assert.Empty(_clipboard.Texts);
        Assert.Empty(_shell.Opened);
    }

    [Fact]
    public async Task TurningThePromptOffStillWritesTheReport()
    {
        await _options.SaveAsync(new LogOptions { CrashPrompt = false });

        LogOptionsStore stored = new(new StoragePathHelper(_root, true), new JsonStore());

        Assert.NotNull(Create(stored).Handle(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher));
        Assert.Single(_reports.Written);
        Assert.Empty(_confirm.Asked);
    }

    [Fact]
    public void OnlyTheFirstCrashOfARunIsReported()
    {
        GlobalExceptionLogger logger = Create();

        Assert.NotNull(logger.Handle(new InvalidOperationException("第一次"), CrashOrigin.Dispatcher));
        Assert.Null(logger.Handle(new InvalidOperationException("第二次"), CrashOrigin.Background));

        Assert.Single(_reports.Written);
        Assert.Single(_confirm.Asked);
    }

    [Fact]
    public void AReportThatCannotBeWrittenSkipsThePromptInsteadOfCrashingAgain()
    {
        RecordingCrashReports broken = new() { WriteFails = true };

        Assert.Null(Create(reports: broken).Handle(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher));
        Assert.Empty(_confirm.Asked);
        Assert.Empty(_clipboard.Texts);
    }

    private GlobalExceptionLogger Create(LogOptionsStore? options = null, RecordingCrashReports? reports = null)
    {
        return new GlobalExceptionLogger(
            NullLogger<GlobalExceptionLogger>.Instance,
            _sink,
            reports ?? _reports,
            options ?? _options,
            _confirm,
            _clipboard,
            _shell);
    }
}

public class LoggingCrashSectionTests : IDisposable
{
    private readonly string _root;

    private readonly LogOptionsStore _store;

    private readonly RecordingCrashReports _reports = new();

    private readonly RecordingClipboard _clipboard = new();

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingNotifier _notifier = new();

    public LoggingCrashSectionTests()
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

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void ThePromptIsOnByDefault()
    {
        Assert.True(LogOptions.DefaultCrashPrompt);
        Assert.True(Create().CrashPrompt);
    }

    [Fact]
    public async Task TurningThePromptOffRoundTripsThroughTheOptionsFile()
    {
        LoggingViewModel viewModel = Create();

        viewModel.CrashPrompt = false;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(new LogOptionsStore(new StoragePathHelper(_root, true), new JsonStore()).Current.CrashPrompt);
    }

    [Fact]
    public void TheConstructorDoesNotTouchTheCrashFolder()
    {
        LoggingViewModel viewModel = Create();

        Assert.Empty(_reports.Calls);
        Assert.Equal(0, viewModel.CrashCount);
        Assert.Empty(viewModel.CrashReports);
        Assert.False(viewModel.CopyLatestCrashCommand.CanExecute(null));
        Assert.False(viewModel.ClearCrashesCommand.CanExecute(null));
    }

    [Fact]
    public async Task RefreshCountsTheReportsAndDescribesThem()
    {
        _reports.Write(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher);

        LoggingViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(1, viewModel.CrashCount);
        Assert.Equal(LoggingText.CrashSummary(1), viewModel.CrashSummary);
        Assert.Contains("崩了", Assert.Single(viewModel.CrashReports).Summary);
        Assert.True(viewModel.CopyLatestCrashCommand.CanExecute(null));
    }

    [Fact]
    public async Task AnEmptyFolderSaysSoInsteadOfShowingAZero()
    {
        LoggingViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(LoggingText.NoCrashes, viewModel.CrashSummary);
    }

    [Fact]
    public async Task CopyingTheLatestReportGoesThroughTheClipboardContract()
    {
        _reports.Write(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher);

        LoggingViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);
        await viewModel.CopyLatestCrashCommand.ExecuteAsync(null);

        Assert.Equal(_reports.Text, Assert.Single(_clipboard.Texts));
        Assert.Equal(LoggingText.StatusCrashCopied, viewModel.Status);
    }

    [Fact]
    public async Task AFailedCopyTellsTheUserInsteadOfSayingItWorked()
    {
        _reports.Write(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher);

        LoggingViewModel viewModel = Create(new RecordingClipboard { Fails = true });

        await viewModel.RefreshCommand.ExecuteAsync(null);
        await viewModel.CopyLatestCrashCommand.ExecuteAsync(null);

        Assert.Equal(LoggingText.StatusCrashCopyFailed, viewModel.Status);
    }

    [Fact]
    public async Task ClearingReportsSaysHowManyWentAndLeavesTheListEmpty()
    {
        RecordingCrashReports reports = new() { DeletedCount = 2 };

        reports.Write(new InvalidOperationException("崩了"), CrashOrigin.Dispatcher);

        LoggingViewModel viewModel = Create(reports: reports);

        await viewModel.RefreshCommand.ExecuteAsync(null);
        await viewModel.ClearCrashesCommand.ExecuteAsync(null);

        Assert.Equal(LoggingText.StatusCrashesCleared(2), viewModel.Status);
        Assert.Equal(0, viewModel.CrashCount);
        Assert.Contains(nameof(ICrashReports.DeleteAll), reports.Calls);
    }

    [Fact]
    public async Task OpeningTheCrashFolderUsesTheShellContract()
    {
        LoggingViewModel viewModel = Create();

        await viewModel.OpenCrashDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_reports.Root, Assert.Single(_shell.Opened));
        Assert.Equal(_reports.Root, viewModel.CrashDirectory);
    }

    [Fact]
    public async Task AnUnopenableCrashFolderTellsTheUser()
    {
        LoggingViewModel viewModel = Create(shell: new RecordingStorageShell { Fails = true });

        await viewModel.OpenCrashDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(LoggingText.StatusOpenCrashDirectoryFailed, viewModel.Status);
    }

    private LoggingViewModel Create(
        RecordingClipboard? clipboard = null,
        RecordingCrashReports? reports = null,
        RecordingStorageShell? shell = null)
    {
        return new LoggingViewModel(
            _store,
            new RecordingLogFiles(),
            reports ?? _reports,
            new LoggingLevelSwitch(),
            shell ?? _shell,
            clipboard ?? _clipboard,
            _notifier);
    }
}
