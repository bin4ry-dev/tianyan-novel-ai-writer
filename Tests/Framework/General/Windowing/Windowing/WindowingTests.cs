using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.General.Windowing;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Shell;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI.Dialogs;
using Xunit;

namespace TY.Tests.Framework.General.Windowing;

public class WindowingOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly WindowingOptionsStore _store;

    public WindowingOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = NewStore();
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
        WindowingOptions options = _store.Current;

        Assert.Equal(WindowingOptions.DefaultStartupState, options.StartupState);
        Assert.Equal(WindowingOptions.DefaultCloseAction, options.CloseAction);
        Assert.False(options.HideOnMinimize);
        Assert.True(options.ShowTrayIcon);
        Assert.True(options.RememberPlacement);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(
            _root,
            "Framework",
            "General",
            "Windowing",
            "Settings",
            WindowingOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Fact]
    public void OptionsFileIsNotTheOneTheNotificationBusinessKeeps()
    {
        Assert.Equal(@"General\Windowing", WindowingOptionsStore.FeaturePath);
        Assert.DoesNotContain("Notifications", _store.FilePath);
    }

    [Fact]
    public async Task SavedOptionsRoundTrip()
    {
        await _store.SaveAsync(new WindowingOptions
        {
            StartupState = StartupWindowState.Maximized,
            CloseAction = WindowCloseAction.HideToTray,
            HideOnMinimize = true,
            ShowTrayIcon = false,
            RememberPlacement = false
        });

        WindowingOptions reloaded = NewStore().Current;

        Assert.Equal(StartupWindowState.Maximized, reloaded.StartupState);
        Assert.Equal(WindowCloseAction.HideToTray, reloaded.CloseAction);
        Assert.True(reloaded.HideOnMinimize);
        Assert.False(reloaded.ShowTrayIcon);
        Assert.False(reloaded.RememberPlacement);
    }

    [Fact]
    public async Task ChoicesAreStoredByNameSoTheFileStaysReadable()
    {
        await _store.SaveAsync(new WindowingOptions
        {
            StartupState = StartupWindowState.Minimized,
            CloseAction = WindowCloseAction.HideToTray
        });

        string text = File.ReadAllText(_store.FilePath);

        Assert.Contains("Minimized", text);
        Assert.Contains("HideToTray", text);
    }

    [Fact]
    public async Task CorruptedOptionsFileFallsBackToDefaults()
    {
        await _store.SaveAsync(new WindowingOptions { StartupState = StartupWindowState.Maximized });

        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(WindowingOptions.DefaultStartupState, NewStore().Current.StartupState);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        WindowingOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new WindowingOptions { HideOnMinimize = true }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
        Assert.True(store.Current.HideOnMinimize);
    }

    private WindowingOptionsStore NewStore()
    {
        return new WindowingOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}

public class WindowCloseGuardTests
{
    private readonly RecordingTray _tray = new();

    private readonly BusyRegistry _busy = new();

    private readonly RecordingConfirm _confirm = new();

    [Fact]
    public void HidingToTrayNeedsNoConfirmationBecauseNothingIsLost()
    {
        _tray.HidesOnClose = true;

        Assert.True(Create().AllowsClose());
        Assert.Empty(_confirm.Asked);
    }

    [Fact]
    public void QuittingAsksFirstAndCarriesTheExitWording()
    {
        Assert.True(Create().AllowsClose());

        ConfirmRequest request = Assert.Single(_confirm.Asked);

        Assert.Equal(WindowingText.ExitTitle, request.Title);
        Assert.Equal(WindowingText.ExitMessage, request.Message);
        Assert.Equal(WindowingText.ExitConfirm, request.ConfirmText);
    }

    [Fact]
    public void SayingNoKeepsTheWindowOpen()
    {
        _confirm.Answer = false;

        Assert.False(Create().AllowsClose());
        Assert.Single(_confirm.Asked);
    }

    [Fact]
    public void SomethingStillRunningGetsNamedInTheExitQuestion()
    {
        using IDisposable ticket = _busy.Enter("对话-1");

        Assert.True(Create().AllowsClose());

        ConfirmRequest request = Assert.Single(_confirm.Asked);

        Assert.Equal(WindowingText.ExitBusyMessage("对话-1"), request.Message);
        Assert.NotEqual(WindowingText.ExitMessage, request.Message);
    }

