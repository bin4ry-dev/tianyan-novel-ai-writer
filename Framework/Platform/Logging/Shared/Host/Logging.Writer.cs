using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.Platform.Logging;

public static class LogBootstrapper
{
    public const string LevelOverrideVariable = "TY_LOG_LEVEL";

    public const string ConsoleVariable = "TY_LOG_CONSOLE";

    public const string FileNamePattern = "天衍-.log";

    public const string FileSearchPattern = "天衍-*.log";

    private const string OutputTemplate = "{Timestamp:HH:mm:ss} [{Level:u3}] {Message:lj}{NewLine}";

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetConsoleWindow();

    public static bool HasConsole()
    {
        return HasConsoleWindow()
            || string.Equals(Environment.GetEnvironmentVariable(ConsoleVariable), "1", StringComparison.Ordinal);
    }

    public static bool HasConsoleWindow()
    {
        return GetConsoleWindow() != IntPtr.Zero;
    }

    public static Logger Create(IStoragePathHelper paths, LogOptions options, LoggingLevelSwitch levelSwitch)
    {
        levelSwitch.MinimumLevel = ResolveLevel(options.Level);

        long fileBytes = LogLimits.FileMegabytes(options.FileSizeLimitMegabytes) * 1024L * 1024L;
        long totalBytes = LogLimits.TotalMegabytes(options.TotalSizeLimitMegabytes, options.FileSizeLimitMegabytes) * 1024L * 1024L;
        LogQueueMonitor queue = new();
        bool console = HasConsole();

        if (console && Console.IsOutputRedirected)
        {
            Console.OutputEncoding = Encoding.UTF8;
        }

        Logger destination = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .WriteTo.Async(writer =>
            {
                writer.File(
                    path: Path.Combine(paths.LogRoot, FileNamePattern),
                    outputTemplate: OutputTemplate,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: (int)(totalBytes / fileBytes),
                    retainedFileTimeLimit: TimeSpan.FromDays(LogLimits.RetainedDays(options.RetainedDays)),
                    fileSizeLimitBytes: fileBytes - LogLimits.EventBytes,
                    rollOnFileSizeLimit: true,
                    buffered: true,
                    encoding: new UTF8Encoding(false),
                    hooks: new LogFileBudget(fileBytes, totalBytes),
                    flushToDiskInterval: TimeSpan.FromSeconds(2));

                if (console)
                {
                    writer.Console(outputTemplate: OutputTemplate);
                }
            }, bufferSize: LogLimits.QueueCapacity, blockWhenFull: false, monitor: queue)
            .CreateLogger();

        LoggerConfiguration configuration = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(levelSwitch)
            .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
            .MinimumLevel.Override("System", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Sink(new LogWriteGuard(destination, queue));

        foreach (ModuleLevel module in options.ModuleLevels)
        {
            if (string.IsNullOrWhiteSpace(module.Prefix) || !TryParseLevel(module.Level, out LogEventLevel level))
            {
                continue;
            }

            configuration = configuration.MinimumLevel.Override(module.Prefix.Trim(), level);
        }

        return configuration.CreateLogger();
    }

    public static async Task ResetAsync(LogOptionsStore store, LoggingLevelSwitch levelSwitch)
    {
        LogOptions defaults = new();

        await store.SaveAsync(defaults);

        levelSwitch.MinimumLevel = ResolveLevel(defaults.Level);
    }

    public static LogEventLevel ResolveLevel(string configured)
    {
        string? overridden = Environment.GetEnvironmentVariable(LevelOverrideVariable);

        if (TryParseLevel(overridden, out LogEventLevel fromEnvironment))
        {
            return fromEnvironment;
        }

        if (TryParseLevel(configured, out LogEventLevel fromSettings))
        {
            return fromSettings;
        }

        return LogEventLevel.Information;
    }

    private static bool TryParseLevel(string? text, out LogEventLevel level)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            level = LogEventLevel.Information;

            return false;
        }

        return Enum.TryParse(text, true, out level) && Enum.IsDefined(level);
    }
}
