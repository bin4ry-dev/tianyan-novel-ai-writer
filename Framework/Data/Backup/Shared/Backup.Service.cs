using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.Data.Backup;

public sealed class BackupService
{
    private readonly BackupOptionsStore _options;

    private readonly BackupPointStore _points;

    private readonly IBackupArchive _archive;

    private readonly IReadOnlyList<BackupSource> _sources;

    private readonly IReadOnlyList<BackupGuard> _guards;

    private readonly ILogger<BackupService> _logger;

    public BackupService(
        BackupOptionsStore options,
        BackupPointStore points,
        IBackupArchive archive,
        IEnumerable<BackupSource> sources,
        IEnumerable<BackupGuard> guards,
        ILogger<BackupService> logger)
    {
        _options = options;
        _points = points;
        _archive = archive;
        _sources = [.. sources];
        _guards = [.. guards];
        _logger = logger;
    }

    public string? Refusal()
    {
        foreach (BackupGuard guard in _guards)
        {
            if (guard.Refusal() is { Length: > 0 } reason)
            {
                return reason;
            }
        }

        return null;
    }

    public BackupOptions Stored => _options.Current;

    public IReadOnlyList<BackupSource> Sources => _sources;

    public string DirectoryPath => _points.DirectoryPath;

    public async Task<IReadOnlyList<BackupPoint>> ListAsync(CancellationToken token = default)
    {
        return await Task.Run(() => _points.List(token), token);
    }

    public async Task<BackupPoint> CreateAsync(IProgress<int>? progress = null, CancellationToken token = default)
    {
        return await Task.Run(() => Create(progress, token), token);
    }

    public async Task<BackupRestoreResult> RestoreAsync(
        BackupPoint point,
        IProgress<int>? progress = null,
        CancellationToken token = default)
    {
        if (Refusal() is { } reason)
        {
            _logger.LogWarning("还原被拒：{Reason}", reason);

            throw new InvalidOperationException(reason);
        }

        List<BackupGuard> prepared = [];

        try
        {
            foreach (BackupGuard guard in _guards)
            {
                guard.Prepare();
                prepared.Add(guard);
            }

            return await Task.Run(() => Restore(point, progress, token), token);
        }
        finally
        {
            for (int index = prepared.Count - 1; index >= 0; index--)
            {
                prepared[index].Settle();
            }
        }
    }

    public async Task<bool> DeleteAsync(BackupPoint point)
    {
        return await Task.Run(() => _points.TryDelete(point.FilePath));
    }

    private BackupPoint Create(IProgress<int>? progress, CancellationToken token)
    {
        BackupPoint point = Write(progress, token);

        Trim(point.FilePath, token);

        return point;
    }

    private BackupRestoreResult Restore(BackupPoint point, IProgress<int>? progress, CancellationToken token)
    {
        BackupPoint safety = Write(null, token);

        _logger.LogInformation("还原前已自动备份当前内容 {Path}", safety.FilePath);

        Trim(point.FilePath, token);

        BackupRestoreResult result = _archive.Extract(point.FilePath, _sources, progress, token);

        _logger.LogInformation(
            "还原完成 {Path}，写回 {Written} 个文件，跳过 {Skipped} 个条目",
            point.FilePath,
            result.Written,
            result.Skipped);

        return result;
    }

    private BackupPoint Write(IProgress<int>? progress, CancellationToken token)
    {
        string path = _points.Compose(DateTimeOffset.Now);

        BackupManifest manifest = _archive.Create(path, _sources, progress, token);

        _logger.LogInformation(
            "备份完成 {Path}，收进 {FileCount} 个文件，跳过 {SkippedCount} 个",
            path,
            manifest.FileCount,
            manifest.SkippedCount);

        return new BackupPoint(path, manifest.CreatedAt, Length(path), manifest);
    }

    private void Trim(string keep, CancellationToken token)
    {
        int deleted = _points.Trim(_options.Current.RetainedCount, keep, token);

        if (deleted == 0)
        {
            return;
        }

        _logger.LogInformation("按保留份数删除旧还原点 {Count} 个", deleted);
    }

    private static long Length(string path)
    {
        FileInfo file = new(path);

        return file.Exists ? file.Length : 0;
    }
}
