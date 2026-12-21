using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Data.Backup;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.Data.Backup;

public class BackupOptionsTests : IDisposable
{
    private readonly BackupWorkspace _workspace = new();

    public void Dispose()
    {
        _workspace.Dispose();
    }

    [Fact]
    public void MissingFileFallsBackToTheDefaultRetainedCount()
    {
        Assert.Equal(BackupOptions.DefaultRetainedCount, _workspace.NewOptions().Current.RetainedCount);
    }

    [Fact]
    public void OptionsFileLandsInTheMirroredSettingsZone()
    {
        string expected = Path.Combine(
            _workspace.Root,
            "Framework",
            "Data",
            "Backup",
            "Settings",
            BackupOptionsStore.FileName);

        Assert.Equal(expected, _workspace.NewOptions().FilePath);
        Assert.Equal(@"Data\Backup", BackupOptionsStore.FeaturePath);
    }

    [Fact]
    public async Task SavedOptionsRoundTrip()
    {
        await _workspace.NewOptions().SaveAsync(new BackupOptions { RetainedCount = 20 });

        Assert.Equal(20, _workspace.NewOptions().Current.RetainedCount);
    }

    [Fact]
    public void EveryOfferedCountIsSelectableAndSnapsToItself()
    {
        Assert.Equal(BackupRetention.Counts.Count, BackupRetention.Choices.Count);
        Assert.All(BackupRetention.Choices, choice => Assert.False(string.IsNullOrWhiteSpace(choice.Name)));
        Assert.All(BackupRetention.Counts, count => Assert.Equal(count, BackupRetention.Snap(count)));
        Assert.Contains(BackupOptions.DefaultRetainedCount, BackupRetention.Counts);
    }

    [Fact]
    public void HandEditedCountsSnapOntoAnOfferedChoiceInsteadOfEmptyingTheDropDown()
    {
        Assert.Equal(3, BackupRetention.Snap(0));
        Assert.Equal(3, BackupRetention.Snap(-9));
        Assert.Equal(5, BackupRetention.Snap(7));
        Assert.Equal(50, BackupRetention.Snap(9999));
        Assert.Equal(10, new BackupOptions { RetainedCount = 11 }.Normalized().RetainedCount);
    }

