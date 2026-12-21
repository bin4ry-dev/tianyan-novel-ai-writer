using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed partial class SheetMode : ObservableObject
{
    [ObservableProperty]
    private bool _isReading = true;
}

public sealed class SheetPages
{
    public const string TabPrefix = "Sheet";

    public const string PreviewPrefix = "SheetPreview";

    private const char Separator = ':';

    private readonly DocumentTabHost _documents;

    private readonly WorkEntries _entries;

    private readonly WorkRevisions _revisions;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly TimeProvider _clock;

    private readonly SheetMode _mode;

    private readonly ILoggerFactory _loggers;

    private readonly ILogger<SheetPages> _logger;

    private readonly Dictionary<string, SheetViewModel> _open = new(StringComparer.Ordinal);

    private readonly Dictionary<string, PropertyChangedEventHandler> _titleChanges = new(StringComparer.Ordinal);

    private readonly Dictionary<string, (string WorkId, string DomainKey, string EntryId)> _opening = new(StringComparer.Ordinal);

    private readonly HashSet<string> _pendingRefresh = new(StringComparer.Ordinal);

    private Dispatcher? _dispatcher;

    public SheetPages(
        DocumentTabHost documents,
        WorkEntries entries,
        WorkRevisions revisions,
        WorkStorage storage,
        WorkScope scope,
        TimeProvider clock,
        SheetMode mode,
        ILoggerFactory loggers)
    {
        _documents = documents;
        _entries = entries;
        _revisions = revisions;
        _storage = storage;
        _scope = scope;
        _clock = clock;
        _mode = mode;
        _loggers = loggers;
        _logger = loggers.CreateLogger<SheetPages>();

        documents.Flushing += OnFlushing;
        documents.PropertyChanged += OnActiveChanged;
        _mode.PropertyChanged += OnModeChanged;

        scope.OnDropped(Dropped);
        scope.OnWritten(OnWritten);
        scope.OnRetired(Retired);
    }

