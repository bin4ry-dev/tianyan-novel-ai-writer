using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Core;
using Notification.Wpf.Constants;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.General.Notifications;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.General.Windowing;
using Xunit;

namespace TY.Tests.Framework.General.Notifications;

public class NotificationOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly NotificationOptionsStore _store;

    public NotificationOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new NotificationOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void MissingFileFallsBackToDefaults()
    {
        NotificationOptions options = _store.Current;

        Assert.True(options.Enabled);
        Assert.True(options.KeepVisibleOnHover);
        Assert.Equal(NotificationOptions.DefaultPlacement, options.Placement);
        Assert.Equal(NotificationOptions.DefaultDurationSeconds, options.DurationSeconds);
        Assert.Equal(NotificationOptions.DefaultVisibleCount, options.VisibleCount);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(
            _root,
            "Framework",
            "General",
            "Notifications",
            "Settings",
            NotificationOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Fact]
    public async Task SavedOptionsRoundTrip()
    {
        await _store.SaveAsync(new NotificationOptions
        {
            Enabled = false,
            KeepVisibleOnHover = false,
            Placement = NotificationPlacement.TopCenter,
            DurationSeconds = 9,
            VisibleCount = 6
        });

        NotificationOptions options = NewStore().Current;

        Assert.False(options.Enabled);
        Assert.False(options.KeepVisibleOnHover);
        Assert.Equal(NotificationPlacement.TopCenter, options.Placement);
        Assert.Equal(9, options.DurationSeconds);
        Assert.Equal(6, options.VisibleCount);
    }

    [Fact]
    public async Task PlacementIsStoredByNameSoTheFileStaysReadable()
    {
        await _store.SaveAsync(new NotificationOptions { Placement = NotificationPlacement.BottomLeft });

        Assert.Contains("BottomLeft", File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public async Task CorruptedOptionsFileFallsBackToDefaults()
    {
        await _store.SaveAsync(new NotificationOptions { DurationSeconds = 30 });
        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(NotificationOptions.DefaultDurationSeconds, NewStore().Current.DurationSeconds);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        NotificationOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new NotificationOptions { DurationSeconds = 8 }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.Equal(8, store.Current.DurationSeconds);
    }

    [Fact]
    public void EveryPlacementIsSelectableInTheUI()
    {
        NotificationPlacement[] offered = NotificationOptions.Placements
            .Select(choice => choice.Value)
            .OrderBy(placement => placement)
            .ToArray();

        NotificationPlacement[] all = Enum.GetValues<NotificationPlacement>()
            .OrderBy(placement => placement)
            .ToArray();

        Assert.Equal(all, offered);
    }

    [Fact]
    public void QuietWindowInsideOneDayCoversOnlyThatWindow()
    {
        NotificationOptions options = new() { QuietHours = true, QuietFrom = "13:00", QuietTo = "14:00" };

        Assert.False(options.IsQuiet(new TimeOnly(12, 59)));
        Assert.True(options.IsQuiet(new TimeOnly(13, 0)));
        Assert.True(options.IsQuiet(new TimeOnly(13, 59)));
        Assert.False(options.IsQuiet(new TimeOnly(14, 0)));
    }

    [Fact]
    public void QuietWindowAcrossMidnightCoversBothSides()
    {
        NotificationOptions options = new() { QuietHours = true, QuietFrom = "22:00", QuietTo = "07:00" };

        Assert.True(options.IsQuiet(new TimeOnly(23, 59)));
        Assert.True(options.IsQuiet(new TimeOnly(0, 30)));
        Assert.True(options.IsQuiet(new TimeOnly(6, 59)));
        Assert.False(options.IsQuiet(new TimeOnly(7, 0)));
        Assert.False(options.IsQuiet(new TimeOnly(12, 0)));
    }

    [Fact]
    public void QuietHoursAreIgnoredWhenSwitchedOffOrUnreadable()
    {
        Assert.False(new NotificationOptions { QuietFrom = "22:00", QuietTo = "07:00" }.IsQuiet(new TimeOnly(23, 0)));
        Assert.False(new NotificationOptions { QuietHours = true, QuietFrom = "乱写", QuietTo = "07:00" }.IsQuiet(new TimeOnly(23, 0)));
        Assert.False(new NotificationOptions { QuietHours = true, QuietFrom = "22:00", QuietTo = "22:00" }.IsQuiet(new TimeOnly(22, 0)));
    }

    [Fact]
    public void ShowingIsAllowedOnlyWhenEnabledLoudEnoughAndOutsideQuietHours()
    {
        NotificationOptions options = new() { MinimumLevel = NotificationLevel.Warning };

        Assert.False(options.Allows(NotificationLevel.Information, new TimeOnly(12, 0)));
        Assert.False(options.Allows(NotificationLevel.Success, new TimeOnly(12, 0)));
        Assert.True(options.Allows(NotificationLevel.Warning, new TimeOnly(12, 0)));
        Assert.True(options.Allows(NotificationLevel.Error, new TimeOnly(12, 0)));

        options.Enabled = false;

        Assert.False(options.Allows(NotificationLevel.Error, new TimeOnly(12, 0)));
    }

    private NotificationOptionsStore NewStore()
    {
        return new NotificationOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}

[Collection("通知外观")]
public class NotificationLevelsTests
{
    [Fact]
    public void EveryLevelHasAnAppearanceRow()
    {
        NotificationLevel[] offered = NotificationLevels.Choices
            .Select(choice => choice.Value)
            .OrderBy(level => level)
            .ToArray();

        NotificationLevel[] all = Enum.GetValues<NotificationLevel>()
            .OrderBy(level => level)
            .ToArray();

        Assert.Equal(all, offered);
    }

    [Fact]
    public void EveryLevelHasAChineseName()
    {
        Assert.All(
            Enum.GetValues<NotificationLevel>(),
            level => Assert.False(string.IsNullOrWhiteSpace(NotificationLevels.Describe(level))));
    }

    [Fact]
    public void AppearanceColorKeysExistInEveryPalette()
    {
        string[] used =
        [
            NotificationService.SurfaceKey,
            NotificationService.ForegroundKey,
            .. NotificationLevels.AccentKeys
        ];

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            Assert.All(used, key => Assert.IsAssignableFrom<Brush>(resources[key]));
        }
    }

    [Fact]
    public void SurfaceMatchesTheBrushTheDropDownPopupUses()
    {
        Assert.Equal("ShellPopupBrush", NotificationService.SurfaceKey);
        Assert.Equal(ThemeGradients.PopupKey, NotificationService.SurfaceKey);
    }

    [Fact]
    public void PaintingPushesTheActivePaletteIntoTheToastSurface()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            NotificationService.Paint(resources);

            Brush surface = (Brush)resources[NotificationService.SurfaceKey];

            Assert.Same(surface, NotificationConstants.DefaultBackgroundColor);
            Assert.Same(surface, NotificationConstants.InformationBackgroundColor);
            Assert.Same(surface, NotificationConstants.SuccessBackgroundColor);
            Assert.Same(surface, NotificationConstants.WarningBackgroundColor);
            Assert.Same(surface, NotificationConstants.ErrorBackgroundColor);
            Assert.Same(resources[NotificationService.ForegroundKey], NotificationConstants.DefaultForegroundColor);
        }
    }

    [Fact]
    public void PaintingGivesEveryLevelItsOwnPaletteIconColor()
    {
        ResourceDictionary resources = ThemePalettes.Find(ThemePalettes.DarkId).CreateResources();

        NotificationService.Paint(resources);

        Assert.Same(resources["ShellAccentBrush"], NotificationConstants.InformationIconColor);
        Assert.Same(resources["IconOkBrush"], NotificationConstants.SuccessIconColor);
        Assert.Same(resources["IconWarnBrush"], NotificationConstants.WarningIconColor);
        Assert.Same(resources["ShellDangerBrush"], NotificationConstants.ErrorIconColor);
    }

    [Fact]
    public void PaintingSurvivesAThemeSwitch()
    {
        ResourceDictionary light = ThemePalettes.Find(ThemePalettes.LightId).CreateResources();
        ResourceDictionary dark = ThemePalettes.Find(ThemePalettes.DarkId).CreateResources();

        NotificationService.Paint(light);
        NotificationService.Paint(dark);

        Assert.Same(dark[NotificationService.SurfaceKey], NotificationConstants.InformationBackgroundColor);
        Assert.NotSame(light[NotificationService.SurfaceKey], NotificationConstants.InformationBackgroundColor);
    }

    [Fact]
    public void MissingResourcesLeaveTheSurfaceUntouched()
    {
        ResourceDictionary palette = ThemePalettes.Find(ThemePalettes.LightId).CreateResources();

        NotificationService.Paint(palette);
        NotificationService.Paint(null);
        NotificationService.Paint(new ResourceDictionary());

        Assert.Same(palette[NotificationService.SurfaceKey], NotificationConstants.InformationBackgroundColor);
    }

    [Fact]
    public void PerNotificationColorsCarryTheSamePaletteValues()
    {
        ResourceDictionary resources = ThemePalettes.Find(ThemePalettes.DarkId).CreateResources();

        SolidColorBrush surface = (SolidColorBrush)resources[NotificationService.SurfaceKey];
        NotificationColor tinted = Assert.NotNull(NotificationService.Tint(resources, NotificationService.SurfaceKey));

        Assert.Equal(surface.Color.A, tinted.A);
        Assert.Equal(surface.Color.R, tinted.R);
        Assert.Equal(surface.Color.G, tinted.G);
        Assert.Equal(surface.Color.B, tinted.B);
    }

    [Fact]
    public void UnknownKeyTintsToNothingInsteadOfAnInventedColor()
    {
        Assert.Null(NotificationService.Tint(new ResourceDictionary(), "不存在的键"));
        Assert.Null(NotificationService.Tint(null, NotificationService.SurfaceKey));
    }
}

