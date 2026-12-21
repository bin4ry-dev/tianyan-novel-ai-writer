using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Storage;

public class CacheCleanerTests : IDisposable
{
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    private readonly CacheWorkspace _workspace = new();

    private readonly CacheCleaner _cleaner;

    public CacheCleanerTests()
    {
        _cleaner = _workspace.NewCleaner();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _workspace.Dispose();
    }

    [Fact]
    public void TheSweptLayersAreExactlyTheDeclaredStorageLayers()
    {
        Assert.Equal(Enum.GetValues<StorageLayer>(), CacheCleaner.SweptLayers);
        Assert.Equal(nameof(StorageZone.Cache), CacheCleaner.ZoneFolderName);
    }

    [Fact]
    public async Task EmptyStorageMeasuresZeroAndCleansNothing()
    {
        CacheUsage usage = await _cleaner.MeasureAsync(Token);

        Assert.Equal(0, usage.Bytes);
        Assert.Equal(0, usage.FileCount);
        Assert.Equal(0, usage.DirectoryCount);
        Assert.Equal(0, usage.SkippedCount);
        Assert.Empty(usage.Folders);

        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.Equal(0, result.FileCount);
        Assert.Equal(0, result.SkippedCount);
    }

    [Fact]
    public async Task OnlyTheContentUnderCacheDisappears()
    {
        string settings = _workspace.Paths.GetFeaturePath(
            StorageLayer.Framework,
            @"Appearance\Themes",
            StorageZone.Settings);

        string data = _workspace.Paths.GetFeaturePath(
            StorageLayer.Framework,
            @"Data\Backup",
            StorageZone.Data);

        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");
        string works = _workspace.Cache(StorageLayer.Modules, "Works");

        string keptSettings = _workspace.Write(settings, "主题.json", "配置");
        string keptData = _workspace.Write(data, "备份-20260828.zip", "还原点");
        string keptWork = _workspace.Write(_workspace.Paths.ProjectsRoot, @"星海\第一章.txt", "开篇");
        string keptLog = _workspace.Write(_workspace.Paths.LogRoot, "天衍-20260828.log", "日志");

        string goneIndex = _workspace.Write(cache, "向量.idx", "索引");
        string goneProbe = _workspace.Write(works, @"探测\能力.json", "探测");

        await _cleaner.CleanAsync(token: Token);

        Assert.True(File.Exists(keptSettings));
        Assert.True(File.Exists(keptData));
        Assert.True(File.Exists(keptWork));
        Assert.True(File.Exists(keptLog));
        Assert.Equal("开篇", File.ReadAllText(keptWork));

        Assert.False(File.Exists(goneIndex));
        Assert.False(File.Exists(goneProbe));
    }

    [Fact]
    public async Task ADirectoryNamedCacheInsideProjectsIsNeverTouched()
    {
        string trap = _workspace.Write(
            _workspace.Paths.ProjectsRoot,
            @"星海\Cache\设定.md",
            "用户自己建的目录");

        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");

        _workspace.Write(cache, "向量.idx", "索引");

        CacheUsage usage = await _cleaner.MeasureAsync(Token);
        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.True(File.Exists(trap));
        Assert.Equal("用户自己建的目录", File.ReadAllText(trap));
        Assert.DoesNotContain(_workspace.Paths.ProjectsRoot, usage.Folders.Select(folder => folder.Path));
        Assert.Equal(1, usage.DirectoryCount);
        Assert.Equal(1, result.FileCount);
    }

    [Fact]
    public async Task MeasureReportsExactlyWhatCleanWillFree()
    {
        string cache = _workspace.Cache(StorageLayer.Services, @"Framework\AI");

        string first = _workspace.Write(cache, "一.bin", new string('内', 100));
        string second = _workspace.Write(cache, @"深\二.bin", new string('容', 50));

        long expected = new FileInfo(first).Length + new FileInfo(second).Length;

        CacheUsage usage = await _cleaner.MeasureAsync(Token);

        Assert.Equal(expected, usage.Bytes);
        Assert.Equal(2, usage.FileCount);
        Assert.Equal(cache, Assert.Single(usage.Folders).Path);

        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.Equal(expected, result.Bytes);
        Assert.Equal(2, result.FileCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Equal(0, (await _cleaner.MeasureAsync(Token)).Bytes);
    }

    [Fact]
    public async Task CacheDirectoriesThemselvesSurviveSoTheirOwnersKeepWriting()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");

        _workspace.Write(cache, @"深\更深\向量.idx", "索引");

        await _cleaner.CleanAsync(token: Token);

        Assert.True(Directory.Exists(cache));
        Assert.Empty(Directory.EnumerateFileSystemEntries(cache));
        Assert.Equal(cache, _workspace.Cache(StorageLayer.Framework, @"Services\AI"));

        File.WriteAllText(Path.Combine(cache, "重建.idx"), "重新算出来的");

        Assert.True(File.Exists(Path.Combine(cache, "重建.idx")));
    }

    [Fact]
    public async Task EveryStorageLayerIsSwept()
    {
        _workspace.Write(_workspace.Cache(StorageLayer.Framework, @"Services\AI"), "一.bin", "一");
        _workspace.Write(_workspace.Cache(StorageLayer.Modules, "Works"), "二.bin", "二");
        _workspace.Write(_workspace.Cache(StorageLayer.Services, @"Framework\AI"), "三.bin", "三");

        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.Equal(3, result.DirectoryCount);
        Assert.Equal(3, result.FileCount);
        Assert.Equal(0, result.SkippedCount);
    }

