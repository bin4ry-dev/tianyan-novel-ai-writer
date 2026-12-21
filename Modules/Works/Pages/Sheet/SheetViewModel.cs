using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Collections;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public sealed partial class SheetViewModel : ObservableObject
{
    public const int IdleSeconds = 2;

    private static readonly IReadOnlyDictionary<string, JsonElement> Empty =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    private readonly WorkEntries _entries;

    private readonly SheetRevisions _revisions;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly TimeProvider _clock;

    private readonly SheetMode _mode;

    private readonly ILogger<SheetViewModel> _logger;

    private Dictionary<string, Dictionary<string, string>> _titles = new(StringComparer.Ordinal);

    private IReadOnlyDictionary<string, JsonElement> _baseline = Empty;

    private DateTimeOffset _touched;

    private SheetField? _active;

    private bool _isSaving;

    private bool _isRefreshing;

    private bool _refreshPending;

    private bool _hidden;

    public void SetVisible(bool visible)
    {
        _hidden = !visible;

        if (visible && _refreshPending)
        {
            RefreshCommand.Execute(null);
        }
    }

    private SynchronizationContext? _refreshContext;

    private bool _revisionsFailed;

    private long _revisionVersion;

    private long _editVersion;

    private PendingSave? _pendingSave;

    public SheetViewModel(
        WorkEntries entries,
        WorkRevisions revisions,
        WorkStorage storage,
        WorkScope scope,
        TimeProvider clock,
        SheetMode mode,
        ILogger<SheetViewModel> logger)
    {
        _entries = entries;
        _revisions = new SheetRevisions(revisions, scope, logger);
        _storage = storage;
        _scope = scope;
        _clock = clock;
        _mode = mode;
        _logger = logger;
        _touched = clock.GetUtcNow();

        Candidates = new PagedView<SheetLink>(link => link.Title + " " + link.EntryId);
    }

    private string? _identity;

    public string WorkId { get; private set; } = string.Empty;

    public string DomainKey { get; private set; } = string.Empty;

    public string EntryId { get; private set; } = string.Empty;

    public ObservableCollection<SheetSection> Sections { get; } = [];

    public PagedView<SheetLink> Candidates { get; }

    public bool IsPicking => Picking is not null;

    public bool IsWriting => Writing is not null;

    public bool IsEditable => !IsReadOnly;

    public bool ShowEditor => IsEditable && !IsReading;

    public bool ShowReader => !ShowEditor;

    public bool ShowPanel => ShowEditor && (IsPicking || IsWriting);

    public bool IsReading
    {
        get => _mode.IsReading;
        set => _mode.IsReading = value;
    }

    public string ModeToggle => IsReading ? WorksText.MenuEditing : WorksText.MenuReading;

    public string OpeningHint => _active is null ? Status : string.Empty;

    public string SaveNotice => ShowEditor ? (IsDirty ? WorksText.StatusEntryUnsaved : WorksText.StatusEntrySaved) : string.Empty;

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(OpeningHint))]
    private string _status = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditable))]
    [NotifyPropertyChangedFor(nameof(ShowEditor))]
    [NotifyPropertyChangedFor(nameof(ShowReader))]
    [NotifyPropertyChangedFor(nameof(ShowPanel))]
    [NotifyPropertyChangedFor(nameof(SaveNotice))]
    private bool _isReadOnly;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(SaveNotice))]
    private bool _isDirty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPicking))]
    [NotifyPropertyChangedFor(nameof(ShowPanel))]
    private SheetField? _picking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWriting))]
    [NotifyPropertyChangedFor(nameof(ShowPanel))]
    private SheetField? _writing;

    public async Task OpenAsync(
        string workId,
        string domainKey,
        string entryId,
        string title,
        CancellationToken token = default)
    {
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        WorkId = workId;
        DomainKey = domainKey;
        EntryId = entryId;
        _refreshContext ??= SynchronizationContext.Current;
        Title = title;
        Picking = null;
        Writing = null;
        _active = null;

        Sections.Clear();

        _identity = await Task.Run(() => _storage.Entries(workId, domainKey)
            .FirstOrDefault(entry => entry.Id == entryId)?.IdentityStamp, token);
        IReadOnlyDictionary<string, JsonElement> values = await _entries.ReadAsync(
            workId,
            domainKey,
            entryId,
            token);

        _refreshPending = false;

        (Dictionary<string, Dictionary<string, string>> titles, string loadedTitle) = await Task.Run(
            () => (Titles(workId, domainKey), _storage.Entries(workId, domainKey)
                .FirstOrDefault(entry => entry.Id == entryId)?.Title ?? title),
            token);

        Title = loadedTitle;
        Populate(values, titles);
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken token = default)
    {
        if (IsReadOnly || EntryId.Length == 0)
        {
            return;
        }

        string workId = WorkId;
        string domainKey = DomainKey;
        string entryId = EntryId;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        _refreshPending = true;

        if (_hidden || _isSaving || _isRefreshing || IsDirty)
        {
            return;
        }

        _isRefreshing = true;

        try
        {
            while (_refreshPending && !_hidden && !_isSaving && !IsDirty)
            {
                _refreshPending = false;

                IReadOnlyDictionary<string, JsonElement> values = await _entries.ReadAsync(
                    workId,
                    domainKey,
                    entryId,
                    token);

                (Dictionary<string, Dictionary<string, string>> titles, string title) = await Task.Run(
                    () => (Titles(workId, domainKey), _storage.Entries(workId, domainKey)
                        .FirstOrDefault(entry => entry.Id == entryId)?.Title ?? Title),
                    token);

                if (_refreshPending)
                {
                    continue;
                }

                if (workId != WorkId || domainKey != DomainKey || entryId != EntryId)
                {
                    return;
                }

                if (_hidden || _isSaving || IsDirty)
                {
                    _refreshPending = true;

                    return;
                }

                Title = title;
                Picking = null;
                Writing = null;
                _active = null;
                Sections.Clear();
                Populate(values, titles);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            _refreshPending = false;
            _logger.LogWarning(failure, "条目刷新失败：{DomainKey} {EntryId}", DomainKey, EntryId);
            Status = WorksText.StatusEntryRefreshFailed;
        }
        finally
        {
            _isRefreshing = false;

            if (_refreshPending && !_hidden && !_isSaving && !IsDirty)
            {
                if (_refreshContext is { } context)
                {
                    context.Post(_ => RefreshCommand.Execute(null), null);
                }
                else
                {
                    _ = RefreshAsync(CancellationToken.None);
                }
            }
        }
    }

    private void Populate(
        IReadOnlyDictionary<string, JsonElement> values,
        Dictionary<string, Dictionary<string, string>> titles)
    {
        _titles = titles;

        foreach (SheetSection section in SheetFields.Build(DomainKey, values, Named))
        {
            foreach (SheetField field in section.Fields)
            {
                Prepare(field);
                Watch(field);
            }

            Sections.Add(section);
        }

        _baseline = SheetFields.Collect(Sections);
        IsDirty = false;
        Status = values.Count == 0 ? WorksText.StatusEntryEmpty : string.Empty;
    }

    public Task OpenReadOnlyAsync(
        string workId,
        string domainKey,
        string title,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();

        WorkId = workId;
        DomainKey = domainKey;
        EntryId = string.Empty;
        Title = title;
        Picking = null;
        Writing = null;
        _active = null;
        IsReadOnly = true;

        Sections.Clear();

        _titles = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        foreach (SheetSection section in SheetFields.Build(domainKey, Empty, Named, true))
        {
            Sections.Add(section);
        }

        IsDirty = false;
        Status = string.Empty;

        return Task.CompletedTask;
    }

    public void RefreshMode()
    {
        Picking = null;
        Writing = null;

        OnPropertyChanged(nameof(IsReading));
        OnPropertyChanged(nameof(ModeToggle));
        OnPropertyChanged(nameof(ShowEditor));
        OnPropertyChanged(nameof(ShowReader));
        OnPropertyChanged(nameof(ShowPanel));
        OnPropertyChanged(nameof(SaveNotice));
    }

    public bool CanSave => IsDirty || _revisionsFailed;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken token)
    {
        await FlushAsync(true, token);
    }

    [RelayCommand]
    private async Task IdleAsync(CancellationToken token)
    {
        await FlushAsync(false, token);
    }

    public async Task<bool> FlushAsync(bool now, CancellationToken token = default)
    {
        if (!Ready(now))
        {
            if (now && !IsDirty && _revisionsFailed)
            {
                long version = ++_revisionVersion;
                bool marked = await _revisions.Queue(WorkId, DomainKey, EntryId);

                if (version == _revisionVersion)
                {
                    Revised(marked);
                }

                return marked;
            }

            return false;
        }

        string workId = WorkId;
        string domainKey = DomainKey;
        string entryId = EntryId;
        IReadOnlyDictionary<string, JsonElement> fields = SheetFields.Collect(Sections);
        long editVersion = _editVersion;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return false;
        }

        bool saved;

        _isSaving = true;

        try
        {
            if (_isRefreshing)
            {
                _refreshPending = true;
            }

            WorkEntryDraft draft = Drafted(entryId, fields);
            Task<WorkIndexEntry?> writing = Task.Run(() => _entries.Write(workId, domainKey, draft), token);
            PendingSave pending = new(workId, domainKey, entryId, fields, editVersion, writing);
            _pendingSave = pending;
            _revisionVersion++;
            _ = _revisions.Queue(workId, domainKey, entryId, writing);

            WorkIndexEntry? row = await writing;

            if (WorkId != workId || DomainKey != domainKey || EntryId != entryId)
            {
                return false;
            }

            saved = SettlePending(pending, row);
        }
        catch
        {
            _pendingSave = null;

            throw;
        }
        finally
        {
            _isSaving = false;
        }

        if (saved)
        {
            long version = _revisionVersion;
            bool marked = await _revisions.Pending;

            if (version == _revisionVersion && WorkId == workId && DomainKey == domainKey && EntryId == entryId)
            {
                Revised(marked);
            }
        }

        if (saved && (_refreshPending || _isRefreshing))
        {
            _refreshPending = true;
            await RefreshAsync(CancellationToken.None);

            if (_revisionsFailed)
            {
                Status = WorksText.StatusEntryRevisionsFailed;
                Reflect();
            }
        }

        return saved;
    }

    public void CompleteRevisions()
    {
        Revised(_revisions.Pending.GetAwaiter().GetResult());
    }

    public bool Flush()
    {
        if (_pendingSave is { Applied: false } pending)
        {
            WorkIndexEntry? row = pending.Writing.GetAwaiter().GetResult();

            SettlePending(pending, row);
            _isSaving = false;
        }

        CompleteRevisions();

        if (!Ready(true))
        {
            return false;
        }

        string workId = WorkId;
        string domainKey = DomainKey;
        string entryId = EntryId;
        IReadOnlyDictionary<string, JsonElement> fields = SheetFields.Collect(Sections);
        long editVersion = _editVersion;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return false;
        }

        bool saved;

        _isSaving = true;

        try
        {
            if (_isRefreshing)
            {
                _refreshPending = true;
            }

            WorkIndexEntry? row = _entries.Write(workId, domainKey, Drafted(entryId, fields));

            if (WorkId != workId || DomainKey != domainKey || EntryId != entryId)
            {
                return false;
            }

            saved = Settle(row, fields, domainKey, entryId, editVersion);

            if (saved)
            {
                _revisionVersion++;
                _revisions.Queue(workId, domainKey, entryId);
            }
        }
        finally
        {
            _isSaving = false;
        }

        if (saved)
        {
            Revised(_revisions.Pending.GetAwaiter().GetResult());
        }

        if (saved && (_refreshPending || _isRefreshing))
        {
            _refreshPending = true;
            RefreshCommand.Execute(null);
        }

        return saved;
    }

    private WorkEntryDraft Drafted(string entryId, IReadOnlyDictionary<string, JsonElement> fields)
    {
        return new WorkEntryDraft(entryId, fields) { Baseline = _baseline, ExpectedIdentity = _identity };
    }

    private bool Ready(bool now)
    {
        if (!IsDirty || _isSaving)
        {
            return false;
        }

        return now || (_clock.GetUtcNow() - _touched).TotalSeconds >= IdleSeconds;
    }

    private bool SettlePending(PendingSave pending, WorkIndexEntry? row)
    {
        if (pending.Applied)
        {
            return row is not null;
        }

        pending.Applied = true;

        if (ReferenceEquals(_pendingSave, pending))
        {
            _pendingSave = null;
        }

        return WorkId == pending.WorkId
            && DomainKey == pending.DomainKey
            && EntryId == pending.EntryId
            && Settle(row, pending.Fields, pending.DomainKey, pending.EntryId, pending.Version);
    }

    private sealed record PendingSave(
        string WorkId,
        string DomainKey,
        string EntryId,
        IReadOnlyDictionary<string, JsonElement> Fields,
        long Version,
        Task<WorkIndexEntry?> Writing)
    {
        public bool Applied { get; set; }
    }

    private bool Settle(
        WorkIndexEntry? row,
        IReadOnlyDictionary<string, JsonElement> fields,
        string domainKey,
        string entryId,
        long editVersion)
    {
        if (row is null)
        {
            _logger.LogWarning("条目写不进去：{DomainKey} {EntryId}", domainKey, entryId);

            Status = WorksText.StatusEntryLost;
            Reflect();

            return false;
        }

        _baseline = fields;
        IsDirty = editVersion != _editVersion;
        Status = IsDirty ? FormText.StatusUnsaved : FormText.StatusSaved;
        Reflect();

        return true;
    }

    private void Revised(bool marked)
    {
        bool failed = _revisionsFailed;
        _revisionsFailed = !marked;
        SaveCommand.NotifyCanExecuteChanged();

        if (!marked)
        {
            Status = WorksText.StatusEntryRevisionsFailed;
        }
        else if (failed && !IsDirty)
        {
            Status = FormText.StatusSaved;
        }

        Reflect();
    }

    [RelayCommand]
    private void Pick(SheetField? field)
    {
        if (field is null)
        {
            Picking = null;

            return;
        }

        if (field.IsReadOnly || field.Kind != WorkFieldKind.Reference)
        {
            return;
        }

        Picking = ReferenceEquals(Picking, field) ? null : field;

        if (Picking is null)
        {
            return;
        }

        Writing = null;
        Candidates.Filter = string.Empty;
        Candidates.Reset(_storage
            .Entries(WorkId, field.ReferenceDomainKey ?? string.Empty)
            .Where(entry => entry.Id != EntryId)
            .Select(entry => new SheetLink(entry.Id, entry.Title)));
    }

    [RelayCommand]
    private void Write(SheetField? field)
    {
        if (field is null)
        {
            Writing = null;

            return;
        }

        if (field.IsReadOnly || !field.IsArticle || !ShowEditor)
        {
            return;
        }

        Picking = null;
        Writing = field;
    }

    [RelayCommand]
    private void Take(SheetLink? link)
    {
        if (Picking is not { } field || link is null)
        {
            return;
        }

        field.Link(link);

        if (field.TakesOneLink)
        {
            Picking = null;
        }
    }

    private Dictionary<string, Dictionary<string, string>> Titles(string workId, string domainKey)
    {
        Dictionary<string, Dictionary<string, string>> titles = new(StringComparer.Ordinal);

        foreach (string referenced in WorkFields.ReferencedDomains(domainKey))
        {
            Dictionary<string, string> byId = new(StringComparer.Ordinal);

            foreach (WorkIndexEntry entry in _storage.Entries(workId, referenced))
            {
                byId[entry.Id] = entry.Title;
            }

            titles[referenced] = byId;
        }

        return titles;
    }

    private string Named(string domainKey, string entryId)
    {
        if (domainKey.Length == 0 || entryId.Length == 0)
        {
            return entryId;
        }

        return _titles.TryGetValue(domainKey, out Dictionary<string, string>? byId)
            && byId.TryGetValue(entryId, out string? title)
                ? title
                : entryId;
    }

    private void Watch(SheetField field)
    {
        field.PropertyChanged += (_, args) => WhenFieldChanged(field, args);
        field.Links.CollectionChanged += (_, _) => Mark(field);
        field.Rows.CollectionChanged += (_, args) => WhenRowsChanged(field, args);

        foreach (SheetField cell in field.Rows.SelectMany(row => row.Fields))
        {
            Watch(cell);
        }
    }

    private void Prepare(SheetField field)
    {
        if (field.TakesOneLink && field.ReferenceDomainKey is { Length: > 0 } domain)
        {
            List<SheetLink> options = [new SheetLink(string.Empty, WorksText.NoneReference)];

            if (_titles.TryGetValue(domain, out Dictionary<string, string>? byId))
            {
                foreach ((string id, string name) in byId)
                {
                    if (id != EntryId)
                    {
                        options.Add(new SheetLink(id, name));
                    }
                }
            }

            field.Offer(options);
        }

        foreach (SheetField cell in field.Rows.SelectMany(row => row.Fields))
        {
            Prepare(cell);
        }
    }

    private void WhenFieldChanged(SheetField field, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(SheetField.Text) or nameof(SheetField.Choice))
        {
            Mark(field);
        }
    }

    private void WhenRowsChanged(SheetField field, NotifyCollectionChangedEventArgs args)
    {
        Mark(field);

        foreach (SheetRow row in args.NewItems?.OfType<SheetRow>() ?? [])
        {
            foreach (SheetField cell in row.Fields)
            {
                Prepare(cell);
                Watch(cell);
            }
        }
    }

    private void Mark(SheetField field)
    {
        if (!ReferenceEquals(_active, field))
        {
            _active = field;
            OnPropertyChanged(nameof(OpeningHint));
        }

        Touch();
        Reflect();
    }

    private void Reflect()
    {
        SheetSection? owner = _active is null
            ? null
            : Sections.FirstOrDefault(section => section.Holds(_active));

        foreach (SheetSection section in Sections)
        {
            section.Status = ReferenceEquals(section, owner) ? Status : string.Empty;
        }
    }

    private void Touch()
    {
        _editVersion++;
        _touched = _clock.GetUtcNow();

        IsDirty = true;
        Status = FormText.StatusUnsaved;
    }
}
