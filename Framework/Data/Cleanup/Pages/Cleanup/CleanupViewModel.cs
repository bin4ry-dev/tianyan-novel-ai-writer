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

namespace TY.Framework.Data.Cleanup;

public partial class CleanupViewModel : ObservableObject
{
    private readonly ICacheCleaner _cleaner;

    private readonly IStorageShell _shell;

    private readonly IConfirm _confirm;

    private readonly INotifier _notifier;

    private readonly ILogger<CleanupViewModel> _logger;

    public CleanupViewModel(
        ICacheCleaner cleaner,
        IStorageShell shell,
        IConfirm confirm,
        INotifier notifier,
        ILogger<CleanupViewModel> logger)
    {
        _cleaner = cleaner;
        _shell = shell;
        _confirm = confirm;
        _notifier = notifier;
        _logger = logger;
    }

    public string UsageText => CleanupUsage.Describe(Usage);

    public string FoldersHint => Folders.Count == 0 ? CleanupText.DirectoryNone : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsageText))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private CacheUsage? _usage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FoldersHint))]
    private IReadOnlyList<CleanupFolder> _folders = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(OpenFolderCommand))]
    private CleanupFolder? _selectedFolder;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MeasureCommand))]
    [NotifyCanExecuteChangedFor(nameof(CleanCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand(CanExecute = nameof(CanMeasure), IncludeCancelCommand = true)]
    private async Task Measure(CancellationToken token)
    {
        IsBusy = true;
        Status = CleanupText.StatusMeasuring;

        try
        {
            Apply(await _cleaner.MeasureAsync(token));

            Status = HasReclaimable ? CleanupText.StatusMeasured : CleanupText.StatusNothingToClean;
        }
        catch (OperationCanceledException)
        {
            Status = CleanupText.StatusCanceled;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "统计缓存占用失败");

            Status = CleanupText.StatusFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanClean), IncludeCancelCommand = true)]
    private async Task Clean(CancellationToken token)
    {
        if (!_confirm.Ask(new ConfirmRequest(
            CleanupText.CleanTitle,
            CleanupText.CleanMessage,
            CleanupText.CleanConfirm)))
        {
            return;
        }

        IsBusy = true;
        Status = CleanupText.StatusCleaning(0);

        try
        {
            CacheCleanResult result = await _cleaner.CleanAsync(
                new ImmediateProgress(percent => Status = CleanupText.StatusCleaning(percent)),
                token);

            Apply(await _cleaner.MeasureAsync(token));

            string freed = CleanupSize.Describe(result.Bytes);

            Status = result.SkippedCount == 0
                ? CleanupText.StatusCleaned(result.FileCount, freed)
                : CleanupText.StatusCleanedWithSkips(result.FileCount, freed, result.SkippedCount);

            _notifier.Show(
                NotificationLevel.Success,
                CleanupText.NotifyCleanedTitle,
                CleanupText.NotifyCleanedMessage(freed));
        }
        catch (OperationCanceledException)
        {
            Status = CleanupText.StatusCanceled;
        }
        catch (Exception failure) when (IsExpected(failure))
        {
            _logger.LogWarning(failure, "清理缓存失败");

            Status = CleanupText.StatusFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenFolder))]
    private async Task OpenFolder()
    {
        if (SelectedFolder is null)
        {
            return;
        }

        if (!await _shell.TryOpenDirectoryAsync(SelectedFolder.Path))
        {
            Status = CleanupText.StatusOpenDirectoryFailed;
        }
    }

    private void Apply(CacheUsage usage)
    {
        string? selected = SelectedFolder?.Path;

        Usage = usage;
        Folders = [.. usage.Folders.Select(CleanupFolder.From)];
        SelectedFolder = Folders.FirstOrDefault(folder => folder.Path == selected);
    }

    private bool CanMeasure()
    {
        return !IsBusy;
    }

    private bool CanClean()
    {
        return !IsBusy && HasReclaimable;
    }

    private bool CanOpenFolder()
    {
        return SelectedFolder is not null;
    }

    private bool HasReclaimable => Usage is { FileCount: > 0 };

    private static bool IsExpected(Exception failure)
    {
        return failure is IOException or UnauthorizedAccessException;
    }
}