public class NotificationHistoryTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly string _root;

    public NotificationHistoryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void RecordsLandInTheDataZoneNotTheSettingsZone()
    {
        using NotificationHistory history = Create();

        string expected = Path.Combine(_root, "Framework", "General", "Notifications", "Data", NotificationHistory.FileName);

        Assert.Equal(expected, history.FilePath);
    }

    [Fact]
    public void NewestRecordComesFirst()
    {
        using NotificationHistory history = Create();

        history.Add(NotificationLevel.Information, "一", "第一条");
        history.Add(NotificationLevel.Error, "二", "第二条");

        Assert.Equal(["二", "一"], history.Records.Select(record => record.Title));
        Assert.Equal(NotificationLevel.Error, history.Records[0].Level);
        Assert.Contains("二", history.Records[0].Describe());
    }

    [Fact]
    public void OldestRecordsFallOffAtCapacity()
    {
        using NotificationHistory history = Create();

        for (int index = 0; index < NotificationHistory.Capacity + 5; index++)
        {
            history.Add(NotificationLevel.Information, $"第 {index} 条", "正文");
        }

        Assert.Equal(NotificationHistory.Capacity, history.Records.Count);
        Assert.Equal("第 104 条", history.Records[0].Title);
    }

    [Fact]
    public void NothingIsWrittenUntilTheHistoryIsFlushed()
    {
        NotificationHistory history = Create();

        history.Add(NotificationLevel.Information, "标题", "正文");

        Assert.False(File.Exists(history.FilePath));

        history.Dispose();

        Assert.True(File.Exists(history.FilePath));
    }

    [Fact]
    public void RecordsSurviveARestart()
    {
        NotificationHistory history = Create();

        history.Add(NotificationLevel.Warning, "上次的提醒", "正文");
        history.Dispose();

        using NotificationHistory reopened = Create();

        NotificationRecord record = Assert.Single(reopened.Records);

        Assert.Equal("上次的提醒", record.Title);
        Assert.Equal(NotificationLevel.Warning, record.Level);
    }

    [Fact]
    public void ClearingEmptiesTheFileToo()
    {
        NotificationHistory history = Create();

        history.Add(NotificationLevel.Information, "标题", "正文");
        history.Clear();

        Assert.Empty(history.Records);

        history.Dispose();

        using NotificationHistory reopened = Create();

        Assert.Empty(reopened.Records);
    }

    [Fact]
    public void ChangesRaiseOneNotificationEach()
    {
        using NotificationHistory history = Create();

        int changes = 0;
        history.Changed += (_, _) => changes++;

        history.Add(NotificationLevel.Information, "标题", "正文");
        history.Clear();

        Assert.Equal(2, changes);
    }

    [Fact]
    public void HistoryFileIsReadOnceAndSharedFromMemory()
    {
        CountingJsonStore json = new();
        using NotificationHistory history = Create(json);

        _ = history.Records;
        _ = history.Records;

        Assert.Single(json.Reads);
    }

    [Fact]
    public void RepeatedReadsReuseTheSameSnapshot()
    {
        using NotificationHistory history = Create();

        IReadOnlyList<NotificationRecord> first = history.Records;

        Assert.Same(first, history.Records);

        history.Add(NotificationLevel.Information, "标题", "正文");

        Assert.NotSame(first, history.Records);
    }

    [Fact]
    public void RecordingANotificationTouchesNoDisk()
    {
        CountingJsonStore json = new();
        using NotificationHistory history = Create(json);

        history.Add(NotificationLevel.Error, "标题", "正文");
        history.Add(NotificationLevel.Error, "标题", "正文");

        Assert.Empty(json.Reads);
        Assert.Empty(json.Writes);
    }

    [Fact]
    public void LoadingTheHistoryLeavesTheNotificationPathUnblocked()
    {
        using BlockingJsonStore json = new();
        using NotificationHistory history = Create(json);

        Task<IReadOnlyList<NotificationRecord>> load = Task.Run(() => history.Records);

        Assert.True(json.Entered.Wait(TimeSpan.FromSeconds(5), Token));

        Task recording = Task.Run(() => history.Add(NotificationLevel.Error, "标题", "正文"), Token);

        Assert.True(Blocking.Wait(recording, TimeSpan.FromSeconds(2)));

        json.Release.Set();

        Assert.True(Blocking.Wait(load, TimeSpan.FromSeconds(5)));
        Assert.Equal("标题", history.Records[0].Title);
    }

    [Fact]
    public void FreshRecordsStayOnTopOfTheStoredOnes()
    {
        NotificationHistory first = Create();
        first.Add(NotificationLevel.Information, "旧的", "正文");
        first.Dispose();

        using NotificationHistory second = Create();
        second.Add(NotificationLevel.Warning, "新的", "正文");

        Assert.Equal(["新的", "旧的"], second.Records.Select(record => record.Title));
    }

    private NotificationHistory Create(IJsonStore? store = null)
    {
        return new NotificationHistory(
            new StoragePathHelper(_root, true),
            store ?? new JsonStore(),
            NullLogger<NotificationHistory>.Instance);
    }
}

