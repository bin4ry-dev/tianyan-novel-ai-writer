using System;
using System.Threading;
using System.Threading.RateLimiting;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Sinks.Async;

namespace TY.Framework.Platform.Logging;

public sealed class LogWriteGuard : ILogEventSink, IDisposable
{
    private static readonly TimeSpan SummaryInterval = TimeSpan.FromSeconds(30);

    private readonly Logger _destination;

    private readonly LogQueueMonitor _queue;

    private readonly LogPrivacy _privacy = new();

    private readonly FixedWindowRateLimiter _routine = Limiter(LogLimits.RoutinePerSecond);

    private readonly FixedWindowRateLimiter _warnings = Limiter(LogLimits.WarningPerSecond);

    private readonly FixedWindowRateLimiter _errors = Limiter(LogLimits.ErrorPerSecond);

    private long _suppressed;

    private long _reportedQueueDrops;

    private long _lastSummary = Environment.TickCount64;

    private int _disposed;

    public LogWriteGuard(Logger destination, LogQueueMonitor queue)
    {
        _destination = destination;
        _queue = queue;
    }

    public void Emit(LogEvent logEvent)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        FixedWindowRateLimiter limiter = logEvent.Level switch
        {
            >= LogEventLevel.Error => _errors,
            LogEventLevel.Warning => _warnings,
            _ => _routine
        };

        using RateLimitLease lease = limiter.AttemptAcquire();

        if (!lease.IsAcquired
            || (logEvent.Level < LogEventLevel.Error && _queue.Count >= LogLimits.QueueCapacity - LogLimits.ErrorReserve))
        {
            Interlocked.Increment(ref _suppressed);

            return;
        }

        Report(false);
        _destination.Write(_privacy.Protect(logEvent));
    }

    private void Report(bool final)
    {
        long now = Environment.TickCount64;
        long previous = Volatile.Read(ref _lastSummary);

        if (!final && (now - previous < SummaryInterval.TotalMilliseconds
            || Interlocked.CompareExchange(ref _lastSummary, now, previous) != previous))
        {
            return;
        }

        long queueDrops = _queue.DroppedCount;
        long dropped = Interlocked.Exchange(ref _suppressed, 0)
            + Math.Max(0, queueDrops - Interlocked.Exchange(ref _reportedQueueDrops, queueDrops));

        if (dropped > 0)
        {
            _destination.Warning("日志保护已合并丢弃 {Count} 条超出速率或队列上限的记录", dropped);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        Report(true);
        _destination.Dispose();
        _routine.Dispose();
        _warnings.Dispose();
        _errors.Dispose();
    }

    private static FixedWindowRateLimiter Limiter(int permits)
    {
        return new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromSeconds(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
    }
}

public sealed class LogQueueMonitor : IAsyncLogEventSinkMonitor
{
    private IAsyncLogEventSinkInspector? _inspector;

    private long _finalDrops;

    public int Count => Volatile.Read(ref _inspector)?.Count ?? 0;

    public long DroppedCount => Volatile.Read(ref _inspector)?.DroppedMessagesCount ?? Volatile.Read(ref _finalDrops);

    public void StartMonitoring(IAsyncLogEventSinkInspector inspector)
    {
        Volatile.Write(ref _inspector, inspector);
    }

    public void StopMonitoring(IAsyncLogEventSinkInspector inspector)
    {
        Volatile.Write(ref _finalDrops, inspector.DroppedMessagesCount);
        Volatile.Write(ref _inspector, null);
    }
}