    [Fact]
    public void OnceTheBusyWorkIsDoneTheQuestionGoesBackToThePlainOne()
    {
        _busy.Enter("对话-1").Dispose();

        Assert.True(Create().AllowsClose());
        Assert.Equal(WindowingText.ExitMessage, Assert.Single(_confirm.Asked).Message);
    }

    private WindowCloseGuard Create()
    {
        return new WindowCloseGuard(_tray, _busy, _confirm);
    }
}

public class WindowingBehaviorTests
{
    [Fact]
    public void EveryStartupStateIsSelectableInTheUI()
    {
        StartupWindowState[] offered = StartupStates.Choices
            .Select(choice => choice.Value)
            .OrderBy(state => state)
            .ToArray();

        StartupWindowState[] all = Enum.GetValues<StartupWindowState>()
            .OrderBy(state => state)
            .ToArray();

        Assert.Equal(all, offered);
    }

    [Fact]
    public void EveryCloseActionIsSelectableInTheUI()
    {
        WindowCloseAction[] offered = WindowCloseActions.Choices
            .Select(choice => choice.Value)
            .OrderBy(action => action)
            .ToArray();

        WindowCloseAction[] all = Enum.GetValues<WindowCloseAction>()
            .OrderBy(action => action)
            .ToArray();

        Assert.Equal(all, offered);
    }

    [Fact]
    public void EveryRowCarriesADisplayName()
    {
        Assert.All(StartupStates.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
        Assert.All(WindowCloseActions.Table, row => Assert.False(string.IsNullOrWhiteSpace(row.Name)));
    }

    [Fact]
    public void RememberingFollowsWhatTheShellStored()
    {
        Assert.Equal(WindowState.Maximized, StartupStates.Resolve(StartupWindowState.Remember, true));
        Assert.Equal(WindowState.Normal, StartupStates.Resolve(StartupWindowState.Remember, false));
    }

    [Fact]
    public void ExplicitStatesIgnoreWhatTheShellStored()
    {
        Assert.Equal(WindowState.Normal, StartupStates.Resolve(StartupWindowState.Normal, true));
        Assert.Equal(WindowState.Maximized, StartupStates.Resolve(StartupWindowState.Maximized, false));
        Assert.Equal(WindowState.Minimized, StartupStates.Resolve(StartupWindowState.Minimized, true));
    }

    [Fact]
    public void HandEditedValuesFallBackToTheDefaultsInsteadOfAnEmptyDropDown()
    {
        WindowingOptions normalized = new WindowingOptions
        {
            StartupState = (StartupWindowState)42,
            CloseAction = (WindowCloseAction)9
        }.Normalized();

        Assert.Equal(WindowingOptions.DefaultStartupState, normalized.StartupState);
        Assert.Equal(WindowingOptions.DefaultCloseAction, normalized.CloseAction);
        Assert.Equal(WindowState.Maximized, StartupStates.Resolve((StartupWindowState)42, true));
    }

    [Fact]
    public void OnlyHidingToTrayTakesTheWindowOffTheTaskbar()
    {
        Assert.False(WindowCloseActions.HidesToTray(WindowCloseAction.Exit));
        Assert.True(WindowCloseActions.HidesToTray(WindowCloseAction.HideToTray));
    }
}

public class WindowingStartupEntryTests
{
    [Fact]
    public void StartupEntryPointsAtTheRunningExecutableInQuotes()
    {
        Assert.Equal(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", RegistryStartupEntry.RunKeyPath);
        Assert.Equal("天衍", RegistryStartupEntry.ValueName);
        Assert.Equal("\"" + Environment.ProcessPath + "\"", RegistryStartupEntry.Command);
    }

    [Fact]
    public void OneReadAnswersAllThreeQuestionsAndChangesNothing()
    {
        RegistryStartupEntry entry = new(NullLogger<RegistryStartupEntry>.Instance);

        StartupEntryState first = entry.Read();
        StartupEntryState second = entry.Read();

        Assert.True(first.CanChange);
        Assert.Equal(first.IsEnabled, second.IsEnabled);
        Assert.Equal(first.IsCurrent, second.IsCurrent);
    }
}

public class WindowingServiceTests : IDisposable
{
    private readonly string _root;

    private readonly WindowingOptionsStore _store;

    private readonly RecordingTray _tray = new();

    private readonly RecordingStartupEntry _startup = new();

