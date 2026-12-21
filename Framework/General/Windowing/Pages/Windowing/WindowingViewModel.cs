using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Windowing;

public partial class WindowingViewModel : ObservableObject
{
    private readonly WindowingService _service;

    private readonly WindowingOptionsStore _store;

    private readonly IStorageShell _shell;

    private readonly INotifier _notifier;

    private WindowingOptions _saved;

    private bool _savedLaunchAtLogin;

    public WindowingViewModel(
        WindowingService service,
        WindowingOptionsStore store,
        IStorageShell shell,
        INotifier notifier)
    {
        _service = service;
        _store = store;
        _shell = shell;
        _notifier = notifier;
        _saved = service.Stored;

        _startupState = _saved.StartupState;
        _closeAction = _saved.CloseAction;
        _hideOnMinimize = _saved.HideOnMinimize;
        _showTrayIcon = _saved.ShowTrayIcon;
        _rememberPlacement = _saved.RememberPlacement;
    }

    public IReadOnlyList<Choice<StartupWindowState>> AvailableStartupStates => StartupStates.Choices;

    public IReadOnlyList<Choice<WindowCloseAction>> AvailableCloseActions => WindowCloseActions.Choices;

    public string OptionsFilePath => _store.FilePath;

    public string LaunchAtLoginHint => CanChangeLaunchAtLogin
        ? WindowingText.HintLaunchAtLogin
        : WindowingText.StatusStartupUnavailable;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LaunchAtLoginHint))]
    private bool _canChangeLaunchAtLogin = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _launchAtLogin;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private StartupWindowState _startupState;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private WindowCloseAction _closeAction;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _hideOnMinimize;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _showTrayIcon;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _rememberPlacement;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Refresh()
    {
        StartupEntryState startup = await Task.Run(_service.ReadStartup);
        bool edited = LaunchAtLogin != _savedLaunchAtLogin;

        CanChangeLaunchAtLogin = startup.CanChange;
        _savedLaunchAtLogin = startup.IsEnabled;

        if (edited)
        {
            SaveCommand.NotifyCanExecuteChanged();

            MarkPending();

            return;
        }

        LaunchAtLogin = startup.IsEnabled;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        await _service.SaveAsync(Compose());

        _saved = _service.Stored;

        bool written = LaunchAtLogin == _savedLaunchAtLogin
            || await Task.Run(() => _service.TrySetLaunchAtLogin(LaunchAtLogin));

        if (written)
        {
            _savedLaunchAtLogin = LaunchAtLogin;
        }
        else
        {
            LaunchAtLogin = _savedLaunchAtLogin;
        }

        SaveCommand.NotifyCanExecuteChanged();

        Status = written ? FormText.StatusSaved : WindowingText.StatusStartupFailed;

        if (!written)
        {
            return;
        }

        _notifier.Show(
            NotificationLevel.Success,
            WindowingText.NotifySavedTitle,
            WindowingText.NotifySavedMessage(
                StartupStates.Describe(_saved.StartupState),
                WindowCloseActions.Describe(_saved.CloseAction)));
    }

    private bool CanSave()
    {
        return StartupState != _saved.StartupState
            || CloseAction != _saved.CloseAction
            || HideOnMinimize != _saved.HideOnMinimize
            || ShowTrayIcon != _saved.ShowTrayIcon
            || RememberPlacement != _saved.RememberPlacement
            || LaunchAtLogin != _savedLaunchAtLogin;
    }

    [RelayCommand]
    private void Reset()
    {
        StartupState = WindowingOptions.DefaultStartupState;
        CloseAction = WindowingOptions.DefaultCloseAction;
        HideOnMinimize = false;
        ShowTrayIcon = true;
        RememberPlacement = true;
        LaunchAtLogin = false;

        Status = FormText.StatusReset;
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    partial void OnLaunchAtLoginChanged(bool value)
    {
        MarkPending();
    }

    partial void OnStartupStateChanged(StartupWindowState value)
    {
        MarkPending();
    }

    partial void OnCloseActionChanged(WindowCloseAction value)
    {
        MarkPending();
    }

    partial void OnHideOnMinimizeChanged(bool value)
    {
        MarkPending();
    }

    partial void OnShowTrayIconChanged(bool value)
    {
        MarkPending();
    }

    partial void OnRememberPlacementChanged(bool value)
    {
        MarkPending();
    }

    private void MarkPending()
    {
        Status = CanSave() ? FormText.StatusUnsaved : string.Empty;
    }

    private WindowingOptions Compose()
    {
        return new WindowingOptions
        {
            StartupState = StartupState,
            CloseAction = CloseAction,
            HideOnMinimize = HideOnMinimize,
            ShowTrayIcon = ShowTrayIcon,
            RememberPlacement = RememberPlacement
        };
    }
}
