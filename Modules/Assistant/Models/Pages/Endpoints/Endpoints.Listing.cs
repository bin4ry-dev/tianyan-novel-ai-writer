using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using TY.Framework.UI.Collections;

namespace TY.Modules.Assistant.Models;

public sealed partial class ModelListing : ObservableObject
{
    private readonly ModelsSession _session;

    private int _seen = -1;

    public ModelListing(ModelsSession session)
    {
        _session = session;

        Catalog.PropertyChanged += OnCatalogChanged;
        session.PropertyChanged += OnSessionChanged;
    }

    public PagedView<ModelItem> Catalog { get; } =
        new(item => item.Title + " " + item.Id + " " + item.Owner);

    public string ScopeAction => IsEvery ? ModelsText.ButtonScopeHere : ModelsText.ButtonScopeEvery;

    public string EnabledAction
    {
        get
        {
            if (IsEnabledOnly)
            {
                return ModelsText.ButtonShowAll;
            }

            return IsEvery ? ModelsText.ButtonEnabledEvery : ModelsText.ButtonEnabledHere;
        }
    }

    public string EnableAllAction => IsEvery ? ModelsText.ButtonEnableEvery : ModelsText.ButtonEnableAll;

    public string DisableAllAction => IsEvery ? ModelsText.ButtonDisableEvery : ModelsText.ButtonDisableAll;

    public string RemoveAction => IsEvery ? ModelsText.ButtonRemoveEvery : ModelsText.ButtonRemoveEndpoint;

    public bool IsHere => !IsEvery;

    public bool ShowsEnableAll => !IsEnabledOnly;

    public bool ShowsOwner => IsEvery;

    public string Hint
    {
        get
        {
            if (_session.CurrentEndpoint is null)
            {
                return ModelsText.StatusNoEndpoint;
            }

            if (Catalog.All.Count == 0)
            {
                return IsEnabledOnly ? NoneEnabled : None;
            }

            if (Catalog.IsEmpty)
            {
                return CollectionsText.NoMatch;
            }

            return Catalog.All.Any(item => item.IsEnabled)
                ? string.Empty
                : NoneEnabled;
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeAction))]
    [NotifyPropertyChangedFor(nameof(EnabledAction))]
    [NotifyPropertyChangedFor(nameof(EnableAllAction))]
    [NotifyPropertyChangedFor(nameof(DisableAllAction))]
    [NotifyPropertyChangedFor(nameof(RemoveAction))]
    [NotifyPropertyChangedFor(nameof(ShowsOwner))]
    [NotifyPropertyChangedFor(nameof(IsHere))]
    private bool _isEvery;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnabledAction))]
    [NotifyPropertyChangedFor(nameof(ShowsEnableAll))]
    private bool _isEnabledOnly;

    private string None => IsEvery ? ModelsText.ModelsNoneEvery : ModelsText.ModelsNone;

    private string NoneEnabled => IsEvery
        ? ModelsText.ModelsNoneEnabledEvery
        : ModelsText.ModelsNoneEnabled;

    public IReadOnlyList<ModelItem> Targets()
    {
        return [.. Catalog.Matched];
    }

    public void Refresh()
    {
        _seen = _session.Revision;

        Catalog.Reset(Source());

        OnPropertyChanged(nameof(Hint));
    }

    public void RefreshCurrentPage()
    {
        _seen = _session.Revision;

        Catalog.Refresh();

        OnPropertyChanged(nameof(Hint));
    }

    public void RefreshAfterToggle()
    {
        if (IsEnabledOnly)
        {
            Refresh();

            return;
        }

        RefreshCurrentPage();
    }

    public void RefreshIfStale()
    {
        if (_seen != _session.Revision)
        {
            Refresh();
        }
    }

    partial void OnIsEveryChanged(bool value)
    {
        Refresh();
    }

    partial void OnIsEnabledOnlyChanged(bool value)
    {
        Refresh();
    }

    private IEnumerable<ModelItem> Source()
    {
        IEnumerable<ModelItem> rows = IsEvery
            ? _session.Rows
            : _session.RowsFor(_session.CurrentEndpoint);

        rows = rows.Where(item => !item.Row.IsRetired);

        return IsEnabledOnly ? rows.Where(item => item.IsEnabled) : rows;
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ModelsSession.CurrentEndpoint))
        {
            Refresh();
        }
    }

    private void OnCatalogChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(Hint));
    }
}
