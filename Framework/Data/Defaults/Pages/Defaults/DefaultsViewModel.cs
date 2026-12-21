using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Collections;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Dialogs;

namespace TY.Framework.Data.Defaults;

public partial class DefaultsChoice : ObservableObject
{
    public DefaultsChoice(string key, string name, string location, string detail)
    {
        Key = key;
        Name = name;
        Location = location;
        Detail = detail;
    }

    public string Key { get; }

    public string Name { get; }

    public string Location { get; }

    public string Detail { get; }

    [ObservableProperty]
    private IReadOnlyList<string> _children = [];

    [ObservableProperty]
    private bool _isSelected;
}

public sealed record BulkChoice(string Name, bool All);

public partial class DefaultsViewModel : ObservableObject
{
    private readonly DefaultsService _service;

    private readonly IDefaultsPurge _purge;

    private readonly IConfirm _confirm;

    private readonly INotifier _notifier;

    private readonly IAppRestart _restart;

    private readonly List<DefaultsChoice> _resetChoices;

    private readonly List<DefaultsChoice> _cleanupChoices;

    public DefaultsViewModel(
        DefaultsService service,
        IDefaultsPurge purge,
        IConfirm confirm,
        INotifier notifier,
        IAppRestart restart)
    {
        _service = service;
        _purge = purge;
        _confirm = confirm;
        _notifier = notifier;
        _restart = restart;

        _resetChoices =
        [
            .. service.Scopes.Select(scope => new DefaultsChoice(
                scope.Key,
                scope.DisplayName,
                scope.Key,
                DefaultsText.DetailReset))
        ];

        _cleanupChoices =
        [
            .. purge.Areas().Select(area => new DefaultsChoice(
                area.Key,
                AreaName(area.Key),
                area.Root,
                AreaDetail(area.Key)))
        ];

        foreach (DefaultsChoice choice in _resetChoices.Concat(_cleanupChoices))
        {
            choice.PropertyChanged += OnChoiceChanged;
        }

        BulkChoices =
        [
            new BulkChoice(DefaultsText.ButtonSelectNone, false),
            new BulkChoice(DefaultsText.ButtonSelectAll, true)
        ];
        _selectedBulk = BulkChoices[0];

        ScopesView.Reset(_resetChoices);
    }

    public PagedView<DefaultsChoice> ScopesView { get; } = new(choice => choice.Name);

    public IReadOnlyList<BulkChoice> BulkChoices { get; }

    public bool CanRestart => _restart.CanRestart;

    public string SectionTitle => IsCleanup ? DefaultsText.SectionCleanup : DefaultsText.SectionReset;

    public string SwitchAction => IsCleanup ? DefaultsText.ButtonToReset : DefaultsText.ButtonToCleanup;

    public string ActionText => IsCleanup ? DefaultsText.ButtonClean : DefaultsText.ButtonReset;

    public string PreviewName => Selected?.Name ?? string.Empty;

    public string PreviewLocation => Selected?.Location ?? string.Empty;

    public string PreviewDetail => Selected?.Detail ?? string.Empty;

    public IReadOnlyList<string> PreviewChildren => Selected?.Children ?? [];

    public bool HasPreview => Selected is not null;