    private void OnActiveChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(DocumentTabHost.ActiveTab))
        {
            foreach ((string id, SheetViewModel viewModel) in _open)
            {
                viewModel.SetVisible(_documents.ActiveTab?.Id == id);
            }
        }
    }

    private void Retired(string workId)
    {
        string entries = string.Concat(TabPrefix, Separator, workId, Separator);
        string previews = string.Concat(PreviewPrefix, Separator, workId, Separator);

        foreach (DocumentTab tab in _documents.Tabs
            .Where(tab => tab.Id.StartsWith(entries, StringComparison.Ordinal)
                || tab.Id.StartsWith(previews, StringComparison.Ordinal))
            .ToList())
        {
            _documents.Close(tab);
        }
    }

    private void OnWritten(string workId, string domainKey, IReadOnlyList<string> entryIds)
    {
        if (_dispatcher is not { HasShutdownStarted: false } dispatcher)
        {
            return;
        }

        string[] changed = [.. entryIds];

        _ = dispatcher.InvokeAsync(
            () => RefreshWrittenAsync(workId, domainKey, changed),
            DispatcherPriority.Background).Task.Unwrap();
    }

    private async Task RefreshWrittenAsync(string workId, string domainKey, IReadOnlyList<string> entryIds)
    {
        HashSet<string> changed = new(entryIds, StringComparer.Ordinal);

        foreach ((string tabId, var opening) in _opening)
        {
            if (opening.WorkId == workId
                && (opening.DomainKey == domainKey && changed.Contains(opening.EntryId)
                    || WorkFields.ReferencedDomains(opening.DomainKey).Contains(domainKey, StringComparer.Ordinal)))
            {
                _pendingRefresh.Add(tabId);
            }
        }

        SheetViewModel[] affected = [.. _open.Values.Where(viewModel => Affected(
            viewModel,
            workId,
            domainKey,
            changed))];

        foreach (SheetViewModel viewModel in affected)
        {
            try
            {
                await viewModel.RefreshAsync();
            }
            catch (Exception failure)
            {
                _logger.LogWarning(
                    failure,
                    "已打开条目没能刷新：{DomainKey} {EntryId}",
                    viewModel.DomainKey,
                    viewModel.EntryId);
            }
        }
    }

    private static bool Affected(
        SheetViewModel viewModel,
        string workId,
        string domainKey,
        IReadOnlySet<string> entryIds)
    {
        return viewModel.WorkId == workId
            && (viewModel.DomainKey == domainKey && entryIds.Contains(viewModel.EntryId)
                || WorkFields.ReferencedDomains(viewModel.DomainKey).Contains(domainKey, StringComparer.Ordinal));
    }

    private void Dropped(string workId, WorkDoomed dropped)
    {
        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            foreach (string entryId in dropped.For(domain.Key))
            {
                Abandon(TabId(workId, domain.Key, entryId));
            }
        }
    }

    private void Abandon(string tabId)
    {
        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == tabId) is not { } opened)
        {
            return;
        }

        if (_open.Remove(tabId, out SheetViewModel? abandoned))
        {
            abandoned.CompleteRevisions();
            UnwatchTitle(tabId, abandoned);
        }

        _documents.Close(opened);
    }

    private void WatchTitle(string tabId, SheetViewModel viewModel)
    {
        PropertyChangedEventHandler handler = (_, args) =>
        {
            if (args.PropertyName == nameof(SheetViewModel.Title)
                && _documents.Tabs.FirstOrDefault(tab => tab.Id == tabId) is { } tab)
            {
                tab.Title = viewModel.Title;
            }
        };

        viewModel.PropertyChanged += handler;
        _titleChanges[tabId] = handler;

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == tabId) is { } opened)
        {
            opened.Title = viewModel.Title;
        }
    }

    private void UnwatchTitle(string tabId, SheetViewModel viewModel)
    {
        if (_titleChanges.Remove(tabId, out PropertyChangedEventHandler? handler))
        {
            viewModel.PropertyChanged -= handler;
        }
    }

    public static bool Opens(string domainKey)
    {
        return WorkFields.For(domainKey).Count > 0;
    }

    public static string TabId(string workId, string domainKey, string entryId)
    {
        return string.Join(Separator, TabPrefix, workId, domainKey, entryId);
    }

    public static string PreviewTabId(string workId, string domainKey)
    {
        return string.Join(Separator, PreviewPrefix, workId, domainKey);
    }

    public async Task<DocumentTab?> OpenAsync(
        string workId,
        string domainKey,
        string entryId,
        string title,
        CancellationToken token = default)
    {
        if (!Opens(domainKey))
        {
            return null;
        }

        _dispatcher ??= Dispatcher.CurrentDispatcher;

        string id = TabId(workId, domainKey, entryId);

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == id) is { } opened)
        {
            _documents.Activate(opened);

            return opened;
        }

        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return null;
        }

        _opening[id] = (workId, domainKey, entryId);

        try
        {
            ClosePreview(workId, domainKey);

            SheetViewModel viewModel = new(
                _entries,
                _revisions,
                _storage,
                _scope,
                _clock,
                _mode,
                _loggers.CreateLogger<SheetViewModel>());

            await viewModel.OpenAsync(workId, domainKey, entryId, title, token);

            SheetPage page = new(viewModel);
            DocumentTab tab = _documents.Open(id, title, page);
            _open[id] = viewModel;
            WatchTitle(id, viewModel);

            if (_pendingRefresh.Remove(id))
            {
                await viewModel.RefreshAsync(CancellationToken.None);
            }

            return tab;
        }
        finally
        {
            _opening.Remove(id);

            if (!_open.ContainsKey(id))
            {
                _pendingRefresh.Remove(id);
            }
        }
    }

    public async Task<DocumentTab?> OpenReadOnlyAsync(
        string workId,
        string domainKey,
        string title,
        CancellationToken token = default)
    {
        if (!Opens(domainKey))
        {
            return null;
        }

        string id = PreviewTabId(workId, domainKey);

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == id) is { } opened)
        {
            opened.Title = title;

            _documents.Activate(opened);

            return opened;
        }

        SheetViewModel viewModel = new(_entries, _revisions, _storage, _scope, _clock, _mode, _loggers.CreateLogger<SheetViewModel>());

        await viewModel.OpenReadOnlyAsync(workId, domainKey, title, token);

        return _documents.Open(id, title, new SheetPage(viewModel));
    }

    public void Retitle(string workId, string domainKey, string entryId, string title)
    {
        string id = TabId(workId, domainKey, entryId);

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == id) is { } opened)
        {
            opened.Title = title;
        }

        if (_open.TryGetValue(id, out SheetViewModel? viewModel))
        {
            viewModel.Title = title;
        }
    }

    private void ClosePreview(string workId, string domainKey)
    {
        string previewId = PreviewTabId(workId, domainKey);

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == previewId) is { } preview)
        {
            _documents.Close(preview);
        }
    }

    private void OnFlushing(DocumentTab? tab)
    {
        if (tab is null)
        {
            foreach (SheetViewModel opened in _open.Values)
            {
                opened.Flush();
            }

            return;
        }

        if (_open.Remove(tab.Id, out SheetViewModel? closing))
        {
            UnwatchTitle(tab.Id, closing);
            closing.Flush();
        }
    }

    private void OnModeChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(SheetMode.IsReading))
        {
            return;
        }

        foreach (SheetViewModel opened in _open.Values)
        {
            opened.RefreshMode();
        }
    }
}