    [Fact]
    public async Task ReadOnlyFilesAreStillDeleted()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");
        string locked = _workspace.Write(cache, "只读.idx", "索引");

        File.SetAttributes(locked, FileAttributes.ReadOnly);

        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.False(File.Exists(locked));
        Assert.Equal(1, result.FileCount);
        Assert.Equal(0, result.SkippedCount);
    }

    [Fact]
    public async Task AFileHeldOpenIsSkippedWithoutFailingTheRest()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");

        string held = _workspace.Write(cache, "占用中.idx", "索引");
        string free = _workspace.Write(cache, @"旁边\空闲.idx", "索引");

        RecordingLogger<CacheCleaner> logger = new();
        CacheCleaner cleaner = new(_workspace.Paths, logger);

        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            CacheCleanResult result = await cleaner.CleanAsync(token: Token);

            Assert.Equal(1, result.FileCount);
            Assert.True(result.SkippedCount >= 1);
        }

        Assert.True(File.Exists(held));
        Assert.False(File.Exists(free));
        Assert.Contains(logger.Messages, message => message.Contains("缓存清理删不掉文件", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancellingBeforeAnyWorkDeletesNothing()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");
        string kept = _workspace.Write(cache, "向量.idx", "索引");

        using CancellationTokenSource source = new();

        await source.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _cleaner.CleanAsync(token: source.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _cleaner.MeasureAsync(source.Token));

        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void SweepingNeverRunsOnTheCallingThread()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");

        _workspace.Write(cache, "向量.idx", "索引");

        RecordingLogger<CacheCleaner> logger = new();
        CacheCleaner cleaner = new(_workspace.Paths, logger);

        Assert.True(Blocking.Wait(cleaner.CleanAsync(token: Token), Budget));
        Assert.NotEmpty(logger.Threads);
        Assert.All(logger.Threads, thread => Assert.NotEqual(Environment.CurrentManagedThreadId, thread));
    }

    [Fact]
    public async Task EachCacheDirectoryReportsItsOwnSizeSoTheListCanShowWhatIsWhere()
    {
        string ai = _workspace.Cache(StorageLayer.Services, @"Framework\AI");
        string works = _workspace.Cache(StorageLayer.Modules, "Works");

        string index = _workspace.Write(ai, "向量.idx", new string('内', 200));
        string probe = _workspace.Write(works, @"探测\能力.json", "探测");

        CacheUsage usage = await _cleaner.MeasureAsync(Token);

        CacheFolder first = Assert.Single(usage.Folders, folder => folder.Path == ai);
        CacheFolder second = Assert.Single(usage.Folders, folder => folder.Path == works);

        Assert.Equal(new FileInfo(index).Length, first.Bytes);
        Assert.Equal(1, first.FileCount);
        Assert.Equal(new FileInfo(probe).Length, second.Bytes);
        Assert.Equal(1, second.FileCount);

        Assert.Equal(usage.Bytes, first.Bytes + second.Bytes);
        Assert.Equal(usage.FileCount, first.FileCount + second.FileCount);
        Assert.Equal(usage.DirectoryCount, usage.Folders.Count);
    }

    [Fact]
    public async Task ProgressWalksFromZeroToAHundredAndReportsEachValueOnce()
    {
        _workspace.Write(_workspace.Cache(StorageLayer.Framework, @"Services\AI"), "一.bin", "一");
        _workspace.Write(_workspace.Cache(StorageLayer.Modules, "Works"), "二.bin", "二");
        _workspace.Write(_workspace.Cache(StorageLayer.Services, @"Framework\AI"), "三.bin", "三");

        RecordingProgress progress = new();

        await _cleaner.CleanAsync(progress, Token);

        Assert.Equal(0, progress.Reported[0]);
        Assert.Equal(100, progress.Reported[^1]);
        Assert.Equal(progress.Reported, progress.Reported.Distinct());
        Assert.Equal(progress.Reported, progress.Reported.OrderBy(percent => percent));
    }

    [Fact]
    public async Task CleaningWithoutAProgressReporterStillWorks()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");

        _workspace.Write(cache, "向量.idx", "索引");

        CacheCleanResult result = await _cleaner.CleanAsync(null, Token);

        Assert.Equal(1, result.FileCount);
    }

    [Fact]
    public async Task LinkedDirectoriesAreNotFollowed()
    {
        string cache = _workspace.Cache(StorageLayer.Framework, @"Services\AI");
        string outside = _workspace.Write(_workspace.Paths.ProjectsRoot, @"星海\第一章.txt", "开篇");
        string link = Path.Combine(cache, "指向作品");

        try
        {
            Directory.CreateSymbolicLink(link, Path.Combine(_workspace.Paths.ProjectsRoot, "星海"));
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("本机不允许创建目录链接");
        }

        CacheCleanResult result = await _cleaner.CleanAsync(token: Token);

        Assert.True(File.Exists(outside));
        Assert.Equal("开篇", File.ReadAllText(outside));
        Assert.Equal(0, result.FileCount);
        Assert.True(result.SkippedCount >= 1);
    }
}
