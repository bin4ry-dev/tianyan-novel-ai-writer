using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Data.Backup;

namespace TY.Tests.Framework.Data.Backup;

public sealed class RecordingBackupArchive : IBackupArchive
{
    private readonly BackupArchive _inner = new(NullLogger<BackupArchive>.Instance);

    public List<string> Created { get; } = [];

    public List<string> Extracted { get; } = [];

    public List<string> ManifestReads { get; } = [];

    public bool FailCreate { get; set; }

    public bool FailExtract { get; set; }

    public BackupManifest Create(
        string archivePath,
        IReadOnlyList<BackupSource> sources,
        IProgress<int>? progress,
        CancellationToken token)
    {
        Created.Add(archivePath);

        if (FailCreate)
        {
            throw new IOException("测试用备份失败");
        }

        return _inner.Create(archivePath, sources, progress, token);
    }

    public BackupManifest? ReadManifest(string archivePath)
    {
        ManifestReads.Add(archivePath);

        return _inner.ReadManifest(archivePath);
    }

    public BackupRestoreResult Extract(
        string archivePath,
        IReadOnlyList<BackupSource> targets,
        IProgress<int>? progress,
        CancellationToken token)
    {
        Extracted.Add(archivePath);

        if (FailExtract)
        {
            throw new IOException("测试用还原失败");
        }

        return _inner.Extract(archivePath, targets, progress, token);
    }
}

public sealed class BackupWorkspace : IDisposable
{
    public BackupWorkspace()
    {
        Root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        Paths = new StoragePathHelper(Root, true);
        Works = Paths.ProjectsRoot;
        Source = new BackupSource(BackupRegistration.ProjectsSourceKey, "作品", () => Works);
    }

    public string Root { get; }

    public string Works { get; }

    public StoragePathHelper Paths { get; }

    public BackupSource Source { get; }

    public RecordingBackupArchive Archive { get; } = new();

    public BackupOptionsStore NewOptions()
    {
        return new BackupOptionsStore(Paths, new JsonStore());
    }

    public BackupPointStore NewPoints()
    {
        return new BackupPointStore(Paths, Archive, NullLogger<BackupPointStore>.Instance);
    }

    public BackupService NewService(BackupOptionsStore options, BackupPointStore points, params BackupGuard[] guards)
    {
        return new BackupService(options, points, Archive, [Source], guards, NullLogger<BackupService>.Instance);
    }

    public string WriteWork(string relative, string content)
    {
        string path = Path.Combine(Works, relative);
        string? directory = Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, content);

        return path;
    }

    public string ReadWork(string relative)
    {
        return File.ReadAllText(Path.Combine(Works, relative));
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }
    }
}