    [Fact]
    public async Task CorruptedOptionsFileFallsBackToDefaults()
    {
        BackupOptionsStore store = _workspace.NewOptions();

        await store.SaveAsync(new BackupOptions { RetainedCount = 50 });

        File.WriteAllText(store.FilePath, "坏了");
        File.WriteAllText(store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(BackupOptions.DefaultRetainedCount, _workspace.NewOptions().Current.RetainedCount);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        BackupOptionsStore store = new(_workspace.Paths, json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new BackupOptions { RetainedCount = 20 }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.Equal(20, store.Current.RetainedCount);
    }
}

public class BackupArchiveTests : IDisposable
{
    private readonly BackupWorkspace _workspace = new();

    private readonly BackupArchive _archive = new(NullLogger<BackupArchive>.Instance);

    public void Dispose()
    {
        _workspace.Dispose();
    }

    private string ArchivePath => Path.Combine(_workspace.Root, "测试备份.zip");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void CreatingAnArchiveRecordsWhatWentIntoIt()
    {
        _workspace.WriteWork(@"星海\第一章.txt", "开篇");
        _workspace.WriteWork(@"星海\大纲.md", "大纲");

        BackupManifest manifest = _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        Assert.True(File.Exists(ArchivePath));
        Assert.Equal(BackupManifest.CurrentVersion, manifest.Version);
        Assert.Equal(2, manifest.FileCount);
        Assert.Equal(0, manifest.SkippedCount);
        Assert.True(manifest.TotalBytes > 0);
        Assert.Equal(BackupRegistration.ProjectsSourceKey, Assert.Single(manifest.Scopes).Key);
        Assert.True(manifest.IsReadable);
    }

    [Fact]
    public void TheManifestTravelsInsideTheArchive()
    {
        _workspace.WriteWork("正文.txt", "内容");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        BackupManifest? read = _archive.ReadManifest(ArchivePath);

        Assert.NotNull(read);
        Assert.Equal(1, read.FileCount);
        Assert.False(string.IsNullOrWhiteSpace(read.AppVersion));
        Assert.False(File.Exists(ArchivePath + JsonStore.TempSuffix));
    }

    [Fact]
    public void ChineseNamesAndNestedFoldersSurviveTheRoundTrip()
    {
        _workspace.WriteWork(@"星海\卷一\第一章 启程.txt", "原文");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        _workspace.WriteWork(@"星海\卷一\第一章 启程.txt", "改坏了");

        BackupRestoreResult result = _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal(1, result.Written);
        Assert.Equal(0, result.Skipped);
        Assert.Equal("原文", _workspace.ReadWork(@"星海\卷一\第一章 启程.txt"));
    }

    [Fact]
    public void RestoringLeavesFilesThatAreNotInTheArchiveAlone()
    {
        _workspace.WriteWork("旧稿.txt", "旧");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        _workspace.WriteWork("新稿.txt", "新");
        _workspace.WriteWork("旧稿.txt" + JsonStore.TempSuffix, "包外临时名文件");

        _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal("新", _workspace.ReadWork("新稿.txt"));
        Assert.Equal("旧", _workspace.ReadWork("旧稿.txt"));
        Assert.True(File.Exists(Path.Combine(_workspace.Works, "旧稿.txt" + JsonStore.TempSuffix)));
    }

    [Fact]
    public void EmptyFoldersComeBack()
    {
        string waiting = Path.Combine(_workspace.Works, @"星海\待写");

        Directory.CreateDirectory(waiting);
        _workspace.WriteWork(@"星海\第一章.txt", "开篇");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        Directory.Delete(waiting);

        _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.True(Directory.Exists(waiting));
    }

    [Fact]
    public void AChainOfEmptyFoldersComesBackWhole()
    {
        string leaf = Path.Combine(_workspace.Works, @"空卷\空章节");

        Directory.CreateDirectory(leaf);
        _workspace.WriteWork("正文.txt", "内容");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        Directory.Delete(Path.Combine(_workspace.Works, "空卷"), true);

        _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.True(Directory.Exists(leaf));
    }

    [Fact]
    public void TheManifestItselfIsNeverWrittenBackIntoTheWorksFolder()
    {
        _workspace.WriteWork("正文.txt", "内容");

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        BackupRestoreResult result = _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal(1, result.Written);
        Assert.Equal(0, result.Skipped);
        Assert.False(File.Exists(Path.Combine(_workspace.Works, BackupManifest.FileName)));
    }

    [Fact]
    public void RestoreProgressCountsFilesAndLeavesTheManifestOutOfTheTotal()
    {
        for (int index = 0; index < 4; index++)
        {
            _workspace.WriteWork($"第{index}章.txt", "内容");
        }

        _archive.Create(ArchivePath, [_workspace.Source], null, Token);

        RecordingProgress progress = new();

        _archive.Extract(ArchivePath, [_workspace.Source], progress, Token);

        Assert.Equal([25, 50, 75, 100], progress.Reported.ToArray());
    }

    [Fact]
    public void EntriesFromAnUnknownSourceAreSkippedInsteadOfGuessed()
    {
        WriteRawArchive(("对话/会话.json", "以后才有的东西"));

        BackupRestoreResult result = _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal(0, result.Written);
        Assert.Equal(1, result.Skipped);
    }

    [Fact]
    public void EntriesTryingToClimbOutOfTheTargetAreSkipped()
    {
        WriteRawArchive(("Projects/../逃出去.txt", "坏东西"));

        BackupRestoreResult result = _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal(0, result.Written);
        Assert.Equal(1, result.Skipped);
        Assert.False(File.Exists(Path.Combine(_workspace.Root, "逃出去.txt")));
    }

    [Fact]
    public void AnArchiveWrittenByANewerVersionIsRefused()
    {
        WriteRawManifest(new BackupManifest
        {
            Version = BackupManifest.CurrentVersion + 1,
            CreatedAt = DateTimeOffset.Now
        });

        BackupManifest? read = _archive.ReadManifest(ArchivePath);

        Assert.NotNull(read);
        Assert.False(read.IsReadable);
    }

    [Fact]
    public void SomethingThatIsNotOurArchiveHasNoManifest()
    {
        File.WriteAllText(ArchivePath, "根本不是压缩包");

        Assert.Null(_archive.ReadManifest(ArchivePath));
    }

    [Fact]
    public void CancellingLeavesNoHalfWrittenArchiveBehind()
    {
        _workspace.WriteWork("正文.txt", "内容");

        using CancellationTokenSource cancellation = new();

        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            _archive.Create(ArchivePath, [_workspace.Source], null, cancellation.Token));

        Assert.False(File.Exists(ArchivePath));
        Assert.False(File.Exists(ArchivePath + JsonStore.TempSuffix));
    }

    [Fact]
    public void ProgressNeverRepeatsTheSamePercent()
    {
        for (int index = 0; index < 12; index++)
        {
            _workspace.WriteWork($"第{index}章.txt", "内容");
        }

        RecordingProgress progress = new();

        _archive.Create(ArchivePath, [_workspace.Source], progress, Token);

        Assert.Equal(12, progress.Reported.Count);
        Assert.Equal(progress.Reported.Distinct().Count(), progress.Reported.Count);
        Assert.Equal(100, progress.Reported[^1]);
    }

    [Fact]
    public void AMissingSourceFolderStillProducesAReadableArchive()
    {
        BackupSource missing = new(
            BackupRegistration.ProjectsSourceKey,
            "作品",
            () => Path.Combine(_workspace.Root, "根本没有这个目录"));

        BackupManifest manifest = _archive.Create(ArchivePath, [missing], null, Token);

        Assert.Equal(0, manifest.FileCount);
        Assert.NotNull(_archive.ReadManifest(ArchivePath));
    }

    [Fact]
    public void RestoreDoesNotReadUnlistedLockedFiles()
    {
        WriteRawArchive(("Projects/正文.txt", "备份内容"));
        string unrelated = _workspace.WriteWork("不参与还原.txt", "保留内容");

        using FileStream locked = new(unrelated, FileMode.Open, FileAccess.Read, FileShare.None);

        BackupRestoreResult result = _archive.Extract(ArchivePath, [_workspace.Source], null, Token);

        Assert.Equal(1, result.Written);
        Assert.Equal("备份内容", _workspace.ReadWork("正文.txt"));
        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void CancellingStopsBeforeTheNextFileAndLeavesNoPartialFile()
    {
        WriteRawArchive(("Projects/第一章.txt", "备份一"), ("Projects/第二章.txt", "备份二"));
        _workspace.WriteWork("第一章.txt", "当前一");
        _workspace.WriteWork("第二章.txt", "当前二");

        using CancellationTokenSource cancellation = new();

        Assert.Throws<OperationCanceledException>(() =>
            _archive.Extract(ArchivePath, [_workspace.Source], new CancellingProgress(cancellation), cancellation.Token));

        Assert.Equal("备份一", _workspace.ReadWork("第一章.txt"));
        Assert.Equal("当前二", _workspace.ReadWork("第二章.txt"));
        Assert.Empty(Directory.EnumerateFiles(_workspace.Works, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void AWriteFailureKeepsTheFailedTargetAndUnrelatedFiles()
    {
        string conflictDirectory = Path.Combine(_workspace.Works, "冲突项");
        Directory.CreateDirectory(conflictDirectory);
        File.WriteAllText(Path.Combine(conflictDirectory, "包外.txt"), "保留内容");
        WriteRawArchive((BackupRegistration.ProjectsSourceKey + "/冲突项", "备份文件"));

        Exception failure = Assert.ThrowsAny<Exception>(() =>
            _archive.Extract(ArchivePath, [_workspace.Source], null, Token));

        Assert.True(failure is IOException or UnauthorizedAccessException);

        Assert.Equal("保留内容", File.ReadAllText(Path.Combine(conflictDirectory, "包外.txt")));
        Assert.True(Directory.Exists(conflictDirectory));
    }

    private sealed class CancellingProgress(CancellationTokenSource cancellation) : IProgress<int>
    {
        public void Report(int value)
        {
            if (value > 0)
            {
                cancellation.Cancel();
            }
        }
    }

    private void WriteRawArchive(params (string Entry, string Content)[] entries)
    {
        using FileStream stream = new(ArchivePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using ZipArchive zip = new(stream, ZipArchiveMode.Create, false, Encoding.UTF8);

        foreach ((string entry, string content) in entries)
        {
            using StreamWriter writer = new(zip.CreateEntry(entry).Open(), Encoding.UTF8);

            writer.Write(content);
        }
    }

    private void WriteRawManifest(BackupManifest manifest)
    {
        using FileStream stream = new(ArchivePath, FileMode.Create, FileAccess.Write, FileShare.None);
        using ZipArchive zip = new(stream, ZipArchiveMode.Create, false, Encoding.UTF8);
        using Stream target = zip.CreateEntry(BackupManifest.FileName).Open();

        JsonSerializer.Serialize(target, manifest, BackupManifest.TypeInfo);
    }
}

public class BackupPointStoreTests : IDisposable
{
    private readonly BackupWorkspace _workspace = new();

    private readonly BackupPointStore _points;

    public BackupPointStoreTests()
    {
        _points = _workspace.NewPoints();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _workspace.Dispose();
    }

    [Fact]
    public void RestorePointsLandInTheMirroredDataZone()
    {
        Assert.Equal(
            Path.Combine(_workspace.Root, "Framework", "Data", "Backup", "Data"),
            _points.DirectoryPath);
    }

    [Fact]
    public void NewPointsAreNamedSoTheyShowUpInTheListing()
    {
        DateTimeOffset moment = DateTimeOffset.Now;
        string name = Path.GetFileName(_points.Compose(moment));

        Assert.StartsWith("备份-", name);
        Assert.EndsWith(BackupPointStore.FileExtension, name);
        Assert.Contains(moment.LocalDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture), name);
    }

    [Fact]
    public void TwoPointsTakenInTheSameSecondDoNotOverwriteEachOther()
    {
        DateTimeOffset moment = DateTimeOffset.Now;

        string first = _points.Compose(moment);

        File.WriteAllText(first, "占位");

        string second = _points.Compose(moment);

        Assert.NotEqual(first, second);
        Assert.EndsWith("-2" + BackupPointStore.FileExtension, second);
    }

    [Fact]
    public void PointsAreListedNewestFirst()
    {
        Place("备份-20260101-000000.zip", new DateTime(2026, 1, 1));
        Place("备份-20260301-000000.zip", new DateTime(2026, 3, 1));
        Place("备份-20260201-000000.zip", new DateTime(2026, 2, 1));

        Assert.Equal(
            ["备份-20260301-000000.zip", "备份-20260201-000000.zip", "备份-20260101-000000.zip"],
            _points.List(Token).Select(point => Path.GetFileName(point.FilePath)).ToArray());
    }

    [Fact]
    public void FilesThatAreNotRestorePointsAreIgnored()
    {
        Place("备份-20260101-000000.zip", new DateTime(2026, 1, 1));

        File.WriteAllText(Path.Combine(_points.DirectoryPath, "随手放的.txt"), "无关");

        Assert.Single(_points.List(Token));
    }

    [Fact]
    public void APointWithoutAReadableManifestStillShowsUpAndSaysSo()
    {
        Place("备份-20260101-000000.zip", new DateTime(2026, 1, 1));

        BackupPoint point = Assert.Single(_points.List(Token));

        Assert.Null(point.Manifest);
        Assert.Equal(BackupText.PointUnreadable, point.Summary);
        Assert.False(string.IsNullOrWhiteSpace(point.CreatedText));
    }

    [Fact]
    public void TrimDeletesTheOldestBeyondTheRetainedCount()
    {
        PlaceFive();

        Assert.Equal(2, _points.Trim(3, null, Token));
        Assert.Equal(3, _points.List(Token).Count);
    }

    [Fact]
    public void TrimNeverDeletesThePointItWasToldToKeep()
    {
        PlaceFive();

        string oldest = Path.Combine(_points.DirectoryPath, "备份-20260101-000000.zip");

        Assert.Equal(1, _points.Trim(3, oldest, Token));
        Assert.True(File.Exists(oldest));
        Assert.Equal(4, _points.List(Token).Count);
    }

    [Fact]
    public void TrimAlwaysLeavesAtLeastOnePointEvenIfTheCountIsNonsense()
    {
        Place("备份-20260101-000000.zip", new DateTime(2026, 1, 1));
        Place("备份-20260102-000000.zip", new DateTime(2026, 1, 2));

        Assert.Equal(1, _points.Trim(0, null, Token));
        Assert.Single(_points.List(Token));
    }

    [Fact]
    public void ALockedPointReportsAFailedDeleteInsteadOfThrowing()
    {
        string path = Place("备份-20260101-000000.zip", new DateTime(2026, 1, 1));

        using FileStream holder = new(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.False(_points.TryDelete(path));
        Assert.True(File.Exists(path));
    }

    private void PlaceFive()
    {
        for (int day = 1; day <= 5; day++)
        {
            Place($"备份-2026010{day}-000000.zip", new DateTime(2026, 1, day));
        }
    }

    private string Place(string name, DateTime moment)
    {
        string path = Path.Combine(_points.DirectoryPath, name);

        File.WriteAllText(path, "占位");
        File.SetLastWriteTime(path, moment);

        return path;
    }
}

public class BackupServiceTests : IDisposable
{
    private readonly BackupWorkspace _workspace = new();

    private readonly BackupOptionsStore _options;

    private readonly BackupPointStore _points;

    private readonly BackupService _service;

    public BackupServiceTests()
    {
        _options = _workspace.NewOptions();
        _points = _workspace.NewPoints();
        _service = _workspace.NewService(_options, _points);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _workspace.Dispose();
    }

    [Fact]
    public async Task BackingUpCollectsWhatWasRegisteredAsASource()
    {
        _workspace.WriteWork(@"星海\第一章.txt", "开篇");

        BackupPoint point = await _service.CreateAsync(null, Token);

        Assert.True(File.Exists(point.FilePath));
        Assert.Equal(1, point.Manifest?.FileCount);
        Assert.Equal(_points.DirectoryPath, Path.GetDirectoryName(point.FilePath));
        Assert.Equal(BackupRegistration.ProjectsSourceKey, Assert.Single(_service.Sources).Key);
        Assert.Equal(point.FilePath, Assert.Single(await _service.ListAsync(Token)).FilePath);
    }

    [Fact]
    public async Task RestoringBacksUpTheCurrentContentBeforeOverwritingIt()
    {
        _workspace.WriteWork("正文.txt", "第一版");

        BackupPoint first = await _service.CreateAsync(null, Token);

        _workspace.WriteWork("正文.txt", "第二版");

        BackupRestoreResult result = await _service.RestoreAsync(first, null, Token);

        Assert.Equal(1, result.Written);
        Assert.Equal("第一版", _workspace.ReadWork("正文.txt"));
        Assert.Equal(2, (await _service.ListAsync(Token)).Count);
    }

    [Fact]
    public async Task TheSafetyBackupHoldsWhatWasThereJustBeforeTheRestore()
    {
        _workspace.WriteWork("正文.txt", "第一版");

        BackupPoint first = await _service.CreateAsync(null, Token);

        _workspace.WriteWork("正文.txt", "第二版");

        await _service.RestoreAsync(first, null, Token);

        BackupPoint safety = (await _service.ListAsync(Token)).First(point => point.FilePath != first.FilePath);

        await _service.RestoreAsync(safety, null, Token);

        Assert.Equal("第二版", _workspace.ReadWork("正文.txt"));
    }

    [Fact]
    public async Task RestoringNeverDeletesThePointItIsReadingFrom()
    {
        await _options.SaveAsync(new BackupOptions { RetainedCount = 3 });

        _workspace.WriteWork("正文.txt", "第一版");

        BackupPoint oldest = await _service.CreateAsync(null, Token);

        for (int round = 1; round <= 2; round++)
        {
            _workspace.WriteWork("正文.txt", "第" + round + "改");

            await _service.CreateAsync(null, Token);
        }

        await _service.RestoreAsync(oldest, null, Token);

        Assert.True(File.Exists(oldest.FilePath));
        Assert.Equal("第一版", _workspace.ReadWork("正文.txt"));
    }

    [Fact]
    public async Task ARefusingGuardStopsTheRestoreBeforeAnythingIsTouched()
    {
        _workspace.WriteWork("正文.txt", "第一版");

        BackupPoint first = await _service.CreateAsync(null, Token);

        _workspace.WriteWork("正文.txt", "第二版");

        List<string> steps = [];

        BackupService guarded = _workspace.NewService(
            _options,
            _points,
            new BackupGuard(() => "还有任务在跑", () => steps.Add("prepare"), () => steps.Add("settle")));

        InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(
            () => guarded.RestoreAsync(first, null, Token));

        Assert.Equal("还有任务在跑", refused.Message);
        Assert.Equal("还有任务在跑", guarded.Refusal());
        Assert.Empty(steps);
        Assert.Equal("第二版", _workspace.ReadWork("正文.txt"));
        Assert.Single(await guarded.ListAsync(Token));
    }

    [Fact]
    public async Task GuardsAreQuietenedBeforeTheRestoreAndReleasedAfterItEvenWhenItFails()
    {
        _workspace.WriteWork("正文.txt", "第一版");

        BackupPoint first = await _service.CreateAsync(null, Token);

        List<string> steps = [];

        BackupService guarded = _workspace.NewService(
            _options,
            _points,
            new BackupGuard(
                () => null,
                () => steps.Add("prepare:" + _workspace.ReadWork("正文.txt")),
                () => steps.Add("settle:" + _workspace.ReadWork("正文.txt"))));

        _workspace.WriteWork("正文.txt", "第二版");

        await guarded.RestoreAsync(first, null, Token);

        Assert.Equal(["prepare:第二版", "settle:第一版"], steps);

        steps.Clear();
        _workspace.Archive.FailExtract = true;

        await Assert.ThrowsAnyAsync<Exception>(() => guarded.RestoreAsync(first, null, Token));

        Assert.Equal(2, steps.Count);
        Assert.StartsWith("settle:", steps[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeletingRemovesJustThatPoint()
    {
        _workspace.WriteWork("正文.txt", "内容");

        BackupPoint first = await _service.CreateAsync(null, Token);
        BackupPoint second = await _service.CreateAsync(null, Token);

        Assert.True(await _service.DeleteAsync(first));
        Assert.Equal(second.FilePath, Assert.Single(await _service.ListAsync(Token)).FilePath);
    }

    [Fact]
    public void TheWorkNeverRunsOnTheCallingThread()
    {
        _workspace.WriteWork("正文.txt", "内容");

        int callingThread = Environment.CurrentManagedThreadId;
        RecordingProgress progress = new();

        Blocking.Wait(_service.CreateAsync(progress, token: Token));

        Assert.Equal(100, Assert.Single(progress.Reported));
        Assert.NotEqual(callingThread, Assert.Single(progress.Threads));
    }

    [Fact]
    public async Task ListingAgainDoesNotReopenArchivesThatHaveNotChanged()
    {
        _workspace.WriteWork("正文.txt", "内容");

        await _service.CreateAsync(null, Token);

        int afterBackup = _workspace.Archive.ManifestReads.Count;

        await _service.ListAsync(Token);
        await _service.ListAsync(Token);

        Assert.Equal(afterBackup, _workspace.Archive.ManifestReads.Count);
        Assert.Equal(1, afterBackup);
    }

    [Fact]
    public async Task AnArchiveReplacedOnDiskIsReadAgain()
    {
        _workspace.WriteWork("正文.txt", "内容");

        BackupPoint point = await _service.CreateAsync(null, Token);

        await _service.ListAsync(Token);

        int before = _workspace.Archive.ManifestReads.Count;

        File.WriteAllText(point.FilePath, "换成了别的东西");

        IReadOnlyList<BackupPoint> points = await _service.ListAsync(Token);

        Assert.True(_workspace.Archive.ManifestReads.Count > before);
        Assert.Null(Assert.Single(points).Manifest);
    }

    [Fact]
    public async Task AnUnreadableArchiveIsNotRememberedAsUnreadable()
    {
        File.WriteAllText(Path.Combine(_points.DirectoryPath, "备份-20260101-000000.zip"), "不是压缩包");

        await _service.ListAsync(Token);

        int before = _workspace.Archive.ManifestReads.Count;

        await _service.ListAsync(Token);

        Assert.True(_workspace.Archive.ManifestReads.Count > before);
    }

    [Fact]
    public async Task RetentionIsAppliedAfterEachBackup()
    {
        await _options.SaveAsync(new BackupOptions { RetainedCount = 3 });

        _workspace.WriteWork("正文.txt", "内容");

        for (int round = 0; round < 5; round++)
        {
            await _service.CreateAsync(null, Token);
        }

        Assert.Equal(3, (await _service.ListAsync(Token)).Count);
    }
}

public class BackupViewModelTests : IDisposable
{
    private readonly BackupWorkspace _workspace = new();

    private readonly BackupOptionsStore _options;

    private readonly BackupPointStore _points;

    private readonly BackupService _service;

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingConfirm _confirm = new();

    private readonly RecordingNotifier _notifier = new();

    public BackupViewModelTests()
    {
        _options = _workspace.NewOptions();
        _points = _workspace.NewPoints();
        _service = _workspace.NewService(_options, _points);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _workspace.Dispose();
    }

    [Fact]
    public async Task RestorePointsAreListedWhenThePageOpensNotInTheConstructor()
    {
        _workspace.WriteWork("正文.txt", "内容");

        await _service.CreateAsync(null, Token);

        BackupViewModel viewModel = Create();

        Assert.Empty(viewModel.Points);
        Assert.Equal(BackupText.PointNone, viewModel.PointsHint);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Points);
        Assert.Equal(string.Empty, viewModel.PointsHint);
        Assert.NotNull(viewModel.SelectedPoint);
    }

    [Fact]
    public async Task BackingUpAddsARestorePointAndTellsTheUser()
    {
        _workspace.WriteWork("正文.txt", "内容");

        BackupViewModel viewModel = Create();

        await viewModel.CreateBackupCommand.ExecuteAsync(null);

        Assert.Single(viewModel.Points);
        Assert.Equal(BackupText.StatusBackedUp(1), viewModel.Status);
        Assert.Equal(NotificationLevel.Success, Assert.Single(_notifier.Shown).Level);
        Assert.False(viewModel.IsBusy);
        Assert.NotNull(viewModel.SelectedPoint);
    }

    [Fact]
    public async Task AFailedBackupBecomesStatusTextInsteadOfACrash()
    {
        _workspace.Archive.FailCreate = true;

        BackupViewModel viewModel = Create();

        await viewModel.CreateBackupCommand.ExecuteAsync(null);

        Assert.Equal(BackupText.StatusFailed, viewModel.Status);
        Assert.Empty(_notifier.Shown);
        Assert.Empty(viewModel.Points);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task RestoringAsksBeforeOverwritingAnything()
    {
        BackupViewModel viewModel = await WithOnePoint();

        _workspace.WriteWork("正文.txt", "改坏了");

        await viewModel.RestoreCommand.ExecuteAsync(null);

        ConfirmRequest request = Assert.Single(_confirm.Asked);

        Assert.Equal(BackupText.RestoreTitle, request.Title);
        Assert.Equal(BackupText.RestoreConfirm, request.ConfirmText);
        Assert.Equal("第一版", _workspace.ReadWork("正文.txt"));
        Assert.Equal(BackupText.StatusRestored(1), viewModel.Status);
    }

    [Fact]
    public async Task SayingNoToTheConfirmationRestoresNothing()
    {
        BackupViewModel viewModel = await WithOnePoint();

        _confirm.Answer = false;
        _workspace.WriteWork("正文.txt", "改坏了");

        await viewModel.RestoreCommand.ExecuteAsync(null);

        Assert.Equal("改坏了", _workspace.ReadWork("正文.txt"));
        Assert.Empty(_workspace.Archive.Extracted);
        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public async Task APointWithoutAManifestIsRefusedWithAReason()
    {
        BackupViewModel viewModel = Create();

        File.WriteAllText(Path.Combine(_points.DirectoryPath, "备份-20260101-000000.zip"), "不是压缩包");

        await viewModel.RefreshCommand.ExecuteAsync(null);
        await viewModel.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(BackupText.StatusUnreadable, viewModel.Status);
        Assert.Empty(_confirm.Asked);
        Assert.Empty(_workspace.Archive.Extracted);
    }

    [Fact]
    public async Task NothingSelectedIsSaidOutLoudInsteadOfDoingNothing()
    {
        BackupViewModel viewModel = Create();

        Assert.False(viewModel.RestoreCommand.CanExecute(null));
        Assert.False(viewModel.DeleteCommand.CanExecute(null));

        await viewModel.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(BackupText.StatusNothingSelected, viewModel.Status);

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(BackupText.StatusNothingSelected, viewModel.Status);
        Assert.Empty(_confirm.Asked);
    }

    [Fact]
    public async Task DeletingAsksAndThenDropsTheSelectedPoint()
    {
        BackupViewModel viewModel = await WithOnePoint();

        await viewModel.DeleteCommand.ExecuteAsync(null);

        Assert.Single(_confirm.Asked);
        Assert.Empty(viewModel.Points);
        Assert.Equal(BackupText.StatusDeleted, viewModel.Status);
        Assert.Equal(BackupText.PointNone, viewModel.PointsHint);
    }

    [Fact]
    public async Task SaveIsDisabledUntilTheRetainedCountChanges()
    {
        BackupViewModel viewModel = Create();

        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.RetainedCount = 20;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.Equal(20, _workspace.NewOptions().Current.RetainedCount);
    }

    [Fact]
    public void ResetRestoresTheDefaultWithoutSaving()
    {
        BackupViewModel viewModel = Create();

        viewModel.RetainedCount = 50;
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(BackupOptions.DefaultRetainedCount, viewModel.RetainedCount);
        Assert.Equal(FormText.StatusReset, viewModel.Status);
        Assert.Equal(BackupOptions.DefaultRetainedCount, _workspace.NewOptions().Current.RetainedCount);
    }

    [Fact]
    public async Task TheTwoOpenButtonsPointAtTheirOwnZones()
    {
        BackupViewModel viewModel = Create();

        await viewModel.OpenBackupDirectoryCommand.ExecuteAsync(null);
        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal([_points.DirectoryPath, _options.DirectoryPath], _shell.Opened.ToArray());
        Assert.Equal(_points.DirectoryPath, viewModel.BackupDirectory);
        Assert.Equal(_options.FilePath, viewModel.OptionsFilePath);
    }

    [Fact]
    public void WhatGetsBackedUpComesFromRegistrationNotFromAHardCodedPath()
    {
        BackupSource source = Assert.Single(Create().Sources);

        Assert.Equal(BackupRegistration.ProjectsSourceKey, source.Key);
        Assert.Equal(_workspace.Works, source.RootPath);
        Assert.False(string.IsNullOrWhiteSpace(source.DisplayName));
        Assert.False(string.IsNullOrWhiteSpace(BackupText.SourceProjects));
    }

    private BackupViewModel Create()
    {
        return new BackupViewModel(
            _service,
            _options,
            _shell,
            _confirm,
            _notifier,
            NullLogger<BackupViewModel>.Instance);
    }

    private async Task<BackupViewModel> WithOnePoint()
    {
        _workspace.WriteWork("正文.txt", "第一版");

        await _service.CreateAsync(null, Token);

        BackupViewModel viewModel = Create();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        return viewModel;
    }
}
