using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Data.Backup;

public sealed record BackupPoint(string FilePath, DateTimeOffset CreatedAt, long Bytes, BackupManifest? Manifest)
{
    public string CreatedText => CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public string Summary => Manifest is null
        ? BackupText.PointUnreadable
        : Manifest.SkippedCount == 0
            ? BackupText.PointSummary(Manifest.FileCount, BackupSize.Describe(Bytes))
            : BackupText.PointSummaryWithSkips(Manifest.FileCount, BackupSize.Describe(Bytes), Manifest.SkippedCount);
}

public static class BackupSize
{
    private const double Kilobyte = 1024d;

    private const double Megabyte = 1024d * 1024d;

    public static string Describe(long bytes)
    {
        return bytes < Megabyte
            ? BackupText.SizeKilobytes(bytes / Kilobyte)
            : BackupText.SizeMegabytes(bytes / Megabyte);
    }
}

public sealed class BackupPointStore
{
    public const string FileNamePattern = "备份-{0:yyyyMMdd-HHmmss}";

    public const string FileSearchPattern = "备份-*.zip";

    public const string FileExtension = ".zip";

    private readonly IStoragePathHelper _paths;

    private readonly IBackupArchive _archive;

    private readonly ILogger<BackupPointStore> _logger;

    private volatile Dictionary<string, BackupManifest> _manifests = new(StringComparer.OrdinalIgnoreCase);

    public BackupPointStore(IStoragePathHelper paths, IBackupArchive archive, ILogger<BackupPointStore> logger)
    {
        _paths = paths;
        _archive = archive;
        _logger = logger;
    }

    public string DirectoryPath =>
        _paths.GetFeaturePath(StorageLayer.Framework, BackupOptionsStore.FeaturePath, StorageZone.Data);

    public IReadOnlyList<BackupPoint> List(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();

        DirectoryInfo directory = new(DirectoryPath);

        if (!directory.Exists)
        {
            return [];
        }

        Dictionary<string, BackupManifest> known = _manifests;
        Dictionary<string, BackupManifest> seen = new(known.Count, StringComparer.OrdinalIgnoreCase);
        List<BackupPoint> points = [];

        foreach (FileInfo file in directory.GetFiles(FileSearchPattern, SearchOption.TopDirectoryOnly))
        {
            token.ThrowIfCancellationRequested();

            string key = CacheKey(file);

            if (!known.TryGetValue(key, out BackupManifest? manifest))
            {
                manifest = _archive.ReadManifest(file.FullName);
            }

            if (manifest is not null)
            {
                seen[key] = manifest;
            }

            points.Add(new BackupPoint(
                file.FullName,
                manifest?.CreatedAt ?? new DateTimeOffset(file.LastWriteTime),
                file.Length,
                manifest));
        }

        _manifests = seen;

        return [.. points.OrderByDescending(point => point.CreatedAt).ThenBy(point => point.FilePath, StringComparer.Ordinal)];
    }

    private static string CacheKey(FileInfo file)
    {
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{file.FullName}|{file.Length}|{file.LastWriteTimeUtc.Ticks}");
    }

    public string Compose(DateTimeOffset moment)
    {
        string stem = Path.Combine(
            DirectoryPath,
            string.Format(CultureInfo.InvariantCulture, FileNamePattern, moment.LocalDateTime));

        string candidate = stem + FileExtension;
        int ordinal = 2;

        while (File.Exists(candidate))
        {
            candidate = stem + "-" + ordinal.ToString(CultureInfo.InvariantCulture) + FileExtension;
            ordinal++;
        }

        return candidate;
    }

    public bool TryDelete(string filePath)
    {
        try
        {
            File.Delete(filePath);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "删除还原点失败 {Path}", filePath);

            return false;
        }
    }

    public int Trim(int retained, string? keep, CancellationToken token = default)
    {
        int deleted = 0;

        foreach (BackupPoint point in List(token).Skip(Math.Max(1, retained)))
        {
            token.ThrowIfCancellationRequested();

            if (keep is not null && string.Equals(point.FilePath, keep, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (TryDelete(point.FilePath))
            {
                deleted++;
            }
        }

        return deleted;
    }
}
