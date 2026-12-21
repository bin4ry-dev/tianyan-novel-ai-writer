using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Notifications;

public partial class NotificationsViewModel : ObservableObject
{
    private readonly NotificationOptionsStore _store;

    private readonly NotificationHistory _history;

    private readonly NotificationService _notifier;

    private readonly IStorageShell _shell;

    private NotificationOptions _saved;

    public NotificationsViewModel(
        NotificationOptionsStore store,
        NotificationHistory history,
        NotificationService notifier,
        IStorageShell shell)
    {
        _store = store;
        _history = history;
        _notifier = notifier;
        _shell = shell;

        NotificationOptions options = store.Current;

        _saved = options;
        _enabled = options.Enabled;
        _keepVisibleOnHover = options.KeepVisibleOnHover;
        _sound = options.Sound;
        _minimumLevel = options.MinimumLevel;
        _placement = options.Placement;
        _durationSeconds = options.DurationSeconds;
        _visibleCount = options.VisibleCount;
        _quietHours = options.QuietHours;
        _quietFrom = options.QuietFrom;
        _quietTo = options.QuietTo;

        _records = [];
        history.Changed += OnHistoryChanged;
    }

    public IReadOnlyList<Choice<NotificationPlacement>> AvailablePlacements { get; } = NotificationOptions.Placements;

    public IReadOnlyList<Choice<NotificationLevel>> AvailableLevels { get; } = NotificationLevels.Choices;

    public string OptionsFilePath => _store.FilePath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _enabled;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _keepVisibleOnHover;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _sound;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private NotificationLevel _minimumLevel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private bool _quietHours;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private string _quietFrom = NotificationOptions.DefaultQuietFrom;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private string _quietTo = NotificationOptions.DefaultQuietTo;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private NotificationPlacement _placement;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private int _durationSeconds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Validation))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private int _visibleCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordCount))]
    private IReadOnlyList<NotificationRecord> _records;

    [ObservableProperty]
    private string _status = string.Empty;

    public int RecordCount => Records.Count;

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        if (!_history.IsLoaded)
        {
            return;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Records = _history.Records;

            return;
        }

        dispatcher.BeginInvoke(() => Records = _history.Records);
    }

    [RelayCommand]
    private async Task Refresh(CancellationToken token)
    {
        Records = await Task.Run(() => _history.Records, token);
    }

    [RelayCommand]
    private void ClearHistory()
    {
        _history.Clear();

        Status = NotificationsText.StatusHistoryCleared;
    }

    public string? Validation
    {
        get
        {
            if (DurationSeconds < NotificationOptions.MinimumDurationSeconds
                || DurationSeconds > NotificationOptions.MaximumDurationSeconds)
            {
                return NotificationsText.ValidationDuration(NotificationOptions.MinimumDurationSeconds, NotificationOptions.MaximumDurationSeconds);
            }

            if (VisibleCount < NotificationOptions.MinimumVisibleCount
                || VisibleCount > NotificationOptions.MaximumVisibleCount)
            {
                return NotificationsText.ValidationVisibleCount(NotificationOptions.MinimumVisibleCount, NotificationOptions.MaximumVisibleCount);
            }

            if (!QuietHours)
            {
                return null;
            }

            if (!NotificationOptions.TryReadTime(QuietFrom, out _) || !NotificationOptions.TryReadTime(QuietTo, out _))
            {
                return NotificationsText.ValidationQuietFormat;
            }

            return QuietFrom == QuietTo ? NotificationsText.ValidationQuietSame : null;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        NotificationOptions options = Compose();

        await _store.SaveAsync(options);

        _saved = options;
        _notifier.Apply(options);
        SaveCommand.NotifyCanExecuteChanged();

        Status = NotificationsText.StatusSaved;
    }

    private bool CanSave()
    {
        if (Validation is not null)
        {
            return false;
        }

        return Enabled != _saved.Enabled
            || KeepVisibleOnHover != _saved.KeepVisibleOnHover
            || Sound != _saved.Sound
            || MinimumLevel != _saved.MinimumLevel
            || Placement != _saved.Placement
            || DurationSeconds != _saved.DurationSeconds
            || VisibleCount != _saved.VisibleCount
            || QuietHours != _saved.QuietHours
            || QuietFrom != _saved.QuietFrom
            || QuietTo != _saved.QuietTo;
    }

    [RelayCommand]
    private void Reset()
    {
        Enabled = true;
        KeepVisibleOnHover = true;
        Sound = true;
        MinimumLevel = NotificationOptions.DefaultMinimumLevel;
        Placement = NotificationOptions.DefaultPlacement;
        DurationSeconds = NotificationOptions.DefaultDurationSeconds;
        VisibleCount = NotificationOptions.DefaultVisibleCount;
        QuietHours = false;
        QuietFrom = NotificationOptions.DefaultQuietFrom;
        QuietTo = NotificationOptions.DefaultQuietTo;

        Status = FormText.StatusReset;
    }

    [RelayCommand(CanExecute = nameof(CanTest))]
    private void Test(NotificationLevel level)
    {
        _notifier.Apply(Compose());
        _notifier.Show(level, NotificationLevels.Describe(level), NotificationsText.SampleMessage);

        Status = Enabled
            ? NotificationsText.StatusTestSent(NotificationLevels.Describe(level))
            : NotificationsText.StatusDisabled;
    }

    private bool CanTest()
    {
        return Validation is null;
    }

    [RelayCommand]
    private void ClearVisible()
    {
        _notifier.Clear();

        Status = NotificationsText.StatusVisibleCleared;
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    private NotificationOptions Compose()
    {
        return new NotificationOptions
        {
            Enabled = Enabled,
            KeepVisibleOnHover = KeepVisibleOnHover,
            Sound = Sound,
            MinimumLevel = MinimumLevel,
            Placement = Placement,
            DurationSeconds = DurationSeconds,
            VisibleCount = VisibleCount,
            QuietHours = QuietHours,
            QuietFrom = QuietFrom,
            QuietTo = QuietTo
        };
    }
}
