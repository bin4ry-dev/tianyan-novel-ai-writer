using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Shell;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.UI.Shell;

public class ShellStateStoreTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    public ShellStateStoreTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public void DefaultsMatchTheValuesHardCodedInTheWindowMarkup()
    {
        ShellState state = NewStore().Current;

        Assert.Equal(ShellState.DefaultWidth, state.Width);
        Assert.Equal(ShellState.DefaultHeight, state.Height);
        Assert.False(state.HasPosition);
        Assert.False(state.IsMaximized);
        Assert.True(state.IsLeftBarExpanded);
        Assert.Equal(ShellState.DefaultProjectWeight, state.ProjectWeight);
        Assert.Equal(ShellState.DefaultEditorWeight, state.EditorWeight);
        Assert.Equal(ShellState.DefaultChatWeight, state.ChatWeight);
        Assert.Null(state.SelectedEntry);
    }

    [Fact]
    public void TheFileLandsInTheMirroredSettingsZone()
    {
        string expected = Path.Combine(_root, "Framework", "UI", "Shell", "Settings", ShellStateStore.FileName);

        Assert.Equal(expected, NewStore().FilePath);
    }

    [Fact]
    public async Task SavedStateComesBackOnTheNextStart()
    {
        await NewStore().SaveAsync(new ShellState
        {
            Left = 120,
            Top = 80,
            Width = 1024,
            Height = 768,
            HasPosition = true,
            IsMaximized = true,
            IsTopmost = true,
            IsLeftBarExpanded = false,
            ProjectWeight = 3,
            EditorWeight = 5,
            ChatWeight = 2,
            SelectedEntry = "设置"
        });

        ShellState reloaded = NewStore().Current;

        Assert.Equal(120, reloaded.Left);
        Assert.Equal(1024, reloaded.Width);
        Assert.True(reloaded.HasPosition);
        Assert.True(reloaded.IsMaximized);
        Assert.True(reloaded.IsTopmost);
        Assert.False(reloaded.IsLeftBarExpanded);
        Assert.Equal(3, reloaded.ProjectWeight);
        Assert.Equal("设置", reloaded.SelectedEntry);
    }

    [Fact]
    public async Task TheFileIsReadOnceAndSharedFromMemory()
    {
        CountingJsonStore counting = new();
        ShellStateStore store = new(_paths, counting);

        _ = store.Current;
        await store.SaveAsync(new ShellState { Width = 800 });
        _ = store.Current;

        Assert.Single(counting.Reads);
        Assert.Equal(800, store.Current.Width);
    }

    [Fact]
    public async Task AFailedWriteLeavesTheMemoryStateUntouched()
    {
        CountingJsonStore failing = new() { FailWrites = true };
        ShellStateStore store = new(_paths, failing);

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(new ShellState { Width = 640 }));

        Assert.Equal(ShellState.DefaultWidth, store.Current.Width);
    }

    [Fact]
    public void CaptureTouchesNoDiskAndDisposeFlushesItOnce()
    {
        CountingJsonStore counting = new();
        ShellStateStore store = new(_paths, counting);

        store.Capture(new ShellState { Width = 900, HasPosition = true });

        Assert.Empty(counting.Writes);

        store.Dispose();

        Assert.Single(counting.Writes);
        Assert.Equal(900, store.Current.Width);

        store.Dispose();

        Assert.Single(counting.Writes);
    }

    [Fact]
    public void DisposeWithoutACaptureWritesNothing()
    {
        CountingJsonStore counting = new();

        new ShellStateStore(_paths, counting).Dispose();

        Assert.Empty(counting.Writes);
    }

    private ShellStateStore NewStore()
    {
        return new ShellStateStore(_paths, new JsonStore());
    }
}

public class ShellPlacementTests
{
    private static readonly Rect Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void AStateThatWasNeverSavedHasNoPositionSoTheWindowCenters()
    {
        Assert.False(ShellPlacement.IsUsable(new ShellState(), Screen));
    }

    [Fact]
    public void APositionWellInsideTheScreenIsAccepted()
    {
        ShellState state = new() { Left = 100, Top = 100, Width = 1200, Height = 800, HasPosition = true };

        Assert.True(ShellPlacement.IsUsable(state, Screen));
    }

    [Fact]
    public void APositionOnAMonitorThatIsGoneIsRejected()
    {
        ShellState state = new() { Left = 3000, Top = 200, Width = 1200, Height = 800, HasPosition = true };

        Assert.False(ShellPlacement.IsUsable(state, Screen));
    }

    [Fact]
    public void AWindowPeekingInByLessThanTheMinimumIsRejected()
    {
        ShellState state = new()
        {
            Left = 1920 - (ShellPlacement.MinimumVisible / 2),
            Top = 100,
            Width = 1200,
            Height = 800,
            HasPosition = true
        };

        Assert.False(ShellPlacement.IsUsable(state, Screen));
    }

    [Fact]
    public void ASavedSizeSmallerThanTheMinimumIsRejected()
    {
        ShellState state = new() { Left = 100, Top = 100, Width = 50, Height = 50, HasPosition = true };

        Assert.False(ShellPlacement.IsUsable(state, Screen));
    }

    [Fact]
    public void ClampKeepsAnOversizedWindowInsideTheScreen()
    {
        ShellState state = new() { Width = 4000, Height = 3000 };

        Size clamped = ShellPlacement.Clamp(state, Screen);

        Assert.Equal(1920, clamped.Width);
        Assert.Equal(1080, clamped.Height);
    }

    [Fact]
    public void ClampLeavesAWindowThatAlreadyFits()
    {
        ShellState state = new() { Width = 1200, Height = 800 };

        Size clamped = ShellPlacement.Clamp(state, Screen);

        Assert.Equal(1200, clamped.Width);
        Assert.Equal(800, clamped.Height);
    }
}
