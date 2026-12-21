using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.Common.Helpers.Versioning;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.Logging;

public enum CrashOrigin
{
    Dispatcher,
    Background
}

public sealed record CrashOriginRow(CrashOrigin Kind, string Name);

public static class CrashOrigins
{
    public static IReadOnlyList<CrashOriginRow> Table { get; } =
    [
        new CrashOriginRow(CrashOrigin.Dispatcher, LoggingText.CrashOriginDispatcher),
        new CrashOriginRow(CrashOrigin.Background, LoggingText.CrashOriginBackground)
    ];

    public static string Describe(CrashOrigin origin)
    {
        return Table.FirstOrDefault(row => row.Kind == origin)?.Name ?? Table[0].Name;
    }
}

public sealed record CrashReport(string Path, DateTimeOffset CreatedAt, string Failure)
{
    public string Summary =>
        LoggingText.CrashEntry(CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture), Failure);
}

public interface ICrashReports
{
    string Root { get; }

    CrashReport? Write(Exception exception, CrashOrigin origin);

    IReadOnlyList<CrashReport> List(CancellationToken token = default);

    string ReadText(string path);

    int DeleteAll(CancellationToken token = default);
}

public sealed class CrashReportStore : ICrashReports
{
    public const string FeaturePath = @"Platform\Logging";

    public const string FileSearchPattern = "崩溃-*.log";

    public const string FileNamePattern = "崩溃-{0:yyyyMMdd-HHmmss}{1}.log";

    public const int RetainedCount = 20;

    private const int NameAttempts = 50;

    private const int SummaryLimit = 200;

    private readonly IStoragePathHelper _paths;

    private readonly TimeProvider _clock;

    private readonly ILogger<CrashReportStore> _logger;

    private string? _root;

    public CrashReportStore(IStoragePathHelper paths, TimeProvider clock, ILogger<CrashReportStore> logger)
    {
        _paths = paths;
        _clock = clock;
        _logger = logger;
    }

    public string Root =>
        _root ??= _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Data);

    public CrashReport? Write(Exception exception, CrashOrigin origin)
    {
        DateTimeOffset now = _clock.GetLocalNow();
        string failure = Summarize(exception);
        string text = Compose(exception, origin, now, failure);

        try
        {
            CrashReport? written = Create(Root, now, failure, text);

            if (written is not null)
            {
                Trim();
            }

            return written;
        }
        catch (Exception broken) when (broken is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(broken, "写入崩溃报告失败，崩溃详情只留在日志里");

            return null;
        }
    }

    public IReadOnlyList<CrashReport> List(CancellationToken token = default)
    {
        FileInfo[] files = Files(token);

        Array.Sort(files, static (left, right) => right.LastWriteTimeUtc.CompareTo(left.LastWriteTimeUtc));

        List<CrashReport> reports = new(files.Length);

        foreach (FileInfo file in files)
        {
            token.ThrowIfCancellationRequested();

            reports.Add(new CrashReport(file.FullName, file.LastWriteTime, ReadFailure(file)));
        }

        return reports;
    }

    public string ReadText(string path)
    {
        if (!Belongs(path))
        {
            _logger.LogWarning("拒绝读取崩溃报告目录之外的文件 {Path}", path);

            return string.Empty;
        }

        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader reader = new(stream, Encoding.UTF8);

            return reader.ReadToEnd();
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "读取崩溃报告失败 {Path}", path);

            return string.Empty;
        }
    }

    public int DeleteAll(CancellationToken token = default)
    {
        return Delete(Files(token), token);
    }

    private CrashReport? Create(string root, DateTimeOffset now, string failure, string text)
    {
        for (int attempt = 0; attempt < NameAttempts; attempt++)
        {
            string path = Path.Combine(root, Name(now, attempt));

            if (File.Exists(path))
            {
                continue;
            }

            using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using StreamWriter writer = new(stream, Encoding.UTF8);

            writer.Write(text);
            writer.Flush();
            stream.Flush(true);

            return new CrashReport(path, now, failure);
        }

        _logger.LogWarning("同一秒内的崩溃报告名已用尽，本次崩溃只留在日志里");

        return null;
    }

    private void Trim()
    {
        FileInfo[] extra =
        [
            .. Files(CancellationToken.None)
                .OrderByDescending(file => file.LastWriteTimeUtc)
                .Skip(RetainedCount)
        ];

        if (extra.Length > 0)
        {
            _logger.LogInformation("崩溃报告超过 {Retained} 份，删除最旧的 {Count} 份", RetainedCount, Delete(extra, CancellationToken.None));
        }
    }

    private static string Name(DateTimeOffset now, int attempt)
    {
        string suffix = attempt == 0
            ? string.Empty
            : string.Create(CultureInfo.InvariantCulture, $"-{attempt + 1}");

        return string.Format(CultureInfo.InvariantCulture, FileNamePattern, now, suffix);
    }

    private static string Compose(Exception exception, CrashOrigin origin, DateTimeOffset now, string failure)
    {
        StringBuilder text = new();

        text.AppendLine(failure);
        text.AppendLine();
        text.AppendLine(LoggingText.CrashReportHeader(
            AppText.Brand,
            now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            AppVersion.Current.ToString(),
            CrashOrigins.Describe(origin),
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.OSDescription));
        text.AppendLine();
        text.Append(LogPrivacy.ExceptionText(exception));

        return text.ToString();
    }

    private static string Summarize(Exception exception)
    {
        string line = LogPrivacy.ExceptionSummary(exception);

        return line.Length <= SummaryLimit ? line : line[..SummaryLimit];
    }

    private static string ReadFailure(FileInfo file)
    {
        try
        {
            using FileStream stream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using StreamReader reader = new(stream, Encoding.UTF8);

            return reader.ReadLine() ?? string.Empty;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private bool Belongs(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full = Path.GetFullPath(path);

        return Path.GetDirectoryName(full) == Path.GetFullPath(Root)
            && FileSystemName.MatchesSimpleExpression(FileSearchPattern, Path.GetFileName(full));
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

    private FileInfo[] Files(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();

        DirectoryInfo directory = new(Root);

        if (!directory.Exists)
        {
            return [];
        }

        return directory.GetFiles(FileSearchPattern, SearchOption.TopDirectoryOnly);
    }
}
