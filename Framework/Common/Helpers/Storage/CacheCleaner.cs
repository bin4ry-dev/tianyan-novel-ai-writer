using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Framework.Common.Helpers.Storage;

public sealed record CacheFolder(string Path, long Bytes, int FileCount);

public sealed record CacheUsage(
    long Bytes,
    int FileCount,
    int SkippedCount,
    IReadOnlyList<CacheFolder> Folders)
{
    public int DirectoryCount => Folders.Count;
}

public sealed record CacheCleanResult(long Bytes, int FileCount, int DirectoryCount, int SkippedCount);

public interface ICacheCleaner
{
    Task<CacheUsage> MeasureAsync(CancellationToken token = default);

    Task<CacheCleanResult> CleanAsync(IProgress<int>? progress = null, CancellationToken token = default);
}

public sealed class CacheCleaner : ICacheCleaner
{
    public const string ZoneFolderName = nameof(StorageZone.Cache);

    public static IReadOnlyList<StorageLayer> SweptLayers { get; } =
    [
        StorageLayer.Framework,
        StorageLayer.Modules,
        StorageLayer.Services
    ];

    private readonly IStoragePathHelper _paths;

    private readonly ILogger<CacheCleaner> _logger;

    public CacheCleaner(IStoragePathHelper paths, ILogger<CacheCleaner> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public Task<CacheUsage> MeasureAsync(CancellationToken token = default)
    {
        return Task.Run(() => Measure(token), token);
    }

    public Task<CacheCleanResult> CleanAsync(IProgress<int>? progress = null, CancellationToken token = default)
    {
        return Task.Run(() => Clean(progress, token), token);
    }

    private CacheUsage Measure(CancellationToken token)
    {
        Tally tally = new();
        List<DirectoryInfo> targets = Locate(tally, token);
        List<CacheFolder> folders = new(targets.Count);
        long bytes = 0;
        int files = 0;

        foreach (DirectoryInfo target in targets)
        {
            Tally weighed = new();

            Weigh(target, weighed, token);

            folders.Add(new CacheFolder(target.FullName, weighed.Bytes, weighed.Files));

            bytes += weighed.Bytes;
            files += weighed.Files;
            tally.Skipped += weighed.Skipped;
        }

        return new CacheUsage(bytes, files, tally.Skipped, folders);
    }

    private CacheCleanResult Clean(IProgress<int>? progress, CancellationToken token)
    {
        Tally tally = new();
        List<DirectoryInfo> targets = Locate(tally, token);
        int reported = -1;

        Report(progress, 0, ref reported);

        for (int index = 0; index < targets.Count; index++)
        {
            Empty(targets[index], tally, token);

            Report(progress, (index + 1) * 100 / targets.Count, ref reported);
        }

        if (tally.Files > 0 || tally.Skipped > 0)
        {
            _logger.LogInformation(
                "清理缓存完成，删除 {FileCount} 个文件释放 {Bytes} 字节，跳过 {SkippedCount} 个条目",
                tally.Files,
                tally.Bytes,
                tally.Skipped);
        }

        return new CacheCleanResult(tally.Bytes, tally.Files, targets.Count, tally.Skipped);
    }

    private static void Report(IProgress<int>? progress, int percent, ref int reported)
    {
        if (progress is null || percent == reported)
        {
            return;
        }

        reported = percent;

        progress.Report(percent);
    }

    private List<DirectoryInfo> Locate(Tally tally, CancellationToken token)
    {
        List<DirectoryInfo> targets = [];
        Stack<DirectoryInfo> pending = new();

        foreach (StorageLayer layer in SweptLayers)
        {
            token.ThrowIfCancellationRequested();

            DirectoryInfo root = new(_paths.GetLayerRoot(layer));

            if (!root.Exists)
            {
                continue;
            }

            pending.Push(root);

            while (pending.TryPop(out DirectoryInfo? directory))
            {
                token.ThrowIfCancellationRequested();

                foreach (DirectoryInfo child in Children(directory, tally))
                {
                    token.ThrowIfCancellationRequested();

                    if (IsLinked(child, tally))
                    {
                        continue;
                    }

                    if (string.Equals(child.Name, ZoneFolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        targets.Add(child);
                    }
                    else
                    {
                        pending.Push(child);
                    }
                }
            }
        }

        return targets;
    }

    private void Weigh(DirectoryInfo target, Tally tally, CancellationToken token)
    {
        Stack<DirectoryInfo> pending = new();

        pending.Push(target);

        while (pending.TryPop(out DirectoryInfo? directory))
        {
            token.ThrowIfCancellationRequested();

            foreach (FileSystemInfo entry in Entries(directory, tally))
            {
                token.ThrowIfCancellationRequested();

                if (entry is DirectoryInfo child)
                {
                    if (!IsLinked(child, tally))
                    {
                        pending.Push(child);
                    }
                }
                else if (entry is FileInfo file && TryLength(file, tally, out long bytes))
                {
                    tally.Bytes += bytes;
                    tally.Files++;
                }
            }
        }
    }

    private void Empty(DirectoryInfo target, Tally tally, CancellationToken token)
    {
        List<DirectoryInfo> folders = [];
        Stack<DirectoryInfo> pending = new();

        pending.Push(target);

        while (pending.TryPop(out DirectoryInfo? directory))
        {
            token.ThrowIfCancellationRequested();

            foreach (FileSystemInfo entry in Entries(directory, tally))
            {
                token.ThrowIfCancellationRequested();

                if (entry is DirectoryInfo child)
                {
                    if (IsLinked(child, tally))
                    {
                        continue;
                    }

                    folders.Add(child);
                    pending.Push(child);
                }
                else if (entry is FileInfo file)
                {
                    Remove(file, tally);
                }
            }
        }

        for (int index = folders.Count - 1; index >= 0; index--)
        {
            token.ThrowIfCancellationRequested();

            Remove(folders[index], tally);
        }
    }

    private void Remove(FileInfo file, Tally tally)
    {
        long bytes;

        try
        {
            bytes = file.Length;

            Unlock(file);

            file.Delete();
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理删不掉文件 {Path}", file.FullName);

            tally.Skipped++;

            return;
        }

        tally.Bytes += bytes;
        tally.Files++;
    }

    private void Remove(DirectoryInfo directory, Tally tally)
    {
        try
        {
            Unlock(directory);

            directory.Delete(false);
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理删不掉目录 {Path}", directory.FullName);

            tally.Skipped++;
        }
    }

    private IReadOnlyList<DirectoryInfo> Children(DirectoryInfo directory, Tally tally)
    {
        try
        {
            return directory.GetDirectories();
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理跳过读不到的目录 {Path}", directory.FullName);

            tally.Skipped++;

            return [];
        }
    }

    private IReadOnlyList<FileSystemInfo> Entries(DirectoryInfo directory, Tally tally)
    {
        try
        {
            return directory.GetFileSystemInfos();
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理跳过读不到的目录 {Path}", directory.FullName);

            tally.Skipped++;

            return [];
        }
    }

    private bool IsLinked(DirectoryInfo directory, Tally tally)
    {
        try
        {
            if ((directory.Attributes & FileAttributes.ReparsePoint) == 0)
            {
                return false;
            }
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理跳过读不到属性的目录 {Path}", directory.FullName);

            tally.Skipped++;

            return true;
        }

        _logger.LogWarning("缓存清理跳过链接目录 {Path}", directory.FullName);

        tally.Skipped++;

        return true;
    }

    private bool TryLength(FileInfo file, Tally tally, out long bytes)
    {
        try
        {
            bytes = file.Length;

            return true;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "缓存清理读不到文件大小 {Path}", file.FullName);

            tally.Skipped++;
            bytes = 0;

            return false;
        }
    }

    private static void Unlock(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
    }

    private static bool IsExpected(Exception failure)
    {
        return failure is IOException or UnauthorizedAccessException;
    }

    private sealed class Tally
    {
        public long Bytes;

        public int Files;

        public int Skipped;
    }
}