    public bool HasChildren => Selected is { Children: { Count: > 0 } };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SectionTitle))]
    [NotifyPropertyChangedFor(nameof(SwitchAction))]
    [NotifyPropertyChangedFor(nameof(ActionText))]
    private bool _isCleanup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewName))]
    [NotifyPropertyChangedFor(nameof(PreviewLocation))]
    [NotifyPropertyChangedFor(nameof(PreviewDetail))]
    [NotifyPropertyChangedFor(nameof(PreviewChildren))]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyPropertyChangedFor(nameof(HasChildren))]
    private DefaultsChoice? _selected;

    [ObservableProperty]
    private BulkChoice _selectedBulk;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private int _selectedCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        Dictionary<string, IReadOnlyList<string>> children = await Task.Run(() =>
        {
            Dictionary<string, IReadOnlyList<string>> map = [];

            foreach (DefaultsChoice choice in _cleanupChoices)
            {
                map[choice.Key] = _purge.Children(choice.Key);
            }

            return map;
        });

        foreach (DefaultsChoice choice in _cleanupChoices)
        {
            if (children.TryGetValue(choice.Key, out IReadOnlyList<string>? names))
            {
                choice.Children = names;
            }
        }

        if (Selected is not null)
        {
            OnPropertyChanged(nameof(PreviewChildren));
            OnPropertyChanged(nameof(HasChildren));
        }
    }

    [RelayCommand]
    private void Switch()
    {
        IsCleanup = !IsCleanup;

        Selected = null;
        Status = string.Empty;

        ClearSelection();

        ScopesView.Reset(Active);
    }

    [RelayCommand(CanExecute = nameof(CanApply), IncludeCancelCommand = true)]
    private async Task Apply(CancellationToken token)
    {
        if (IsCleanup)
        {
            await CleanAsync(token);
        }
        else
        {
            await ResetAsync(token);
        }
    }

    [RelayCommand]
    private void RestartNow()
    {
        if (!_restart.CanRestart)
        {
            Status = DefaultsText.StatusRestartFailed;

            return;
        }

        _restart.Request();
    }

    private async Task ResetAsync(CancellationToken token)
    {
        if (!_confirm.Ask(new ConfirmRequest(
            DefaultsText.ConfirmTitle,
            DefaultsText.ConfirmMessage(SelectedCount),
            DefaultsText.ConfirmButton)))
        {
            Status = DefaultsText.StatusCanceled;

            return;
        }

        IsBusy = true;

        try
        {
            DefaultsResult result = await _service.ResetAsync(SelectedKeys(), token);

            Status = result.Describe();

            _notifier.Show(
                result.Failed == 0 ? NotificationLevel.Success : NotificationLevel.Warning,
                DefaultsText.NotifyTitle,
                DefaultsText.NotifyMessage(result.Reset));

            ClearSelection();
        }
        catch (OperationCanceledException)
        {
            Status = DefaultsText.StatusCanceled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CleanAsync(CancellationToken token)
    {
        if (!_confirm.Ask(new ConfirmRequest(
            DefaultsText.PurgeTitle,
            DefaultsText.PurgeMessage(SelectedCount),
            DefaultsText.PurgeButton)))
        {
            Status = DefaultsText.StatusCanceled;

            return;
        }

        IsBusy = true;
        Status = DefaultsText.StatusPurging(0);

        try
        {
            PurgeResult result = await _purge.PurgeAsync(
                SelectedKeys(),
                new ImmediateProgress(percent => Status = DefaultsText.StatusPurging(percent)),
                token);

            Status = result.Describe();

            _notifier.Show(
                result.Skipped == 0 ? NotificationLevel.Success : NotificationLevel.Warning,
                DefaultsText.PurgeNotifyTitle,
                DefaultsText.PurgeNotifyMessage(result.Areas));

            await Load();

            ClearSelection();
        }
        catch (OperationCanceledException)
        {
            Status = DefaultsText.StatusCanceled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanApply()
    {
        return !IsBusy && SelectedCount > 0;
    }

    private IReadOnlyList<DefaultsChoice> Active => IsCleanup ? _cleanupChoices : _resetChoices;

    private IReadOnlySet<string> SelectedKeys()
    {
        return Active.Where(choice => choice.IsSelected).Select(choice => choice.Key).ToHashSet();
    }

    private void ClearSelection()
    {
        SelectedBulk = BulkChoices[0];

        foreach (DefaultsChoice choice in Active)
        {
            choice.IsSelected = false;
        }

        SelectedCount = 0;
    }

    partial void OnSelectedBulkChanged(BulkChoice value)
    {
        foreach (DefaultsChoice choice in Active)
        {
            choice.IsSelected = value.All;
        }
    }

    private void OnChoiceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DefaultsChoice.IsSelected))
        {
            SelectedCount = Active.Count(choice => choice.IsSelected);
        }
    }

    private static string AreaName(string key)
    {
        return key switch
        {
            PurgeAreas.Framework => DefaultsText.AreaFramework,
            PurgeAreas.Modules => DefaultsText.AreaModules,
            PurgeAreas.Services => DefaultsText.AreaServices,
            _ => DefaultsText.AreaLog
        };
    }

    private static string AreaDetail(string key)
    {
        return key switch
        {
            PurgeAreas.Framework => DefaultsText.DetailFramework,
            PurgeAreas.Modules => DefaultsText.DetailModules,
            PurgeAreas.Services => DefaultsText.DetailServices,
            _ => DefaultsText.DetailLog
        };
    }
}
