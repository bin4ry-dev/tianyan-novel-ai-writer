using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.General.Windowing;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WindowingOptions))]
internal sealed partial class WindowingOptionsJson : JsonSerializerContext
{
}

[JsonConverter(typeof(JsonStringEnumConverter<StartupWindowState>))]
public enum StartupWindowState
{
    Remember,
    Normal,
    Maximized,
    Minimized
}

[JsonConverter(typeof(JsonStringEnumConverter<WindowCloseAction>))]
public enum WindowCloseAction
{
    Exit,
    HideToTray
}

public sealed class WindowingOptions
{
    public const StartupWindowState DefaultStartupState = StartupWindowState.Remember;

    public const WindowCloseAction DefaultCloseAction = WindowCloseAction.Exit;

    public StartupWindowState StartupState { get; set; } = DefaultStartupState;

    public WindowCloseAction CloseAction { get; set; } = DefaultCloseAction;

    public bool HideOnMinimize { get; set; }

    public bool ShowTrayIcon { get; set; } = true;

    public bool RememberPlacement { get; set; } = true;

    public WindowingOptions Normalized()
    {
        return new WindowingOptions
        {
            StartupState = Enum.IsDefined(StartupState) ? StartupState : DefaultStartupState,
            CloseAction = Enum.IsDefined(CloseAction) ? CloseAction : DefaultCloseAction,
            HideOnMinimize = HideOnMinimize,
            ShowTrayIcon = ShowTrayIcon,
            RememberPlacement = RememberPlacement
        };
    }
}

public sealed class WindowingOptionsStore
{
    public const string FeaturePath = @"General\Windowing";

    public const string FileName = "窗口.json";

    private static readonly JsonTypeInfo<WindowingOptions> TypeInfo =
        JsonTypeInfoFactory.Readable<WindowingOptions>(WindowingOptionsJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private WindowingOptions _current;

    public WindowingOptionsStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = (store.Read(FilePath, TypeInfo) ?? new WindowingOptions()).Normalized();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public WindowingOptions Current => _current;

    public async Task SaveAsync(WindowingOptions options)
    {
        WindowingOptions normalized = options.Normalized();

        await Task.Run(() => _store.Write(FilePath, normalized, TypeInfo));

        _current = normalized;
    }
}
