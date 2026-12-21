using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Documents;

namespace TY.Modules.Works;

public sealed class ProsePages
{
    public const string TabPrefix = "Prose";

    private const char Separator = ':';

    private readonly DocumentTabHost _documents;

    private readonly WorkManuscript _manuscript;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly TimeProvider _clock;

    private readonly ILoggerFactory _loggers;

    private readonly ILogger<ProsePages> _logger;

    private readonly Dictionary<string, ProseViewModel> _open = new(StringComparer.Ordinal);

    private readonly Dictionary<string, (string WorkId, string ChapterId)> _opening = new(StringComparer.Ordinal);

    private readonly HashSet<string> _pendingRefresh = new(StringComparer.Ordinal);

    private Dispatcher? _dispatcher;

    public ProsePages(
        DocumentTabHost documents,
        WorkManuscript manuscript,
        WorkStorage storage,
        WorkScope scope,
        TimeProvider clock,
        ILoggerFactory loggers)
    {
        _documents = documents;
        _manuscript = manuscript;
        _storage = storage;
        _scope = scope;
        _clock = clock;
        _loggers = loggers;
        _logger = loggers.CreateLogger<ProsePages>();

        documents.Flushing += OnFlushing;

        scope.OnDropped(Dropped);
        scope.OnWritten(OnWritten);
        scope.OnRetired(Retired);
    }

    private void Retired(string workId)
    {
        string owned = string.Concat(TabPrefix, Separator, workId, Separator);

        foreach (DocumentTab tab in _documents.Tabs
            .Where(tab => tab.Id.StartsWith(owned, StringComparison.Ordinal))
            .ToList())
        {
            _documents.Close(tab);
        }
    }

    private void OnWritten(string workId, string domainKey, IReadOnlyList<string> chapterIds)
    {
        if (domainKey is not (WorkDomains.ChapterKey or WorkDomains.ManuscriptKey or WorkDomains.PolishKey)
            || _dispatcher is not { HasShutdownStarted: false } dispatcher)
        {
            return;
        }

        string[] changed = [.. chapterIds];

        _ = dispatcher.InvokeAsync(
            () => RefreshWrittenAsync(workId, changed),
            DispatcherPriority.Background).Task.Unwrap();
    }

    private async Task RefreshWrittenAsync(string workId, IReadOnlyList<string> chapterIds)
    {
        HashSet<string> changed = new(chapterIds, StringComparer.Ordinal);

        foreach ((string tabId, var opening) in _opening)
        {
            if (opening.WorkId == workId && changed.Contains(opening.ChapterId))
            {
                _pendingRefresh.Add(tabId);
            }
        }

        ProseViewModel[] affected = [.. _open.Values
            .Where(viewModel => viewModel.WorkId == workId && changed.Contains(viewModel.ChapterId))];

        foreach (ProseViewModel viewModel in affected)
        {
            try
            {
                await RefreshTabAsync(viewModel);
            }
            catch (Exception failure)
            {
                _logger.LogWarning(failure, "已打开正文没能刷新：{WorkId} {ChapterId}", workId, viewModel.ChapterId);
            }
        }
    }

    private async Task RefreshTabAsync(ProseViewModel viewModel)
    {
        await viewModel.RefreshAsync();

        string title = _storage
            .Entries(viewModel.WorkId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == viewModel.ChapterId)?.Title ?? viewModel.Title;

        Retitle(viewModel.WorkId, viewModel.ChapterId, title);
    }

    private void Dropped(string workId, WorkDoomed dropped)
    {
        foreach (string chapterId in dropped.For(WorkDomains.ChapterKey))
        {
            string id = TabId(workId, chapterId);

            if (_documents.Tabs.FirstOrDefault(tab => tab.Id == id) is not { } opened)
            {
                continue;
            }

            _open.Remove(id);
            _pendingRefresh.Remove(id);

            _documents.Close(opened);
        }
    }

    public static bool Opens(string domainKey)
    {
        return domainKey == WorkDomains.ChapterKey;
    }

    public static string TabId(string workId, string chapterId)
    {
        return string.Join(Separator, TabPrefix, workId, chapterId);
    }

    public async Task<DocumentTab?> OpenAsync(
        string workId,
        string chapterId,
        string title,
        CancellationToken token = default)
    {
        _dispatcher ??= Dispatcher.CurrentDispatcher;

        string id = TabId(workId, chapterId);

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

        _opening[id] = (workId, chapterId);

        try
        {
            ProseViewModel viewModel = new(_manuscript, _storage, _scope, _clock, _loggers.CreateLogger<ProseViewModel>())
            {
                Reshaped = _scope.Touch
            };

            string label = Label(workId, chapterId, title);

            await viewModel.OpenAsync(workId, chapterId, label, token);

            DocumentTab tab = _documents.Open(id, label, new ProsePage(viewModel));
            _open[id] = viewModel;

            if (_pendingRefresh.Remove(id))
            {
                await RefreshTabAsync(viewModel);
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

    public void Retitle(string workId, string chapterId, string title)
    {
        string id = TabId(workId, chapterId);
        string label = Label(workId, chapterId, title);

        if (_documents.Tabs.FirstOrDefault(tab => tab.Id == id) is { } opened)
        {
            opened.Title = label;
        }

        if (_open.TryGetValue(id, out ProseViewModel? editing))
        {
            editing.Title = label;
        }
    }

    private string Label(string workId, string chapterId, string title)
    {
        WorkIndexEntry? row = _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId);

        return WorkChapterLabel.Compose(
            chapterId,
            WorkChapterLabel.Number(chapterId, row?.Number ?? 0),
            title);
    }

    private void OnFlushing(DocumentTab? tab)
    {
        if (tab is null)
        {
            foreach (ProseViewModel opened in _open.Values)
            {
                opened.Flush();
            }

            return;
        }

        if (_open.Remove(tab.Id, out ProseViewModel? closing))
        {
            _pendingRefresh.Remove(tab.Id);
            closing.Flush();
        }
    }
}
