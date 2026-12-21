using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Framework.Data.Backup;

public partial class BackupViewModel : ObservableObject
{
    private readonly BackupService _service;

    private readonly BackupOptionsStore _store;

    private readonly IStorageShell _shell;

    private readonly IConfirm _confirm;

    private readonly INotifier _notifier;

    private readonly ILogger<BackupViewModel> _logger;

    private BackupOptions _saved;

    public BackupViewModel(
        BackupService service,
        BackupOptionsStore store,
        IStorageShell shell,
        IConfirm confirm,
        INotifier notifier,
        ILogger<BackupViewModel> logger)
    {
        _service = service;
        _store = store;
        _shell = shell;
        _confirm = confirm;
        _notifier = notifier;
        _logger = logger;
        _saved = service.Stored;

        _retainedCount = _saved.RetainedCount;
    }

    public IReadOnlyList<BackupSource> Sources => _service.Sources;

    public IReadOnlyList<Choice<int>> AvailableRetainedCounts => BackupRetention.Choices;

    public string BackupDirectory => _service.DirectoryPath;

    public string OptionsFilePath => _store.FilePath;

    public string PointsHint => Points.Count == 0 ? BackupText.PointNone : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PointsHint))]
    private IReadOnlyList<BackupPoint> _points = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private BackupPoint? _selectedPoint;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private int _retainedCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateBackupCommand))]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Refresh(CancellationToken token)
    {
        Points = await _service.ListAsync(token);
        SelectedPoint = Points.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanWork), IncludeCancelCommand = true)]
    private async Task CreateBackup(CancellationToken token)
    {
        IsBusy = true;

        try
        {
            BackupPoint created = await _service.CreateAsync(
                new ImmediateProgress(percent => Status = BackupText.StatusBackingUp(percent)),
                token);

            await Reload(created.FilePath, token);

            int files = created.Manifest?.FileCount ?? 0;

            Status = BackupText.StatusBackedUp(files);

            _notifier.Show(
                NotificationLevel.Success,
                BackupText.NotifyBackedUpTitle,
                BackupText.NotifyBackedUpMessage(files));
        }
        catch (OperationCanceledException)
        {
            Status = BackupText.StatusCanceled;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "备份失败");

            Status = BackupText.StatusFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUsePoint), IncludeCancelCommand = true)]
    private async Task Restore(CancellationToken token)
    {
        BackupPoint? point = SelectedPoint;

        if (point is null)
        {
            Status = BackupText.StatusNothingSelected;

            return;
        }

        if (!IsRestorable(point))
        {
            return;
        }

        if (_service.Refusal() is { } refused)
        {
            Status = refused;

            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            BackupText.RestoreTitle,
            BackupText.RestoreMessage,
            BackupText.RestoreConfirm)))
        {
            return;
        }

        if (_service.Refusal() is { } late)
        {
            Status = late;

            return;
        }

        IsBusy = true;

        try
        {
            BackupRestoreResult result = await _service.RestoreAsync(
                point,
                new ImmediateProgress(percent => Status = BackupText.StatusRestoring(percent)),
                token);

            await Reload(point.FilePath, token);

            Status = result.Skipped == 0
                ? BackupText.StatusRestored(result.Written)
                : BackupText.StatusRestoredWithSkips(result.Written, result.Skipped);

            _notifier.Show(
                NotificationLevel.Success,
                BackupText.NotifyRestoredTitle,
                BackupText.NotifyRestoredMessage(result.Written));
        }
        catch (OperationCanceledException)
        {
            Status = BackupText.StatusCanceled;
        }
        catch (InvalidOperationException blocked) when (_service.Refusal() is not null)
        {
            Status = blocked.Message;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "还原失败");

            Status = BackupText.StatusFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanUsePoint))]
    private async Task Delete()
    {
        BackupPoint? point = SelectedPoint;

        if (point is null)
        {
            Status = BackupText.StatusNothingSelected;

            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            BackupText.DeleteTitle,
            BackupText.DeleteMessage,
            BackupText.DeleteConfirm)))
        {
            return;
        }

        bool deleted = await _service.DeleteAsync(point);

        await Reload(null, CancellationToken.None);

        Status = deleted ? BackupText.StatusDeleted : BackupText.StatusDeleteFailed;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        await _store.SaveAsync(new BackupOptions { RetainedCount = RetainedCount });

        _saved = _store.Current;
        RetainedCount = _saved.RetainedCount;

        SaveCommand.NotifyCanExecuteChanged();

        Status = FormText.StatusSaved;
    }

    [RelayCommand]
    private void Reset()
    {
        RetainedCount = BackupOptions.DefaultRetainedCount;

        Status = FormText.StatusReset;
    }

    [RelayCommand]
    private async Task OpenBackupDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_service.DirectoryPath))
        {
            Status = BackupText.StatusOpenDirectoryFailed;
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

    private bool CanWork()
    {
        return !IsBusy;
    }

    private bool CanUsePoint()
    {
        return !IsBusy && SelectedPoint is not null;
    }

    private bool CanSave()
    {
        return RetainedCount != _saved.RetainedCount;
    }

    private bool IsRestorable(BackupPoint point)
    {
        if (point.Manifest is null)
        {
            Status = BackupText.StatusUnreadable;

            return false;
        }

        if (!point.Manifest.IsReadable)
        {
            Status = BackupText.StatusTooNew;

            return false;
        }

        return true;
    }

    private async Task Reload(string? select, CancellationToken token)
    {
        Points = await _service.ListAsync(token);

        SelectedPoint = Points.FirstOrDefault(point => point.FilePath == select) ?? Points.FirstOrDefault();
    }

    partial void OnRetainedCountChanged(int value)
    {
        Status = CanSave() ? FormText.StatusUnsaved : string.Empty;
    }

    private static bool IsExpected(Exception failure)
    {
        return failure is IOException or UnauthorizedAccessException or InvalidDataException;
    }
}
