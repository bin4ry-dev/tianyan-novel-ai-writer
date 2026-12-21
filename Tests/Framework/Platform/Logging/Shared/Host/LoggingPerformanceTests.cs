using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Logging;
using Xunit;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class LoggingPerformanceTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "天衍日志性能-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact(Explicit = true)]
    public void ReportDisabledPrivacyQueueAndFloodCosts()
    {
        using Logger disabled = new LoggerConfiguration().MinimumLevel.Information().CreateLogger();
        Measure("级别关闭的调试日志", 100_000, () => disabled.Debug("过程计数 {Count}", 3));

        LogEvent original = new(DateTimeOffset.Now, LogEventLevel.Information, null,
            new MessageTemplateParser().Parse("任务结束，共 {Count} 项，耗时 {Elapsed} 毫秒，端点 {Endpoint}"),
            [
                new("SourceContext", new ScalarValue("TY.Tests.Logging")),
                new("Count", new ScalarValue(3)),
                new("Elapsed", new ScalarValue(10)),
                new("Endpoint", new ScalarValue("https://private.example.test/v1"))
            ]);
        LogPrivacy privacy = new();
        Measure("通过隐私保护的有效事件", 20_000, () => privacy.Protect(original));

        using Logger destination = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(new Ignore()).CreateLogger();
        using LogWriteGuard guard = new(destination, new LogQueueMonitor());

        for (int index = 0; index < LogLimits.RoutinePerSecond; index++)
        {
            guard.Emit(original);
        }

        Measure("已限流的事件", 100_000, () => guard.Emit(original));

        StoragePathHelper paths = new(_root, true);

        using (Logger writer = LogBootstrapper.Create(paths, new LogOptions(), new LoggingLevelSwitch()))
        {
            Serilog.ILogger application = writer.ForContext("SourceContext", "TY.Tests.Logging");

            for (int index = 0; index < 200; index++)
            {
                application.Information("预热任务完成 {Count} 项", index);
            }

            Pause(1100);

            double[] warm = new double[LogLimits.RoutinePerSecond];
            long[] warmBytes = new long[warm.Length];

            for (int sample = 0; sample < warm.Length; sample++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long started = Stopwatch.GetTimestamp();
                application.Information("连续任务完成 {Count} 项", sample);
                warm[sample] = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                warmBytes[sample] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Report("连续写入（每秒前 20 条）", warm, warmBytes);

            double[] sparse = new double[10];
            long[] sparseBytes = new long[sparse.Length];

            for (int sample = 0; sample < sparse.Length; sample++)
            {
                Pause(1050);
                long before = GC.GetAllocatedBytesForCurrentThread();
                long started = Stopwatch.GetTimestamp();
                application.Information("间隔任务完成 {Count} 项", sample);
                sparse[sample] = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                sparseBytes[sample] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Report("间隔约 1 秒的零星写入", sparse, sparseBytes);
            Assert.True(warm[warm.Length / 2] < 5000, "连续写入的调用方耗时超过 5 毫秒预算");
            Assert.True(sparse[sparse.Length / 2] < 5000, "零星写入的调用方耗时超过 5 毫秒预算");
        }

        long bytes = Directory.GetFiles(paths.LogRoot, LogBootstrapper.FileSearchPattern).Sum(path => new FileInfo(path).Length);
        output.WriteLine($"正常退出后落盘 {bytes} 字节");
        Assert.True(bytes > 0);
    }

    private void Report(string scenario, double[] microseconds, long[] bytes)
    {
        Array.Sort(microseconds);
        Array.Sort(bytes);

        int p95 = (int)Math.Ceiling(microseconds.Length * 0.95) - 1;

        output.WriteLine($"{scenario}：调用方中位数 {microseconds[microseconds.Length / 2]:F3} 微秒，P95 {microseconds[p95]:F3} 微秒，最大 {microseconds[^1]:F3} 微秒，中位分配 {bytes[bytes.Length / 2]} 字节，样本 {microseconds.Length} 次");
    }

    private static void Pause(int milliseconds)
    {
        using ManualResetEventSlim tick = new();
        tick.Wait(TimeSpan.FromMilliseconds(milliseconds), TestContext.Current.CancellationToken);
    }

    private void Measure(string scenario, int count, Action action)
    {
        for (int index = 0; index < 1000; index++)
        {
            action();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();

        for (int index = 0; index < count; index++)
        {
            action();
        }

        double microseconds = Stopwatch.GetElapsedTime(started).TotalMicroseconds / count;
        long allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / count;
        output.WriteLine($"{scenario}：每次平均 {microseconds:F3} 微秒，分配 {allocated} 字节，样本 {count} 次");
    }

    private sealed class Ignore : ILogEventSink
    {
        public void Emit(LogEvent logEvent)
        {
        }
    }
}