    public WindowingServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = NewStore();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void ClosingQuitsTheProgramUntilTheUserSaysOtherwise()
    {
        Create().ApplyStored();

        Assert.False(_tray.HidesOnClose);
        Assert.False(_tray.HidesOnMinimize);
    }

    [Fact]
    public async Task StoredChoicesReachTheTrayOnStartupWithoutOpeningThePage()
    {
        await _store.SaveAsync(new WindowingOptions
        {
            CloseAction = WindowCloseAction.HideToTray,
            HideOnMinimize = true
        });

        WindowingService service = new(NewStore(), _startup, _tray, NullLogger<WindowingService>.Instance);

        Assert.False(_tray.HidesOnClose);

        service.ApplyStored();

        Assert.True(_tray.HidesOnClose);
        Assert.True(_tray.HidesOnMinimize);
    }

    [Fact]
    public async Task SavingPersistsAndPushesToTheTrayInOneGo()
    {
        await Create().SaveAsync(new WindowingOptions { CloseAction = WindowCloseAction.HideToTray });

        Assert.True(_tray.HidesOnClose);
        Assert.Equal(WindowCloseAction.HideToTray, NewStore().Current.CloseAction);
    }

    [Fact]
    public async Task StartupWindowStateComesFromTheStoredChoice()
    {
        await _store.SaveAsync(new WindowingOptions { StartupState = StartupWindowState.Minimized });

        WindowingService service = new(NewStore(), _startup, _tray, NullLogger<WindowingService>.Instance);

        Assert.Equal(WindowState.Minimized, service.ResolveStartupState(true));
        Assert.Equal(WindowState.Minimized, service.ResolveStartupState(false));
    }

    [Fact]
    public void StaleStartupCommandIsRewrittenOnStartup()
    {
        _startup.IsEnabled = true;
        _startup.IsCurrent = false;

        Create().ApplyStored();

        Assert.True(Assert.Single(_startup.Requested));
        Assert.True(_startup.IsCurrent);
    }

    [Fact]
    public void UpToDateStartupCommandIsLeftAlone()
    {
        _startup.IsEnabled = true;
        _startup.IsCurrent = true;

        Create().ApplyStored();

        Assert.Empty(_startup.Requested);
    }

    [Fact]
    public void StartupEntryRemovedElsewhereIsNotSilentlyRecreated()
    {
        _startup.IsEnabled = false;
        _startup.IsCurrent = false;

        Create().ApplyStored();

        Assert.Empty(_startup.Requested);
        Assert.False(Create().ReadStartup().IsEnabled);
    }

    [Fact]
    public void RepairingTheStartupEntryOpensTheRegistryOnlyOnce()
    {
        _startup.IsEnabled = true;
        _startup.IsCurrent = true;

        Create().ApplyStored();

        Assert.Equal(1, _startup.Reads);
    }

    [Fact]
    public async Task HidingTheTrayIconAlsoStopsHidingTheWindowToIt()
    {
        await _store.SaveAsync(new WindowingOptions
        {
            CloseAction = WindowCloseAction.HideToTray,
            HideOnMinimize = true,
            ShowTrayIcon = false
        });

        new WindowingService(NewStore(), _startup, _tray, NullLogger<WindowingService>.Instance).ApplyStored();

        Assert.False(_tray.IsVisible);
        Assert.False(_tray.HidesOnClose);
        Assert.False(_tray.HidesOnMinimize);
    }

    [Fact]
    public async Task ShowingTheTrayIconAgainRestoresTheStoredHiding()
    {
        await _store.SaveAsync(new WindowingOptions
        {
            CloseAction = WindowCloseAction.HideToTray,
            HideOnMinimize = true,
            ShowTrayIcon = true
        });

        new WindowingService(NewStore(), _startup, _tray, NullLogger<WindowingService>.Instance).ApplyStored();

        Assert.True(_tray.IsVisible);
        Assert.True(_tray.HidesOnClose);
        Assert.True(_tray.HidesOnMinimize);
    }

    [Fact]
    public async Task ForgettingThePlacementIsAskedByTheServiceNotGuessedByTheWindow()
    {
        Assert.True(Create().RemembersPlacement);

        await _store.SaveAsync(new WindowingOptions { RememberPlacement = false });

        Assert.False(new WindowingService(NewStore(), _startup, _tray, NullLogger<WindowingService>.Instance).RemembersPlacement);
    }

    private WindowingService Create()
    {
        return new WindowingService(_store, _startup, _tray, NullLogger<WindowingService>.Instance);
    }

