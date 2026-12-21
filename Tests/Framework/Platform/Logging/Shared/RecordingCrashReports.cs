using System;
using System.Collections.Generic;
using System.Threading;
using global::TY.Framework.Platform.Logging;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class RecordingCrashReports : ICrashReports
{
    public List<string> Calls { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public List<Exception> Written { get; } = [];

    public List<CrashOrigin> Origins { get; } = [];

    public string Root { get; init; } = @"X:\未使用的崩溃目录";

    public string Text { get; init; } = "崩溃详情";

    public int DeletedCount { get; init; }

    public bool WriteFails { get; init; }

    public IReadOnlyList<CrashReport> Stored { get; set; } = [];

    public CrashReport? Write(Exception exception, CrashOrigin origin)
    {
        Record(nameof(Write), CancellationToken.None);

        Written.Add(exception);
        Origins.Add(origin);

        if (WriteFails)
        {
            return null;
        }

        CrashReport report = new(
            System.IO.Path.Combine(Root, "崩溃-20260828-103500.log"),
            new DateTimeOffset(2026, 8, 28, 10, 35, 0, TimeSpan.Zero),
            exception.GetType().FullName + ": " + exception.Message);

        Stored = [report, .. Stored];

        return report;
    }

    public IReadOnlyList<CrashReport> List(CancellationToken token = default)
    {
        Record(nameof(List), token);

        return Stored;
    }

    public string ReadText(string path)
    {
        Record(nameof(ReadText), CancellationToken.None);

        return Text;
    }

    public int DeleteAll(CancellationToken token = default)
    {
        Record(nameof(DeleteAll), token);

        Stored = [];

        return DeletedCount;
    }

    private void Record(string call, CancellationToken token)
    {
        Calls.Add(call);
        Tokens.Add(token);
    }
}