[Collection("通知外观")]
public class NotificationsViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly NotificationOptionsStore _store;

    private readonly RecordingNotifications _notifications = new();

    private readonly NotificationConfiguration _configuration = new();

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingTray _tray = new();

    private readonly FixedClock _clock = new();

    private NotificationHistory? _history;

    private NotificationService? _service;

    public NotificationsViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new NotificationOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void SaveIsDisabledUntilSomethingChanges()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.DurationSeconds = 9;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void OutOfRangeDurationIsRejected()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.DurationSeconds = NotificationOptions.MaximumDurationSeconds + 1;

        Assert.NotNull(viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.False(viewModel.TestCommand.CanExecute(NotificationLevel.Information));
    }

    [Fact]
    public void OutOfRangeVisibleCountIsRejected()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.VisibleCount = 0;

        Assert.NotNull(viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task SavingPersistsAndAppliesImmediately()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.Placement = NotificationPlacement.TopRight;
        viewModel.DurationSeconds = 12;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(NotificationPosition.TopRight, _configuration.MessagePosition);
        Assert.Equal(TimeSpan.FromSeconds(12), _configuration.DefaultExpirationTime);
        Assert.Equal(12, NewStore().Current.DurationSeconds);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void TestSendsOneNotificationPerRequestedLevel()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        foreach (NotificationLevel level in Enum.GetValues<NotificationLevel>())
        {
            viewModel.TestCommand.Execute(level);
        }

        NotificationType[] expected =
        [
            NotificationType.Information,
            NotificationType.Success,
            NotificationType.Warning,
            NotificationType.Error
        ];

        Assert.Equal(expected, _notifications.Requests.Select(request => request.Type));
        Assert.All(
            _notifications.Requests,
            request => Assert.Equal(NotificationsText.SampleMessage, request.Message));
    }

    [Fact]
    public void TestUsesUnsavedEditsSoThePreviewMatchesTheForm()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.Placement = NotificationPlacement.BottomCenter;
        viewModel.TestCommand.Execute(NotificationLevel.Warning);

        Assert.Equal(NotificationPosition.BottomCenter, _configuration.MessagePosition);
        Assert.Equal(NotificationOptions.DefaultPlacement, _store.Current.Placement);
    }

    [Fact]
    public void DisabledNotificationsTellTheUserWhyNothingAppeared()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.Enabled = false;
        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Equal(NotificationsText.StatusDisabled, viewModel.Status);
        Assert.Empty(_notifications.Requests);
    }

    [Fact]
    public void ResetRestoresDefaultsWithoutSaving()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.DurationSeconds = 20;
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(NotificationOptions.DefaultDurationSeconds, viewModel.DurationSeconds);
        Assert.Equal(NotificationOptions.DefaultPlacement, viewModel.Placement);
        Assert.Equal(NotificationOptions.DefaultDurationSeconds, _store.Current.DurationSeconds);
    }

    [Fact]
    public void ClearVisibleAsksTheNotifierToCollapseEverything()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.ClearVisibleCommand.Execute(null);

        Assert.Equal(1, _notifications.DismissAllCalls);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_store.DirectoryPath, Assert.Single(_shell.Opened));
    }

    [Fact]
    public void StoredOptionsReachTheLibraryOnStartupWithoutOpeningTheSettingsPage()
    {
        Blocking.Wait(_store.SaveAsync(new NotificationOptions { Placement = NotificationPlacement.TopLeft, VisibleCount = 7 }));

        NotificationOptionsStore reloaded = NewStore();
        NotificationConfiguration configuration = new();

        new NotificationService(_notifications, configuration, reloaded, History(), _tray, _clock).ApplyStored();

        Assert.Equal(NotificationPosition.TopLeft, configuration.MessagePosition);
        Assert.Equal(7u, configuration.MaxOverlayWindowCount);
    }

    [Fact]
    public void BackgroundedWindowGetsATrayBubbleInsteadOfAnInAppToast()
    {
        _tray.IsWindowInForeground = false;

        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Error);

        (NotificationLevel Level, string Title, string Message) bubble = Assert.Single(_tray.Bubbles);

        Assert.Equal(NotificationLevel.Error, bubble.Level);
        Assert.Empty(_notifications.Requests);
    }

    [Fact]
    public void ForegroundWindowKeepsTheInAppToast()
    {
        _tray.IsWindowInForeground = true;

        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Empty(_tray.Bubbles);
        Assert.Single(_notifications.Requests);
    }

    [Fact]
    public void MissingTrayFallsBackToTheInAppToastInsteadOfDroppingTheMessage()
    {
        _tray.IsWindowInForeground = false;
        _tray.CanShowBubble = false;

        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Warning);

        Assert.Empty(_tray.Bubbles);
        Assert.Single(_notifications.Requests);
    }

    private NotificationOptionsStore NewStore()
    {
        return new NotificationOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    [Fact]
    public void ConfigSectionPointsAtTheMirroredSettingsFile()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        Assert.Equal(_store.FilePath, viewModel.OptionsFilePath);
        Assert.EndsWith(NotificationOptionsStore.FileName, viewModel.OptionsFilePath);
    }

    [Fact]
    public void EveryNotificationIsRecordedInTheHistoryEvenWhenItWentToTheTray()
    {
        _tray.IsWindowInForeground = false;

        NotificationsViewModel viewModel = CreateViewModel();

        Blocking.Wait(viewModel.RefreshCommand.ExecuteAsync(null));
        viewModel.TestCommand.Execute(NotificationLevel.Error);

        NotificationRecord record = Assert.Single(History().Records);

        Assert.Equal(NotificationLevel.Error, record.Level);
        Assert.Equal(NotificationsText.SampleMessage, record.Message);
        Assert.Equal(1, viewModel.RecordCount);
        Assert.Single(_tray.Bubbles);
    }

    [Fact]
    public void NotificationsBeforeThePageOpensAreShownOnTheFirstRefresh()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Warning);

        Assert.Empty(viewModel.Records);

        Blocking.Wait(viewModel.RefreshCommand.ExecuteAsync(null));

        Assert.Single(viewModel.Records);
    }

    [Fact]
    public void ClearingHistoryEmptiesTheListShownOnThePage()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Information);
        viewModel.ClearHistoryCommand.Execute(null);

        Assert.Empty(viewModel.Records);
        Assert.Equal(0, viewModel.RecordCount);
        Assert.Equal(NotificationsText.StatusHistoryCleared, viewModel.Status);
    }

    [Fact]
    public void ClickCallbackIsHandedToTheLibrary()
    {
        CreateViewModel();

        bool clicked = false;

        _service!.Show(NotificationLevel.Information, "标题", "正文", () => clicked = true);

        NotificationRequest request = Assert.Single(_notifications.Requests);

        Assert.NotNull(request.OnClick);
        request.OnClick!();

        Assert.True(clicked);
    }

    [Fact]
    public void NotificationsWithoutACallbackCarryNone()
    {
        CreateViewModel();

        _service!.Show(NotificationLevel.Information, "标题", "正文");

        Assert.Null(Assert.Single(_notifications.Requests).OnClick);
    }

    [Fact]
    public void LevelsBelowTheFloorAreRecordedButNotShown()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.MinimumLevel = NotificationLevel.Warning;
        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Empty(_notifications.Requests);
        Assert.Single(History().Records);

        viewModel.TestCommand.Execute(NotificationLevel.Error);

        Assert.Single(_notifications.Requests);
        Assert.Equal(2, History().Records.Count);
    }

    [Fact]
    public void QuietHoursSilenceTheScreenButKeepTheRecord()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.QuietHours = true;
        _clock.SetTimeOfDay(23, 30);

        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Empty(_notifications.Requests);
        Assert.Single(History().Records);

        _clock.SetTimeOfDay(12, 0);
        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Single(_notifications.Requests);
    }

    [Fact]
    public void QuietHoursSpanMidnight()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.QuietHours = true;
        _clock.SetTimeOfDay(6, 0);

        viewModel.TestCommand.Execute(NotificationLevel.Warning);

        Assert.Empty(_notifications.Requests);
    }

    [Fact]
    public void IdenticalNotificationWhileTheFirstIsStillOnScreenIsSkipped()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.TestCommand.Execute(NotificationLevel.Information);
        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Single(_notifications.Requests);

        _clock.Advance(TimeSpan.FromSeconds(NotificationOptions.DefaultDurationSeconds + 1));
        viewModel.TestCommand.Execute(NotificationLevel.Information);

        Assert.Equal(2, _notifications.Requests.Count);
    }

    [Fact]
    public void RepeatedNotificationsAreGroupedByTitleForTheLibrary()
    {
        CreateViewModel();

        _service!.Show(NotificationLevel.Information, "同一件事", "第一次");

        Assert.Equal("同一件事", Assert.Single(_notifications.Requests).GroupKey);
    }

    [Fact]
    public void SoundChoiceReachesTheTrayBubble()
    {
        _tray.IsWindowInForeground = false;

        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.Sound = false;
        viewModel.TestCommand.Execute(NotificationLevel.Error);

        Assert.False(Assert.Single(_tray.Sounds));
    }

    [Fact]
    public void BrokenQuietHoursBlockSavingUntilFixed()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.QuietHours = true;
        viewModel.QuietFrom = "晚上十点";

        Assert.NotNull(viewModel.Validation);
        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.QuietFrom = "22:00";
        viewModel.QuietTo = "22:00";

        Assert.Equal(NotificationsText.ValidationQuietSame, viewModel.Validation);

        viewModel.QuietTo = "07:00";

        Assert.Null(viewModel.Validation);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task NewOptionsRoundTripThroughTheFile()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.MinimumLevel = NotificationLevel.Warning;
        viewModel.Sound = false;
        viewModel.QuietHours = true;
        viewModel.QuietFrom = "23:15";
        viewModel.QuietTo = "06:45";

        await viewModel.SaveCommand.ExecuteAsync(null);

        NotificationOptions reloaded = NewStore().Current;

        Assert.Equal(NotificationLevel.Warning, reloaded.MinimumLevel);
        Assert.False(reloaded.Sound);
        Assert.True(reloaded.QuietHours);
        Assert.Equal("23:15", reloaded.QuietFrom);
        Assert.Equal("06:45", reloaded.QuietTo);
        Assert.Contains("Warning", File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public void ResetAlsoRestoresTheNewOptions()
    {
        NotificationsViewModel viewModel = CreateViewModel();

        viewModel.MinimumLevel = NotificationLevel.Error;
        viewModel.Sound = false;
        viewModel.QuietHours = true;
        viewModel.QuietFrom = "01:00";
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(NotificationOptions.DefaultMinimumLevel, viewModel.MinimumLevel);
        Assert.True(viewModel.Sound);
        Assert.False(viewModel.QuietHours);
        Assert.Equal(NotificationOptions.DefaultQuietFrom, viewModel.QuietFrom);
    }

    [Fact]
    public void ConstructorDoesNoDiskWorkForTheHistory()
    {
        CountingJsonStore json = new();
        NotificationHistory history = new(new StoragePathHelper(_root, true), json, NullLogger<NotificationHistory>.Instance);

        NotificationService service = new(_notifications, _configuration, _store, history, _tray, _clock);
        NotificationsViewModel viewModel = new(_store, history, service, _shell);

        Assert.Empty(json.Reads);
        Assert.Empty(viewModel.Records);
    }

    [Fact]
    public void HistoryIsLoadedByAnAsyncCommandInsteadOfTheConstructor()
    {
        CountingJsonStore json = new();
        NotificationHistory history = new(new StoragePathHelper(_root, true), json, NullLogger<NotificationHistory>.Instance);

        NotificationService service = new(_notifications, _configuration, _store, history, _tray, _clock);
        NotificationsViewModel viewModel = new(_store, history, service, _shell);

        history.Add(NotificationLevel.Information, "标题", "正文");

        Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.RefreshCommand);
        Assert.Empty(json.Reads);

        Blocking.Wait(viewModel.RefreshCommand.ExecuteAsync(null));

        Assert.Single(viewModel.Records);
        Assert.Single(json.Reads);
    }

    [Fact]
    public async Task ANotificationRaisedOnABackgroundThreadIsShownOnTheInterfaceThread()
    {
        ThreadRecordingTray tray = new();
        int home = 0;

        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            home = Environment.CurrentManagedThreadId;

            NotificationService service = new(_notifications, _configuration, _store, History(), tray, _clock);

            await Task.Run(() => service.Show(NotificationLevel.Error, "首选模型失效", "这一档只配了首选"));

            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ContextIdle);
        });

        Assert.Equal([home], tray.Readers);
        Assert.Single(_notifications.Requests);
    }

    private sealed class ThreadRecordingTray : global::TY.Framework.Common.Contracts.ITray
    {
        public List<int> Readers { get; } = [];

        public bool IsWindowInForeground
        {
            get
            {
                Readers.Add(Environment.CurrentManagedThreadId);

                return true;
            }
        }

        public bool ShowBubble(NotificationLevel level, string title, string message, bool sound)
        {
            return false;
        }
    }

    private NotificationHistory History()
    {
        return _history ??= new NotificationHistory(
            new StoragePathHelper(_root, true),
            new JsonStore(),
            NullLogger<NotificationHistory>.Instance);
    }

    private NotificationsViewModel CreateViewModel()
    {
        if (_service is null)
        {
            _service = new NotificationService(_notifications, _configuration, _store, History(), _tray, _clock);
            _service.ApplyStored();
        }

        return new NotificationsViewModel(_store, History(), _service, _shell);
    }
}
