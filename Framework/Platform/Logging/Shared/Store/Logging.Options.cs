using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;

namespace TY.Framework.Platform.Logging;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(LogOptions))]
internal sealed partial class LogOptionsJson : JsonSerializerContext
{
}

public sealed class ModuleLevel
{
    public string Prefix { get; set; } = string.Empty;

    public string Level { get; set; } = LogOptions.DefaultLevel;
}

public sealed class LogOptions
{
    public const string DefaultLevel = "Information";

    public const int DefaultRetainedDays = 7;

    public const int DefaultFileSizeLimitMegabytes = 20;

    public const int DefaultTotalSizeLimitMegabytes = 200;

    public const bool DefaultCrashPrompt = true;

    public static IReadOnlyList<Choice<string>> Levels { get; } =
    [
        new Choice<string>(LoggingText.LevelVerbose, "Verbose"),
        new Choice<string>(LoggingText.LevelDebug, "Debug"),
        new Choice<string>(LoggingText.LevelInformation, "Information"),
        new Choice<string>(LoggingText.LevelWarning, "Warning"),
        new Choice<string>(LoggingText.LevelError, "Error"),
        new Choice<string>(LoggingText.LevelFatal, "Fatal")
    ];

    public string Level { get; set; } = DefaultLevel;

    public int RetainedDays { get; set; } = DefaultRetainedDays;

    public int FileSizeLimitMegabytes { get; set; } = DefaultFileSizeLimitMegabytes;

    public int TotalSizeLimitMegabytes { get; set; } = DefaultTotalSizeLimitMegabytes;

    public bool CrashPrompt { get; set; } = DefaultCrashPrompt;

    public List<ModuleLevel> ModuleLevels { get; set; } = new();

    public void Normalize()
    {
        RetainedDays = LogLimits.RetainedDays(RetainedDays);
        FileSizeLimitMegabytes = LogLimits.FileMegabytes(FileSizeLimitMegabytes);
        TotalSizeLimitMegabytes = LogLimits.TotalMegabytes(TotalSizeLimitMegabytes, FileSizeLimitMegabytes);
        ModuleLevels ??= new();
    }
}

public sealed class LogOptionsStore
{
    public const string FeaturePath = @"Platform\Logging";

    public const string FileName = "日志.json";

    private static readonly JsonTypeInfo<LogOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<LogOptions>(LogOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private LogOptions _current;

    public LogOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = store.Read(FilePath, TypeInfo) ?? new LogOptions();
        _current.Normalize();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public LogOptions Current => _current;

    public async Task SaveAsync(LogOptions options)
    {
        options.Normalize();

        await Task.Run(() => _store.Write(FilePath, options, TypeInfo));

        _current = options;
    }
}
