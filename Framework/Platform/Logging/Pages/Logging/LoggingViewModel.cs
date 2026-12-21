using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog.Core;
using Serilog.Events;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.Platform.Logging;

public partial class LoggingViewModel : ObservableObject
{
    public const int PreviewLineCount = 30;

    public static string PendingSummary => LoggingText.PendingSummary;

    private readonly LogOptionsStore _store;

    private readonly ILogFiles _files;

    private readonly ICrashReports _crashes;

    private readonly LoggingLevelSwitch _levelSwitch;

    private readonly IStorageShell _shell;

    private readonly IClipboard _clipboard;

    private readonly INotifier _notifier;

    private LogOptions _saved;

    public LoggingViewModel(
        LogOptionsStore store,
        ILogFiles files,
        ICrashReports crashes,
        LoggingLevelSwitch levelSwitch,
        IStorageShell shell,
        IClipboard clipboard,
        INotifier notifier)
    {
        _store = store;
        _files = files;
        _crashes = crashes;
        _levelSwitch = levelSwitch;
        _shell = shell;
        _clipboard = clipboard;
        _notifier = notifier;

        LogOptions options = store.Current;

        _saved = options;
        _level = options.Level;
        _retainedDays = options.RetainedDays;
        _fileSizeLimitMegabytes = options.FileSizeLimitMegabytes;
        _totalSizeLimitMegabytes = options.TotalSizeLimitMegabytes;
        _crashPrompt = options.CrashPrompt;
        _moduleLevels = options.ModuleLevels.ToList();
        _newModuleLevel = LogOptions.DefaultLevel;

        _fileSummary = PendingSummary;
        _fileCount = 0;
        _preview = string.Empty;
        _crashSummary = LoggingText.CrashPending;
        _crashReports = [];
    }

    public IReadOnlyList<Choice<string>> AvailableLevels { get; } = LogOptions.Levels;

    public string LogDirectory => _files.Root;

    public string CrashDirectory => _crashes.Root;

    public string OptionsFilePath => _store.FilePath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _level;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private int _retainedDays;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private int _fileSizeLimitMegabytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private int _totalSizeLimitMegabytes;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private IReadOnlyList<ModuleLevel> _moduleLevels;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _crashPrompt;

    [ObservableProperty]
    private IReadOnlyList<CrashReport> _crashReports;