    private WindowingOptionsStore NewStore()
    {
        return new WindowingOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}

public class WindowingViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly WindowingOptionsStore _store;

    private readonly RecordingTray _tray = new();

    private readonly RecordingStartupEntry _startup = new();

    private readonly RecordingStorageShell _shell = new();

    private readonly RecordingNotifier _notifier = new();

    private WindowingService? _service;

    public WindowingViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = NewStore();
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
        WindowingViewModel viewModel = CreateViewModel();

        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.StartupState = StartupWindowState.Maximized;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
    }

    [Fact]
    public async Task SavingPersistsAppliesAndTellsTheUser()
    {
        WindowingViewModel viewModel = CreateViewModel();

        viewModel.StartupState = StartupWindowState.Maximized;
        viewModel.CloseAction = WindowCloseAction.HideToTray;

        await viewModel.SaveCommand.ExecuteAsync(null);

        WindowingOptions reloaded = NewStore().Current;

        Assert.Equal(StartupWindowState.Maximized, reloaded.StartupState);
        Assert.Equal(WindowCloseAction.HideToTray, reloaded.CloseAction);
        Assert.True(_tray.HidesOnClose);
        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(NotificationLevel.Success, Assert.Single(_notifier.Shown).Level);
    }

    [Fact]
    public void ResetRestoresDefaultsWithoutSaving()
    {
        WindowingViewModel viewModel = CreateViewModel();

        viewModel.StartupState = StartupWindowState.Minimized;
        viewModel.HideOnMinimize = true;
        viewModel.RememberPlacement = false;
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(WindowingOptions.DefaultStartupState, viewModel.StartupState);
        Assert.False(viewModel.HideOnMinimize);
        Assert.True(viewModel.RememberPlacement);
        Assert.Equal(FormText.StatusReset, viewModel.Status);
        Assert.Equal(WindowingOptions.DefaultStartupState, NewStore().Current.StartupState);
    }

    [Fact]
    public async Task LaunchAtLoginIsReadWhenThePageOpensNotInTheConstructor()
    {
        _startup.IsEnabled = true;

        WindowingViewModel viewModel = CreateViewModel();

        Assert.False(viewModel.LaunchAtLogin);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.True(viewModel.LaunchAtLogin);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Empty(_startup.Requested);
    }

    [Fact]
    public async Task ComingBackToThePageKeepsAnUnsavedLaunchAtLoginChoice()
    {
        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.LaunchAtLogin = true;

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.True(viewModel.LaunchAtLogin);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
        Assert.Empty(_startup.Requested);
    }

    [Fact]
    public async Task ComingBackShowsTheStartupEntryAsItIsWhenItWasNotTouchedHere()
    {
        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.HideOnMinimize = true;
        _startup.IsEnabled = true;

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.True(viewModel.LaunchAtLogin);
        Assert.True(viewModel.HideOnMinimize);
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
    }

    [Fact]
    public async Task TurningOnLaunchAtLoginWritesTheStartupEntry()
    {
        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.LaunchAtLogin = true;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(_startup.Requested));
        Assert.True(_startup.IsEnabled);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public async Task FailedStartupWriteKeepsTheFileSavedAndSaysWhatHappened()
    {
        _startup.Fails = true;

        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        viewModel.LaunchAtLogin = true;
        viewModel.HideOnMinimize = true;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.LaunchAtLogin);
        Assert.Equal(WindowingText.StatusStartupFailed, viewModel.Status);
        Assert.True(NewStore().Current.HideOnMinimize);
        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public async Task UnavailableStartupEntryIsExplainedInsteadOfFailingSilently()
    {
        _startup.CanChange = false;

        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.False(viewModel.CanChangeLaunchAtLogin);
        Assert.Equal(WindowingText.StatusStartupUnavailable, viewModel.LaunchAtLoginHint);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        WindowingViewModel viewModel = CreateViewModel();

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_store.DirectoryPath, Assert.Single(_shell.Opened));
        Assert.Equal(_store.FilePath, viewModel.OptionsFilePath);
    }

    private WindowingViewModel CreateViewModel()
    {
        _service ??= new WindowingService(_store, _startup, _tray, NullLogger<WindowingService>.Instance);

        return new WindowingViewModel(_service, _store, _shell, _notifier);
    }

    private WindowingOptionsStore NewStore()
    {
        return new WindowingOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }
}
