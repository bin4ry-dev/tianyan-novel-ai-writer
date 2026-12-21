using System;
using System.IO;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Framework.UI.Shell;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(ShellState))]
internal sealed partial class ShellStateJson : JsonSerializerContext
{
}

public sealed class ShellState
{
    public const double DefaultWidth = 1400;

    public const double DefaultHeight = 1000;

    public const double DefaultProjectWeight = 2;

    public const double DefaultEditorWeight = 4.5;

    public const double DefaultChatWeight = 3.5;

    public double Left { get; set; }

    public double Top { get; set; }

    public double Width { get; set; } = DefaultWidth;

    public double Height { get; set; } = DefaultHeight;

    public bool HasPosition { get; set; }

    public bool IsMaximized { get; set; }

    public bool IsTopmost { get; set; }

    public bool IsLeftBarExpanded { get; set; } = true;

    public double ProjectWeight { get; set; } = DefaultProjectWeight;

    public double EditorWeight { get; set; } = DefaultEditorWeight;

    public double ChatWeight { get; set; } = DefaultChatWeight;

    public string? SelectedEntry { get; set; }
}

public static class ShellPlacement
{
    public const double MinimumVisible = 120;

    public const double MinimumSize = 200;

    public static bool IsUsable(ShellState state, Rect screen)
    {
        if (!state.HasPosition || state.Width < MinimumSize || state.Height < MinimumSize)
        {
            return false;
        }

        Rect overlap = Rect.Intersect(new Rect(state.Left, state.Top, state.Width, state.Height), screen);

        return !overlap.IsEmpty && overlap.Width >= MinimumVisible && overlap.Height >= MinimumVisible;
    }

    public static Size Clamp(ShellState state, Rect screen)
    {
        return new Size(
            Math.Min(state.Width, screen.Width),
            Math.Min(state.Height, screen.Height));
    }

    public static Rect VirtualScreen()
    {
        return new Rect(
            SystemParameters.VirtualScreenLeft,
            SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth,
            SystemParameters.VirtualScreenHeight);
    }
}

public sealed class ShellStateStore : IDisposable
{
    public const string FeaturePath = @"UI\Shell";

    public const string FileName = "外壳.json";

    private static readonly JsonTypeInfo<ShellState> TypeInfo =
        JsonTypeInfoFactory.Readable<ShellState>(ShellStateJson.Default);

    private readonly IStoragePathHelper _paths;

    private readonly IJsonStore _store;

    private ShellState _current;

    private ShellState? _pending;

    public ShellStateStore(IStoragePathHelper paths, IJsonStore store)
    {
        _paths = paths;
        _store = store;
        _current = store.Read(FilePath, TypeInfo) ?? new ShellState();
    }

    public string DirectoryPath => _paths.GetFeaturePath(StorageLayer.Framework, FeaturePath, StorageZone.Settings);

    public string FilePath => Path.Combine(DirectoryPath, FileName);

    public ShellState Current => _current;

    public void Capture(ShellState state)
    {
        _pending = state;
    }

    public async Task SaveAsync(ShellState state)
    {
        await Task.Run(() => _store.Write(FilePath, state, TypeInfo));

        _current = state;
    }

    public void Dispose()
    {
        ShellState? pending = Interlocked.Exchange(ref _pending, null);

        if (pending is null)
        {
            return;
        }

        _store.Write(FilePath, pending, TypeInfo);
        _current = pending;
    }
}
