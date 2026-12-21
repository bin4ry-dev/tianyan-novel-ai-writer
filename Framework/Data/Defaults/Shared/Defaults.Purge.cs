using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Data.Defaults;

public static class PurgeAreas
{
    public const string Framework = "Framework";

    public const string Modules = "Modules";

    public const string Services = "Services";

    public const string Log = "Log";

    public static IReadOnlyList<string> Order { get; } = [Framework, Modules, Services, Log];
}

public sealed record PurgeArea(string Key, string Root);

public sealed record PurgeResult(int Areas, int Skipped)
{
    public string Describe()
    {
        return Skipped == 0
            ? DefaultsText.StatusPurged(Areas)
            : DefaultsText.StatusPurgedWithSkips(Areas, Skipped);
    }
}

public interface IDefaultsPurge
{
    IReadOnlyList<PurgeArea> Areas();

    IReadOnlyList<string> Children(string key);

    Task<PurgeResult> PurgeAsync(IReadOnlySet<string> keys, IProgress<int>? progress, CancellationToken token);
}

public sealed class DefaultsPurge : IDefaultsPurge
{
    private readonly IStoragePathHelper _paths;

    private readonly ILogger<DefaultsPurge> _logger;

    public DefaultsPurge(IStoragePathHelper paths, ILogger<DefaultsPurge> logger)
    {
        _paths = paths;
        _logger = logger;
    }

    public IReadOnlyList<PurgeArea> Areas()
    {
        return [.. PurgeAreas.Order.Select(key => new PurgeArea(key, Path.Combine(_paths.Root, key)))];
    }

    public IReadOnlyList<string> Children(string key)
    {
        if (!PurgeAreas.Order.Contains(key))
        {
            return [];
        }

        string root = Path.Combine(_paths.Root, key);

        try
        {
            DirectoryInfo info = new(root);

            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return [];
            }

            return
            [
                .. info.EnumerateDirectories().Select(child => child.Name)
                    .Concat(info.EnumerateFiles().Select(file => file.Name))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            ];
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "清理预览读不到目录 {Path}", root);

            return [];
        }
    }

    public Task<PurgeResult> PurgeAsync(IReadOnlySet<string> keys, IProgress<int>? progress, CancellationToken token)
    {
        return Task.Run(() => Purge(keys, progress, token), token);
    }

    private PurgeResult Purge(IReadOnlySet<string> keys, IProgress<int>? progress, CancellationToken token)
    {
        List<PurgeArea> targets = [.. Areas().Where(area => keys.Contains(area.Key))];

        if (targets.Count == 0)
        {
            return new PurgeResult(0, 0);
        }

        Tally tally = new();
        int reported = -1;

        Report(progress, 0, ref reported);

        for (int index = 0; index < targets.Count; index++)
        {
            token.ThrowIfCancellationRequested();

            DirectoryInfo root = new(targets[index].Root);

            if (root.Exists && !IsLinked(root, tally))
            {
                Empty(root, tally, token);

                tally.Areas++;
            }

            Report(progress, (index + 1) * 100 / targets.Count, ref reported);
        }

        _logger.LogInformation("清理完成，清空 {Areas} 个区域，跳过 {Skipped} 个条目", tally.Areas, tally.Skipped);

        return new PurgeResult(tally.Areas, tally.Skipped);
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
        try
        {
            Unlock(file);

            file.Delete();
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "清理删不掉文件 {Path}", file.FullName);

            tally.Skipped++;
        }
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
            _logger.LogWarning(failure, "清理删不掉目录 {Path}", directory.FullName);

            tally.Skipped++;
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
            _logger.LogWarning(failure, "清理跳过读不到的目录 {Path}", directory.FullName);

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
            _logger.LogWarning(failure, "清理跳过读不到属性的目录 {Path}", directory.FullName);

            tally.Skipped++;

            return true;
        }

        _logger.LogWarning("清理跳过链接目录 {Path}", directory.FullName);

        tally.Skipped++;

        return true;
    }

    private static void Unlock(FileSystemInfo entry)
    {
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0)
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }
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

    private static bool IsExpected(Exception failure)
    {
        return failure is IOException or UnauthorizedAccessException;
    }

    private sealed class Tally
    {
        public int Areas;

        public int Skipped;
    }
}
