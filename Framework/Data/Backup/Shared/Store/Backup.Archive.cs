using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Data.Backup;

public sealed record BackupRestoreResult(int Written, int Skipped);

internal sealed record BackupItem(BackupScope Scope, FileInfo Info, string EntryName);

public interface IBackupArchive
{
    BackupManifest Create(
        string archivePath,
        IReadOnlyList<BackupSource> sources,
        IProgress<int>? progress,
        CancellationToken token);

    BackupManifest? ReadManifest(string archivePath);

    BackupRestoreResult Extract(
        string archivePath,
        IReadOnlyList<BackupSource> targets,
        IProgress<int>? progress,
        CancellationToken token);
}

public sealed class BackupArchive : IBackupArchive
{
    private const char EntrySeparator = '/';

    private const int MinimumYear = 1980;

    private const int MaximumYear = 2107;

    private readonly ILogger<BackupArchive> _logger;

    public BackupArchive(ILogger<BackupArchive> logger)
    {
        _logger = logger;
    }

    public BackupManifest Create(
        string archivePath,
        IReadOnlyList<BackupSource> sources,
        IProgress<int>? progress,
        CancellationToken token)
    {
        List<BackupItem> files = [];
        List<string> folders = [];
        List<BackupScope> scopes = [];

        foreach (BackupSource source in sources)
        {
            BackupScope scope = new() { Key = source.Key };
            scopes.Add(scope);
            Collect(source, scope, files, folders, token);
        }

        BackupManifest manifest = new()
        {
            CreatedAt = DateTimeOffset.Now,
            AppVersion = BackupManifest.ReadAppVersion(),
            Scopes = scopes
        };

        EnsureParent(archivePath);
        string tempPath = archivePath + JsonStore.TempSuffix;

        try
        {
            using (FileStream stream = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (ZipArchive zip = new(stream, ZipArchiveMode.Create, true, Encoding.UTF8))
                {
                    Pack(zip, files, folders, manifest, progress, token);
                }

                stream.Flush(true);
            }

            File.Move(tempPath, archivePath, true);
        }
        catch
        {
            Discard(tempPath);
            throw;
        }

        return manifest;
    }

    public BackupManifest? ReadManifest(string archivePath)
    {
        try
        {
            using FileStream stream = File.OpenRead(archivePath);
            using ZipArchive zip = new(stream, ZipArchiveMode.Read, false, Encoding.UTF8);
            ZipArchiveEntry? entry = zip.GetEntry(BackupManifest.FileName);

            if (entry is null)
            {
                return null;
            }

            using Stream source = entry.Open();

            return JsonSerializer.Deserialize(source, BackupManifest.TypeInfo);
        }
        catch (Exception failure)
            when (failure is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            _logger.LogWarning(failure, "还原点的备份信息读不出来 {Path}", archivePath);

            return null;
        }
    }

    public BackupRestoreResult Extract(
        string archivePath,
        IReadOnlyList<BackupSource> targets,
        IProgress<int>? progress,
        CancellationToken token)
    {
        Dictionary<string, string> roots = new(StringComparer.OrdinalIgnoreCase);

        foreach (BackupSource target in targets)
        {
            roots.Add(target.Key, Path.TrimEndingDirectorySeparator(Path.GetFullPath(target.RootPath)));
        }

        using FileStream stream = File.OpenRead(archivePath);
        using ZipArchive zip = new(stream, ZipArchiveMode.Read, false, Encoding.UTF8);
        ZipArchiveEntry? manifest = zip.GetEntry(BackupManifest.FileName);
        HashSet<string> created = new(StringComparer.OrdinalIgnoreCase);
        int total = zip.Entries.Count - (manifest is null ? 0 : 1);
        int written = 0;
        int skipped = 0;
        int processed = 0;
        int reported = -1;

        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            if (ReferenceEquals(entry, manifest))
            {
                continue;
            }

            token.ThrowIfCancellationRequested();

            if (!TryResolve(entry.FullName, roots, out string path))
            {
                _logger.LogWarning("还原跳过认不出归属的条目 {Entry}", entry.FullName);
                skipped++;
            }
            else if (entry.FullName.EndsWith(EntrySeparator))
            {
                EnsureDirectory(path, created);
            }
            else
            {
                Write(entry, path, created, token);
                written++;
            }

            Report(progress, ++processed, total, ref reported);
        }

