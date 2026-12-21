using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;
using Serilog.Sinks.Async;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Platform.Logging;
using Xunit;

namespace TY.Tests.Framework.Platform.Logging;

public sealed class LoggingPipelineTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "天衍日志测试-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Theory]
    [InlineData(LogEventLevel.Verbose)]
    [InlineData(LogEventLevel.Debug)]
    [InlineData(LogEventLevel.Information)]
    [InlineData(LogEventLevel.Warning)]
    [InlineData(LogEventLevel.Error)]
    [InlineData(LogEventLevel.Fatal)]
    public void EveryLevelOmitsStringsScopesAndExceptionMessages(LogEventLevel level)
    {
        LogEvent original = Event(
            "请求失败 {Endpoint} {ApiKey} {Account} {Title} {Count} {Status}",
            level,
            new LogEventProperty("Endpoint", new ScalarValue("https://private.example.test/v1?key=secret")),
            new LogEventProperty("ApiKey", new ScalarValue("opaque-secret-without-a-prefix")),
            new LogEventProperty("Account", new ScalarValue("作者账号")),
            new LogEventProperty("Title", new ScalarValue("未发表的小说标题")),
            new LogEventProperty("Count", new ScalarValue(12)),
            new LogEventProperty("Status", new ScalarValue(402)),
            new LogEventProperty("Authorization", new ScalarValue("Bearer private-token")));
        original = new LogEvent(original.Timestamp, original.Level,
            new HttpRequestException("https://hidden.example.test 密钥不应出现", null, HttpStatusCode.PaymentRequired),
            original.MessageTemplate, original.Properties.Select(pair => new LogEventProperty(pair.Key, pair.Value)));

        LogEvent safe = new LogPrivacy().Protect(original);
        string text = safe.RenderMessage();

        Assert.Null(safe.Exception);
        Assert.Single(safe.Properties);
        Assert.Contains("12", text);
        Assert.Contains("402", text);
        Assert.Contains(nameof(HttpRequestException), text);
        Assert.Contains(LogPrivacy.Hidden, text);
        AssertNoSecrets(text);
        Assert.DoesNotContain("opaque-secret", text);
        Assert.DoesNotContain("作者账号", text);
        Assert.DoesNotContain("未发表", text);
        Assert.DoesNotContain("密钥不应出现", text);
    }

    [Fact]
    public void StringsAreHiddenEvenWhenTheFieldNameLooksLikeAMeasurement()
    {
        string text = new LogPrivacy().Protect(Event("操作 {Count} {Input} {Status}", LogEventLevel.Information,
            new("Count", new ScalarValue("opaque-key")),
            new("Input", new ScalarValue("稿件正文")),
            new("Status", new ScalarValue("private-host")))).RenderMessage();

        Assert.DoesNotContain("opaque-key", text);
        Assert.DoesNotContain("稿件正文", text);
        Assert.DoesNotContain("private-host", text);
    }

    [Fact]
    public void StructuredObjectsArraysAndDictionariesNeverGetSerializedIntoTheOutput()
    {
        LogEvent original = Event("对象 {@Payload} 数组 {@Items} 表 {@Table}", LogEventLevel.Warning,
            new("Payload", new StructureValue([new LogEventProperty("ApiKey", new ScalarValue("structure-secret"))])),
            new("Items", new SequenceValue([new ScalarValue("array-secret")])),
            new("Table", new DictionaryValue([new(new ScalarValue("private.example.test"), new ScalarValue("dictionary-secret"))])));

        string text = new LogPrivacy().Protect(original).RenderMessage();

        Assert.DoesNotContain("secret", text);
        Assert.DoesNotContain("example.test", text);
        Assert.Contains(LogPrivacy.Hidden, text);
    }

    [Fact]
    public void ApplicationLoggingDoesNotInterpolateDynamicDataIntoMessageTemplates()
    {
        string root = SourceRoot();
        Regex interpolation = new(@"(?:LogTrace|LogDebug|LogInformation|LogWarning|LogError|LogCritical)\s*\(\s*\$|\.(?:Verbose|Debug|Information|Warning|Error|Fatal)\s*\(\s*\$", RegexOptions.CultureInvariant);
        List<string> offenders = [];

        foreach (string layer in new[] { "Core", "Framework", "Modules", "Services" })
        {
            string directory = Path.Combine(root, layer);

            if (!Directory.Exists(directory))
            {
                continue;
            }

            foreach (string file in Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(part => part is "obj" or "bin"))
                {
                    continue;
                }

                if (interpolation.IsMatch(File.ReadAllText(file)))
                {
                    offenders.Add(Path.GetRelativePath(root, file));
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void ProviderLoggingMiddlewareIsNotInstalledIntoChatClients()
    {
        string root = SourceRoot();
        string factory = Path.Combine(root, "Modules", "Assistant", "Models", "Shared", "Clients", "Models.Factory.cs");

        Assert.DoesNotContain(".UseLogging(", File.ReadAllText(factory), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("连接 https://private.example.test/v1?api_key=abc")]
    [InlineData("站点 private.example.test")]
    [InlineData("目标 192.168.12.45")]
    [InlineData("加载 C:\\Users\\作者\\私有目录")]
    [InlineData("认证 sk-example-private-token")]
    [InlineData("api_key=opaque-private-key")]
    [InlineData("密码：不应出现")]
    public void LiteralAddressesAndCredentialsAreRejectedRatherThanPartiallyMasked(string template)
    {
        string text = new LogPrivacy().Protect(Event(template, LogEventLevel.Error)).RenderMessage();

        Assert.Equal("日志消息已省略（隐私保护）", text);
    }

    [Fact]
    public void UntrustedExternalComponentMessagesAreNeverRendered()
    {
        LogEvent external = new(DateTimeOffset.Now, LogEventLevel.Error, null,
            new MessageTemplateParser().Parse("a-raw-opaque-key-without-any-label"),
            [new LogEventProperty("SourceContext", new ScalarValue("Microsoft.Extensions.AI.LoggingChatClient"))]);

        Assert.Equal("日志消息已省略（隐私保护）", new LogPrivacy().Protect(external).RenderMessage());
    }

    [Fact]
    public void OversizedTemplatesAndScalarPayloadsStayBounded()
    {
        LogPrivacy privacy = new();
        LogEvent huge = Event(new string('字', 100_000), LogEventLevel.Error,
            new LogEventProperty("Payload", new ScalarValue(new string('字', 1_000_000))));

        LogEvent safe = privacy.Protect(huge);

        Assert.InRange(safe.RenderMessage().Length, 1, LogLimits.EventCharacters);
        Assert.True(Encoding.UTF8.GetByteCount(safe.RenderMessage()) < LogLimits.EventBytes);
        Assert.Equal("日志消息已省略（隐私保护）", safe.RenderMessage());
    }

    [Fact]
    public void DiagnosticStacksKeepCodeLocationsButNoMessagesSourcePathsOrExceptionData()
    {
        Exception exception = ThrownSecret();
        exception.Data["ApiKey"] = "data-secret";

        string text = LogPrivacy.ExceptionText(exception);

        Assert.Contains(nameof(ThrownSecret), text);
        Assert.Contains(nameof(InvalidOperationException), text);
        Assert.DoesNotContain("data-secret", text);
        Assert.DoesNotContain("private-message", text);
        Assert.DoesNotContain(".cs", text);
        Assert.DoesNotContain(":line ", text);
        Assert.InRange(text.Length, 1, LogLimits.EventCharacters);
    }

    [Fact]
    public void TheSameFailureStackIsOnlyWrittenOnceAcrossWrappingLayers()
    {
        Exception root = ThrownSecret();
        LogPrivacy privacy = new();
        LogEvent first = WithException(Event("调用失败", LogEventLevel.Error), root);
        LogEvent second = WithException(Event("任务失败", LogEventLevel.Error), new InvalidOperationException("wrapper-private-message", root));

        Assert.Contains(nameof(ThrownSecret), privacy.Protect(first).RenderMessage());
        Assert.DoesNotContain(nameof(ThrownSecret), privacy.Protect(second).RenderMessage());
        Assert.Contains(nameof(InvalidOperationException), privacy.Protect(second).RenderMessage());
    }

    [Fact]
    public void WarningFailuresHaveNoRepeatedStacks()
    {
        string text = new LogPrivacy().Protect(WithException(Event("网络调用失败", LogEventLevel.Warning), ThrownSecret())).RenderMessage();

        Assert.Contains(nameof(InvalidOperationException), text);
        Assert.DoesNotContain(nameof(ThrownSecret), text);
    }

    [Fact]
    public void RoutineFloodDoesNotConsumeTheWarningOrErrorRateBudget()
    {
        Capture sink = new();
        using Logger destination = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        LogQueueMonitor queue = new();
        using LogWriteGuard guard = new(destination, queue);
        Stopwatch elapsed = Stopwatch.StartNew();

        for (int index = 0; index < 1000; index++)
        {
            guard.Emit(Event("普通计数 {Count}", LogEventLevel.Information, new LogEventProperty("Count", new ScalarValue(index))));
        }

        guard.Emit(Event("故障警告", LogEventLevel.Warning));
        guard.Emit(Event("致命故障", LogEventLevel.Fatal));

        int routine = sink.Events.Count(logEvent => logEvent.Level == LogEventLevel.Information);
        int windows = (int)Math.Ceiling(elapsed.Elapsed.TotalSeconds) + 1;

        Assert.InRange(routine, 1, LogLimits.RoutinePerSecond * windows);
        Assert.Contains(sink.Events, logEvent => logEvent.RenderMessage() == "故障警告");
        Assert.Contains(sink.Events, logEvent => logEvent.RenderMessage() == "致命故障");
        guard.Dispose();
        Assert.Contains(sink.Events, logEvent => logEvent.RenderMessage().StartsWith("日志保护已合并丢弃", StringComparison.Ordinal));
    }

    [Fact]
    public void ReservedQueueSpaceRejectsRoutineEventsButStillAcceptsErrors()
    {
        Capture sink = new();
        using Logger destination = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        LogQueueMonitor queue = new();
        queue.StartMonitoring(new QueueState { Count = LogLimits.QueueCapacity - LogLimits.ErrorReserve });
        using LogWriteGuard guard = new(destination, queue);

        guard.Emit(Event("普通事件", LogEventLevel.Information));
        guard.Emit(Event("故障事件", LogEventLevel.Error));

        Assert.Equal("故障事件", Assert.Single(sink.Events).RenderMessage());
    }

    [Fact]
    public async Task SlowStorageNeverBlocksTheCallerAndOnlySanitizedEventsEnterTheAsyncQueue()
    {
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        Capture sink = new(entered, release);
        LogQueueMonitor queue = new();
        Logger destination = new LoggerConfiguration().MinimumLevel.Verbose()
            .WriteTo.Async(writer => writer.Sink(sink), bufferSize: 4, blockWhenFull: false, monitor: queue)
            .CreateLogger();
        LogWriteGuard guard = new(destination, queue);

        try
        {
            guard.Emit(Event("第一次写入 {ApiKey}", LogEventLevel.Error, new LogEventProperty("ApiKey", new ScalarValue("queue-secret"))));
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), Token));

            Task caller = Task.Run(() =>
            {
                for (int index = 0; index < 100; index++)
                {
                    guard.Emit(Event("继续写入 {ApiKey}", LogEventLevel.Information, new LogEventProperty("ApiKey", new ScalarValue("queue-secret"))));
                }
            }, Token);

            await caller.WaitAsync(TimeSpan.FromSeconds(3), Token);
            Assert.InRange(queue.Count, 0, 4);
            Assert.True(queue.DroppedCount > 0);
        }
        finally
        {
            release.Set();
            guard.Dispose();
        }

        Assert.NotEmpty(sink.Events);
        Assert.All(sink.Events, logEvent =>
        {
            Assert.DoesNotContain("queue-secret", logEvent.RenderMessage());
            Assert.Null(logEvent.Exception);
        });
        Assert.All(sink.Threads, thread => Assert.NotEqual(Environment.CurrentManagedThreadId, thread));
    }

    [Fact]
    public void RealFileOutputKeepsTheLevelSwitchAndDrainsOnDisposeWithoutLeakingContext()
    {
        StoragePathHelper paths = new(_root, true);
        LoggingLevelSwitch level = new();

        using (Logger logger = LogBootstrapper.Create(paths, new LogOptions(), level))
        {
            Serilog.ILogger application = logger.ForContext("SourceContext", "TY.Tests.Logging")
                .ForContext("ApiKey", "context-secret");
            application.Debug("默认级别不记录的过程");
            application.Information("完成 {Count} 项，地址 {Url}", 3, "https://private.example.test");
            level.MinimumLevel = LogEventLevel.Verbose;
            application.Debug("详细过程 {Account}", "private-account");
        }

        string text = string.Concat(Directory.GetFiles(paths.LogRoot, LogBootstrapper.FileSearchPattern).Select(File.ReadAllText));

        Assert.DoesNotContain("默认级别不记录", text);
        Assert.Contains("完成 3 项", text);
        Assert.Contains("详细过程", text);
        AssertNoSecrets(text);
        Assert.DoesNotContain("context-secret", text);
        Assert.DoesNotContain("private-account", text);
    }

    [Fact]
    public void RollingFilesCannotExceedThePerFileOrTotalByteBudget()
    {
        Directory.CreateDirectory(_root);
        const long fileBytes = 64 * 1024;
        const long totalBytes = fileBytes * 2;
        LogPrivacy privacy = new();
        string template = new string('字', 1800) + " {Count}";

        using (Logger writer = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.File(
            Path.Combine(_root, LogBootstrapper.FileNamePattern),
            outputTemplate: "{Message:lj}{NewLine}",
            fileSizeLimitBytes: fileBytes - LogLimits.EventBytes,
            rollOnFileSizeLimit: true,
            retainedFileCountLimit: 2,
            rollingInterval: RollingInterval.Day,
            buffered: true,
            hooks: new LogFileBudget(fileBytes, totalBytes)).CreateLogger())
        {
            for (int index = 0; index < 200; index++)
            {
                writer.Write(privacy.Protect(Event(template, LogEventLevel.Information, new LogEventProperty("Count", new ScalarValue(index)))));
            }
        }

        FileInfo[] files = new DirectoryInfo(_root).GetFiles(LogBootstrapper.FileSearchPattern);

        Assert.InRange(files.Length, 1, 2);
        Assert.All(files, file => Assert.InRange(file.Length, 1, fileBytes));
        Assert.InRange(files.Sum(file => file.Length), 1, totalBytes);
        Assert.Contains("199", string.Concat(files.Select(file => File.ReadAllText(file.FullName))));
    }

    [Fact]
    public void OpeningAFileReservesItsEntireGrowthBudgetAndDeletesOnlyOldLogFiles()
    {
        Directory.CreateDirectory(_root);
        string old = Path.Combine(_root, "天衍-20000101.log");
        string keeper = Path.Combine(_root, "私有数据.txt");
        File.WriteAllBytes(old, new byte[100_000]);
        File.WriteAllText(keeper, "保留");
        string current = Path.Combine(_root, "天衍-20261104.log");

        using FileStream stream = new(current, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        Stream opened = new LogFileBudget(64_000, 128_000).OnFileOpened(current, stream, Encoding.UTF8);

        Assert.Same(stream, opened);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(keeper));
    }

    [Fact]
    public void UnreleasableStorageBudgetStopsAppendingInsteadOfGrowingWithoutBound()
    {
        Directory.CreateDirectory(_root);
        string old = Path.Combine(_root, "天衍-20000101.log");
        File.WriteAllBytes(old, new byte[100_000]);
        using FileStream locked = new(old, FileMode.Open, FileAccess.Read, FileShare.Read);
        string current = Path.Combine(_root, "天衍-20261104.log");
        FileStream stream = new(current, FileMode.CreateNew, FileAccess.Write, FileShare.Read);

        Assert.Throws<IOException>(() => new LogFileBudget(64_000, 128_000).OnFileOpened(current, stream, Encoding.UTF8));
        Assert.False(stream.CanWrite);
        Assert.Equal(0, new FileInfo(current).Length);
    }

    [Fact]
    public void HardLimitsNormalizeTamperedSettingsAndRejectOutOfRangeFormValues()
    {
        LogOptions options = new()
        {
            RetainedDays = int.MaxValue,
            FileSizeLimitMegabytes = int.MaxValue,
            TotalSizeLimitMegabytes = int.MaxValue
        };
        options.Normalize();

        Assert.Equal(LogLimits.MaximumRetainedDays, options.RetainedDays);
        Assert.Equal(LogLimits.MaximumFileMegabytes, options.FileSizeLimitMegabytes);
        Assert.Equal(LogLimits.MaximumTotalMegabytes, options.TotalSizeLimitMegabytes);
        Assert.Equal(LogEventLevel.Information, LogBootstrapper.ResolveLevel("999"));
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }

    private static LogEvent Event(string template, LogEventLevel level, params LogEventProperty[] properties)
    {
        return new LogEvent(DateTimeOffset.Now, level, null, new MessageTemplateParser().Parse(template),
            properties.Append(new LogEventProperty("SourceContext", new ScalarValue("TY.Tests.Logging"))));
    }

    private static LogEvent WithException(LogEvent original, Exception exception)
    {
        return new LogEvent(original.Timestamp, original.Level, exception, original.MessageTemplate,
            original.Properties.Select(pair => new LogEventProperty(pair.Key, pair.Value)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Exception ThrownSecret()
    {
        try
        {
            throw new InvalidOperationException("private-message https://private.example.test key=private-key");
        }
        catch (InvalidOperationException failure)
        {
            return failure;
        }
    }

    private static void AssertNoSecrets(string text)
    {
        Assert.DoesNotContain("https://", text);
        Assert.DoesNotContain("example.test", text);
        Assert.DoesNotContain("private-token", text);
        Assert.DoesNotContain("?key=", text);
    }

    private sealed class Capture(ManualResetEventSlim? entered = null, ManualResetEventSlim? release = null) : ILogEventSink
    {
        public ConcurrentQueue<LogEvent> Events { get; } = new();

        public ConcurrentQueue<int> Threads { get; } = new();

        public void Emit(LogEvent logEvent)
        {
            entered?.Set();
            release?.Wait(TimeSpan.FromSeconds(10), Token);
            Events.Enqueue(logEvent);
            Threads.Enqueue(Environment.CurrentManagedThreadId);
        }
    }

    private sealed class QueueState : IAsyncLogEventSinkInspector
    {
        public int BufferSize => LogLimits.QueueCapacity;

        public int Count { get; init; }

        public long DroppedMessagesCount => 0;
    }
}
