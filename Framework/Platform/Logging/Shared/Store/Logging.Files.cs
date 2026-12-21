using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Platform.Logging;

public interface ILogFiles
{
    string Root { get; }

    LogFileSummary Summarize(CancellationToken token = default);

    int DeleteAll(CancellationToken token = default);

    int Sweep(int retainedDays, int totalSizeLimitMegabytes, CancellationToken token = default);

    string ReadTail(int lineCount, CancellationToken token = default);
}

public sealed class LogFileManager : ILogFiles
{
    private const int TailWindowBytes = 64 * 1024;

    private readonly IStoragePathHelper _paths;

    public LogFileManager(IStoragePathHelper paths)
    {
        _paths = paths;
    }

    public string Root => _paths.LogRoot;

    public LogFileSummary Summarize(CancellationToken token = default)
    {
        FileInfo[] files = EnumerateFiles(token);

        return new LogFileSummary(files.Length, files.Sum(file => file.Length));
    }

    public int DeleteAll(CancellationToken token = default)
    {
        return Delete(EnumerateFiles(token), token);
    }

    private static int Delete(IEnumerable<FileInfo> files, CancellationToken token)
    {
        int deleted = 0;

        foreach (FileInfo file in files)
        {
            token.ThrowIfCancellationRequested();

            try
            {
                file.Delete();
                deleted++;
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
        }

        return deleted;
    }

    public int Sweep(int retainedDays, int totalSizeLimitMegabytes, CancellationToken token = default)
    {
        return DeleteOlderThan(retainedDays, token) + TrimToTotalSize(totalSizeLimitMegabytes, token);
    }

    public int DeleteOlderThan(int retainedDays, CancellationToken token = default)
    {
        if (retainedDays < 1)
        {
            return 0;
        }

        DateTime cutoff = DateTime.UtcNow.AddDays(-retainedDays);

        return Delete(EnumerateFiles(token).Where(file => file.LastWriteTimeUtc < cutoff), token);
    }

    public int TrimToTotalSize(int totalSizeLimitMegabytes, CancellationToken token = default)
    {
        if (totalSizeLimitMegabytes < 1)
        {
            return 0;
        }

        long limit = totalSizeLimitMegabytes * 1024L * 1024L;
        FileInfo[] files = EnumerateFiles(token).OrderBy(file => file.LastWriteTimeUtc).ToArray();
        long total = files.Sum(file => file.Length);

        List<FileInfo> victims = new();

        foreach (FileInfo file in files.Take(Math.Max(0, files.Length - 1)))
        {
            if (total <= limit)
            {
                break;
            }

            victims.Add(file);
            total -= file.Length;
        }

        return Delete(victims, token);
    }

    public string ReadTail(int lineCount, CancellationToken token = default)
    {
        FileInfo? newest = EnumerateFiles(token)
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .FirstOrDefault();

        if (newest is null)
        {
            return string.Empty;
        }

        string[] lines = ReadTailLines(newest);

        return string.Join(Environment.NewLine, lines.TakeLast(lineCount));
    }

    private static string[] ReadTailLines(FileInfo file)
    {
        using FileStream stream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        bool truncated = stream.Length > TailWindowBytes;

        if (truncated)
        {
            stream.Seek(-TailWindowBytes, SeekOrigin.End);
        }

        using StreamReader reader = new(stream, Encoding.UTF8);
        string[] lines = reader.ReadToEnd().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

        return truncated && lines.Length > 1 ? lines[1..] : lines;
    }

    private FileInfo[] EnumerateFiles(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        DirectoryInfo directory = new(Root);

        if (!directory.Exists)
        {
            return [];
        }

        return directory.GetFiles(LogBootstrapper.FileSearchPattern, SearchOption.TopDirectoryOnly);
    }
}

public sealed record LogFileSummary(int Count, long TotalBytes)
{
    public string Describe()
    {
        if (Count == 0)
        {
            return LoggingText.NoFiles;
        }

        double megabytes = TotalBytes / 1024d / 1024d;

        return LoggingText.FileSummary(Count, megabytes);
    }
}