        return new BackupRestoreResult(written, skipped);
    }

    private void Pack(
        ZipArchive zip,
        IReadOnlyList<BackupItem> files,
        IReadOnlyList<string> folders,
        BackupManifest manifest,
        IProgress<int>? progress,
        CancellationToken token)
    {
        foreach (string folder in folders)
        {
            token.ThrowIfCancellationRequested();
            zip.CreateEntry(folder + EntrySeparator);
        }

        int processed = 0;
        int reported = -1;

        foreach (BackupItem item in files)
        {
            token.ThrowIfCancellationRequested();

            if (TryPack(zip, item, token))
            {
                item.Scope.FileCount++;
                item.Scope.Bytes += item.Info.Length;
            }
            else
            {
                manifest.SkippedCount++;
            }

            Report(progress, ++processed, files.Count, ref reported);
        }

        WriteManifest(zip, manifest);
    }

    private bool TryPack(ZipArchive zip, BackupItem item, CancellationToken token)
    {
        FileStream? source = TryOpen(item.Info);

        if (source is null)
        {
            return false;
        }

        using (source)
        {
            ZipArchiveEntry entry = zip.CreateEntry(item.EntryName, CompressionLevel.Optimal);
            Stamp(entry, item.Info.LastWriteTime);
            using Stream target = entry.Open();
            Copy(source, target, token);
        }

        return true;
    }

    private void Write(ZipArchiveEntry entry, string path, HashSet<string> created, CancellationToken token)
    {
        EnsureParent(path, created);
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, ".restore-" + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            using (FileStream target = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                using (Stream source = entry.Open())
                {
                    Copy(source, target, token);
                }

                target.Flush(true);
            }

            File.Move(temporary, path, true);
        }
        catch
        {
            Discard(temporary);
            throw;
        }

        try
        {
            File.SetLastWriteTime(path, entry.LastWriteTime.LocalDateTime);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "还原后写回修改时间失败 {Path}", path);
        }
    }

    private static void Copy(Stream source, Stream target, CancellationToken token)
    {
        byte[] buffer = new byte[81920];

        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = source.Read(buffer, 0, buffer.Length);

            if (count == 0)
            {
                return;
            }

            target.Write(buffer, 0, count);
        }
    }

    private FileStream? TryOpen(FileInfo file)
    {
        try
        {
            return new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "备份跳过读不到的文件 {Path}", file.FullName);

            return null;
        }
    }

    private void Discard(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "临时文件删不掉 {Path}", path);
        }
    }

    private static void Stamp(ZipArchiveEntry entry, DateTime moment)
    {
        if (moment.Year is >= MinimumYear and <= MaximumYear)
        {
            entry.LastWriteTime = moment;
        }
    }

    private static void WriteManifest(ZipArchive zip, BackupManifest manifest)
    {
        using Stream target = zip.CreateEntry(BackupManifest.FileName).Open();
        JsonSerializer.Serialize(target, manifest, BackupManifest.TypeInfo);
    }

    private static void Collect(
        BackupSource source,
        BackupScope scope,
        List<BackupItem> files,
        List<string> folders,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        DirectoryInfo root = new(source.RootPath);

        if (!root.Exists)
        {
            return;
        }

        Stack<DirectoryInfo> pending = new();
        pending.Push(root);

        while (pending.TryPop(out DirectoryInfo? directory))
        {
            token.ThrowIfCancellationRequested();
            bool empty = true;

            foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
            {
                token.ThrowIfCancellationRequested();
                empty = false;

                if (entry is DirectoryInfo child)
                {
                    pending.Push(child);
                }
                else if (entry is FileInfo file)
                {
                    files.Add(new BackupItem(scope, file, Compose(source.Key, root.FullName, file.FullName)));
                }
            }

            if (empty && !ReferenceEquals(directory, root))
            {
                folders.Add(Compose(source.Key, root.FullName, directory.FullName));
            }
        }
    }

    private static bool TryResolve(string name, IReadOnlyDictionary<string, string> roots, out string path)
    {
        path = string.Empty;
        int separator = name.IndexOf(EntrySeparator);

        if (separator <= 0 || !roots.TryGetValue(name[..separator], out string? root))
        {
            return false;
        }

        string relative = name[(separator + 1)..].Replace(EntrySeparator, Path.DirectorySeparatorChar);

        if (relative.Length == 0)
        {
            return false;
        }

        string candidate = Path.GetFullPath(Path.Combine(root, relative));

        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        path = Path.TrimEndingDirectorySeparator(candidate);

        return true;
    }

    private static string Compose(string key, string root, string path)
    {
        return key + EntrySeparator + Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, EntrySeparator);
    }

    private static void EnsureDirectory(string directory, HashSet<string>? created)
    {
        if (created?.Contains(directory) == true)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        created?.Add(directory);
    }

    private static void EnsureParent(string path, HashSet<string>? created = null)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
        {
            EnsureDirectory(directory, created);
        }
    }

    private static void Report(IProgress<int>? progress, int processed, int total, ref int reported)
    {
        if (progress is null || total == 0)
        {
            return;
        }

        int percent = (int)(processed * 100L / total);

        if (percent != reported)
        {
            reported = percent;
            progress.Report(percent);
        }
    }
}
