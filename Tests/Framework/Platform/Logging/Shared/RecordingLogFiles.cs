using System;
using System.Collections.Generic;
using System.Threading;
using global::TY.Framework.Platform.Logging;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class RecordingLogFiles : ILogFiles
{
    private const int SweepTailMilliseconds = 200;

    public List<string> Calls { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public string Root { get; init; } = @"X:\未使用的日志目录";

    public LogFileSummary Summary { get; init; } = new(0, 0);

    public string Tail { get; init; } = string.Empty;

    public int DeletedCount { get; init; }

    public bool CancelOnDelete { get; init; }

    public bool BlockSweepUntilCanceled { get; init; }

    public ManualResetEventSlim SweepEntered { get; } = new(false);

    public bool SweepFinished { get; private set; }

    public LogFileSummary Summarize(CancellationToken token = default)
    {
        Record(nameof(Summarize), token);

        return Summary;
    }

    public int DeleteAll(CancellationToken token = default)
    {
        Record(nameof(DeleteAll), token);

        if (CancelOnDelete)
        {
            throw new OperationCanceledException();
        }

        return DeletedCount;
    }

    public int Sweep(int retainedDays, int totalSizeLimitMegabytes, CancellationToken token = default)
    {
        Record(nameof(Sweep), token);

        SweepEntered.Set();

        if (BlockSweepUntilCanceled)
        {
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(5));
            Thread.Sleep(SweepTailMilliseconds);
        }

        SweepFinished = true;

        return DeletedCount;
    }

    public string ReadTail(int lineCount, CancellationToken token = default)
    {
        Record(nameof(ReadTail), token);

        return Tail;
    }

    private void Record(string call, CancellationToken token)
    {
        Calls.Add(call);
        Tokens.Add(token);
    }
}