    [ObservableProperty]
    private string _crashSummary;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CopyLatestCrashCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearCrashesCommand))]
    private int _crashCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddModuleCommand))]
    private string _newModulePrefix = string.Empty;

    [ObservableProperty]
    private string _newModuleLevel;

    [ObservableProperty]
    private string _fileSummary;

    [ObservableProperty]
    private int _fileCount;

    [ObservableProperty]
    private string _preview;

    [ObservableProperty]
    private bool _verboseTemporary;

    [ObservableProperty]
    private string _status = string.Empty;

    public string? Validation
    {
        get
        {
            if (RetainedDays is < 1 or > LogLimits.MaximumRetainedDays)
            {
                return LoggingText.ValidationRetainedDays;
            }

            if (FileSizeLimitMegabytes is < 1 or > LogLimits.MaximumFileMegabytes)
            {
                return LoggingText.ValidationFileLimit;
            }

            return TotalSizeLimitMegabytes < FileSizeLimitMegabytes || TotalSizeLimitMegabytes > LogLimits.MaximumTotalMegabytes
                ? LoggingText.ValidationTotalLimit
                : null;
        }
    }

    partial void OnLevelChanged(string value)
    {
        if (!AvailableLevels.Any(choice => choice.Value == value))
        {
            return;
        }

        VerboseTemporary = false;
        _levelSwitch.MinimumLevel = LogBootstrapper.ResolveLevel(value);
        Status = LoggingText.StatusLevelApplied;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        LogOptions options = new()
        {
            Level = Level,
            RetainedDays = RetainedDays,
            FileSizeLimitMegabytes = FileSizeLimitMegabytes,
            TotalSizeLimitMegabytes = TotalSizeLimitMegabytes,
            CrashPrompt = CrashPrompt,
            ModuleLevels = ModuleLevels.ToList()
        };

        await _store.SaveAsync(options);

        _saved = options;
        SaveCommand.NotifyCanExecuteChanged();

        Status = LoggingText.StatusSaved;
        _notifier.Show(NotificationLevel.Success, LoggingText.NotifySavedTitle, LoggingText.NotifySavedMessage);
    }

    private bool CanSave()
    {
        if (Validation is not null || !AvailableLevels.Any(choice => choice.Value == Level))
        {
            return false;
        }

        return Level != _saved.Level
            || RetainedDays != _saved.RetainedDays
            || FileSizeLimitMegabytes != _saved.FileSizeLimitMegabytes
            || TotalSizeLimitMegabytes != _saved.TotalSizeLimitMegabytes
            || CrashPrompt != _saved.CrashPrompt
            || !ModuleLevels.SequenceEqual(_saved.ModuleLevels, ModuleLevelComparer.Instance);
    }

    [RelayCommand]
    private void Reset()
    {
        Level = LogOptions.DefaultLevel;
        RetainedDays = LogOptions.DefaultRetainedDays;
        FileSizeLimitMegabytes = LogOptions.DefaultFileSizeLimitMegabytes;
        TotalSizeLimitMegabytes = LogOptions.DefaultTotalSizeLimitMegabytes;
        CrashPrompt = LogOptions.DefaultCrashPrompt;
        ModuleLevels = new List<ModuleLevel>();
        Status = FormText.StatusReset;
    }

    [RelayCommand]
    private void ToggleVerbose()
    {
        VerboseTemporary = !VerboseTemporary;

        _levelSwitch.MinimumLevel = VerboseTemporary
            ? LogEventLevel.Verbose
            : LogBootstrapper.ResolveLevel(Level);

        Status = VerboseTemporary
            ? LoggingText.StatusVerboseOn
            : LoggingText.StatusVerboseOff;
    }

    [RelayCommand(CanExecute = nameof(CanAddModule))]
    private void AddModule()
    {
        ModuleLevels =
        [
            .. ModuleLevels.Where(item => item.Prefix != NewModulePrefix.Trim()),
            new ModuleLevel { Prefix = NewModulePrefix.Trim(), Level = NewModuleLevel }
        ];

        NewModulePrefix = string.Empty;
        Status = LoggingText.StatusModuleAdded;
    }

    private bool CanAddModule()
    {
        return !string.IsNullOrWhiteSpace(NewModulePrefix);
    }

    [RelayCommand]
    private void RemoveModule(ModuleLevel module)
    {
        ModuleLevels = ModuleLevels.Where(item => item.Prefix != module.Prefix).ToList();
        Status = LoggingText.StatusModuleRemoved;
    }

    [RelayCommand]
    private async Task Refresh(CancellationToken token)
    {
        await RefreshFilesAsync(token);
        await RefreshCrashesAsync(token);

        Status = LoggingText.StatusRefreshed;
    }

    [RelayCommand]
    private async Task OpenDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_files.Root))
        {
            Status = LoggingText.StatusOpenDirectoryFailed;
        }
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    [RelayCommand]
    private async Task OpenCrashDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_crashes.Root))
        {
            Status = LoggingText.StatusOpenCrashDirectoryFailed;
        }
    }

    [RelayCommand(CanExecute = nameof(HasCrashes))]
    private async Task CopyLatestCrash()
    {
        CrashReport latest = CrashReports[0];
        string text = await Task.Run(() => _crashes.ReadText(latest.Path));

        Status = text.Length > 0 && await _clipboard.TrySetTextAsync(text)
            ? LoggingText.StatusCrashCopied
            : LoggingText.StatusCrashCopyFailed;
    }

    [RelayCommand(CanExecute = nameof(HasCrashes))]
    private async Task ClearCrashes(CancellationToken token)
    {
        int deleted = await Task.Run(() => _crashes.DeleteAll(token), token);

        await RefreshCrashesAsync(token);

        Status = LoggingText.StatusCrashesCleared(deleted);
    }

    private bool HasCrashes()
    {
        return CrashCount > 0;
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ClearFiles(CancellationToken token)
    {
        try
        {
            int deleted = await Task.Run(() => _files.DeleteAll(token), token);

            await RefreshFilesAsync(token);

            Status = deleted == 0
                ? LoggingText.StatusNothingCleared
                : LoggingText.StatusCleared(deleted);

            _notifier.Show(
                deleted == 0 ? NotificationLevel.Information : NotificationLevel.Success,
                LoggingText.NotifyClearedTitle,
                deleted == 0 ? LoggingText.NotifyNothingCleared : LoggingText.NotifyClearedMessage(deleted),
                () => OpenDirectoryCommand.Execute(null));
        }
        catch (OperationCanceledException)
        {
            Status = LoggingText.StatusClearCanceled;
            _notifier.Show(NotificationLevel.Warning, LoggingText.NotifyCanceledTitle, LoggingText.NotifyCanceledMessage);
        }
    }

    private async Task RefreshFilesAsync(CancellationToken token)
    {
        (LogFileSummary Summary, string Preview) snapshot = await Task.Run(
            () => (_files.Summarize(token), _files.ReadTail(PreviewLineCount, token)),
            token);

        FileSummary = snapshot.Summary.Describe();
        FileCount = snapshot.Summary.Count;
        Preview = snapshot.Preview;
    }

    private async Task RefreshCrashesAsync(CancellationToken token)
    {
        IReadOnlyList<CrashReport> reports = await Task.Run(() => _crashes.List(token), token);

        CrashReports = reports;
        CrashCount = reports.Count;
        CrashSummary = reports.Count == 0 ? LoggingText.NoCrashes : LoggingText.CrashSummary(reports.Count);
    }
}

public sealed class ModuleLevelComparer : IEqualityComparer<ModuleLevel>
{
    public static ModuleLevelComparer Instance { get; } = new();

    public bool Equals(ModuleLevel? left, ModuleLevel? right)
    {
        return left?.Prefix == right?.Prefix && left?.Level == right?.Level;
    }

    public int GetHashCode(ModuleLevel value)
    {
        return HashCode.Combine(value.Prefix, value.Level);
    }
}
