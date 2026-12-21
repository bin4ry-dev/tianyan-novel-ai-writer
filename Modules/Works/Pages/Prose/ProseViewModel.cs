using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public sealed partial class ProseViewModel : ObservableObject
{
    public const int IdleSeconds = 3;

    public const int UndoDepth = 200;

    public const int CountWindowMilliseconds = 300;

    private readonly WorkManuscript _manuscript;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly TimeProvider _clock;

    private readonly ILogger<ProseViewModel> _logger;

    private DateTimeOffset _touched;

    private DateTimeOffset _counted;

    private int _words;

    private bool _loading;

    private bool _isSaving;

    private bool _isRefreshing;

    private bool _refreshPending;

    private long _editVersion;

    private PendingSave? _pendingSave;

    private SynchronizationContext? _refreshContext;

    public ProseViewModel(
        WorkManuscript manuscript,
        WorkStorage storage,
        WorkScope scope,
        TimeProvider clock,
        ILogger<ProseViewModel> logger)
    {
        _manuscript = manuscript;
        _storage = storage;
        _scope = scope;
        _clock = clock;
        _logger = logger;
        _touched = clock.GetUtcNow();
        _counted = _touched;
    }

    public Action<string>? Reshaped { get; init; }

    public string WorkId { get; private set; } = string.Empty;

    public string ChapterId { get; private set; } = string.Empty;

    public int Words => _words;

    public string Counted => WorksText.SummaryWords(_words);

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _body = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isDirty;

    [ObservableProperty]
    private string _status = string.Empty;

    private string? _identity;

    public async Task OpenAsync(
        string workId,
        string chapterId,
        string title,
        CancellationToken token = default)
    {
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        WorkId = workId;
        ChapterId = chapterId;
        _refreshContext ??= SynchronizationContext.Current;
        Title = title;

        _loading = true;

        try
        {
            _identity = await Task.Run(() => _manuscript.Identity(workId, chapterId), token);
            Body = await _manuscript.ReadAsync(workId, chapterId, token);
        }
        finally
        {
            _loading = false;
        }

        Recount();

        IsDirty = false;
        Status = string.Empty;
        _refreshPending = false;
    }

    [RelayCommand]
    public async Task RefreshAsync(CancellationToken token = default)
    {
        if (ChapterId.Length == 0)
        {
            return;
        }

        string workId = WorkId;
        string chapterId = ChapterId;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        _refreshPending = true;

        if (_isSaving || _isRefreshing || IsDirty)
        {
            return;
        }

        _isRefreshing = true;

        try
        {
            while (_refreshPending && !_isSaving && !IsDirty)
            {
                _refreshPending = false;

                string body = await _manuscript.ReadAsync(workId, chapterId, token);

                if (_refreshPending)
                {
                    continue;
                }

                if (workId != WorkId || chapterId != ChapterId)
                {
                    return;
                }

                if (_isSaving || IsDirty)
                {
                    _refreshPending = true;

                    break;
                }

                _loading = true;

                try
                {
                    Body = body;
                }
                finally
                {
                    _loading = false;
                }

                Recount();
                IsDirty = false;
                Status = string.Empty;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
        {
            _refreshPending = false;
            _logger.LogWarning(failure, "正文刷新失败：{WorkId} {ChapterId}", WorkId, ChapterId);
            Status = WorksText.StatusProseRefreshFailed;
        }
        finally
        {
            _isRefreshing = false;

            if (_refreshPending && !_isSaving && !IsDirty)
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

    public async Task<bool> FlushAsync(bool now, CancellationToken token = default)
    {
        if (!Ready(now))
        {
            return false;
        }

        string workId = WorkId;
        string chapterId = ChapterId;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return false;
        }

        if (!Known(workId, chapterId))
        {
            Refuse(workId, chapterId);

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

            bool shown = Shown(workId, chapterId);
            long editVersion = _editVersion;
            string body = Body;
            string? identity = _identity;
            Task<bool> writing = Task.Run(() => _manuscript.TryWrite(workId, chapterId, body, identity), token);
            PendingSave pending = new(workId, chapterId, shown, editVersion, writing);
            _pendingSave = pending;
            saved = Apply(pending, await writing);

            if (!saved)
            {
                return false;
            }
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

        if (saved && (_refreshPending || _isRefreshing))
        {
            _refreshPending = true;
            await RefreshAsync(CancellationToken.None);
        }

        return saved;
    }

    private bool Apply(PendingSave pending, bool saved)
    {
        if (pending.Applied)
        {
            return saved;
        }

        pending.Applied = true;

        if (ReferenceEquals(_pendingSave, pending))
        {
            _pendingSave = null;
        }

        if (WorkId != pending.WorkId || ChapterId != pending.ChapterId)
        {
            return false;
        }

        if (!saved)
        {
            Refuse(pending.WorkId, pending.ChapterId);

            return false;
        }

        Settle(pending.Shown, pending.WorkId, pending.ChapterId, pending.Version);

        return true;
    }

    private sealed record PendingSave(string WorkId, string ChapterId, bool Shown, long Version, Task<bool> Writing)
    {
        public bool Applied { get; set; }
    }

    public bool Flush()
    {
        if (_pendingSave is { Applied: false } pending)
        {
            bool written = pending.Writing.GetAwaiter().GetResult();
            Apply(pending, written);
            _isSaving = false;
        }

        if (!Ready(true))
        {
            return false;
        }

        string workId = WorkId;
        string chapterId = ChapterId;
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return false;
        }

        if (!Known(workId, chapterId))
        {
            Refuse(workId, chapterId);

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

            bool shown = Shown(workId, chapterId);

            if (!_manuscript.TryWrite(workId, chapterId, Body, _identity))
            {
                Refuse(workId, chapterId);

                return false;
            }

            if (WorkId != workId || ChapterId != chapterId)
            {
                return false;
            }

            Settle(shown, workId, chapterId, _editVersion);
            saved = true;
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

        if (saved && (_refreshPending || _isRefreshing))
        {
            _refreshPending = true;
            RefreshCommand.Execute(null);
        }

        return saved;
    }

    private bool Ready(bool now)
    {
        if (!IsDirty || _isSaving)
        {
            return false;
        }

        if (!now && (_clock.GetUtcNow() - _touched).TotalSeconds < IdleSeconds)
        {
            return false;
        }

        return true;
    }

    private void Refuse(string workId, string chapterId)
    {
        _logger.LogWarning("正文没能写进去：{WorkId} {ChapterId}", workId, chapterId);

        Status = WorksText.StatusProseNoChapter;
    }

    private void Settle(bool shown, string workId, string chapterId, long editVersion)
    {
        Recount();

        IsDirty = editVersion != _editVersion;
        Status = IsDirty
            ? FormText.StatusUnsaved
            : _manuscript.Standing(workId, chapterId) == WorkLedgerStanding.Stale
                ? WorksText.StatusProseStale
                : FormText.StatusSaved;

        if (Shown(workId, chapterId) != shown)
        {
            Reshaped?.Invoke(workId);
        }
    }

    private bool Shown(string workId, string chapterId)
    {
        return _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId) is { } row
            && WorkTreeBuilder.Written(row);
    }

    [RelayCommand(CanExecute = nameof(IsDirty))]
    private async Task SaveAsync(CancellationToken token)
    {
        await FlushAsync(true, token);
    }

    [RelayCommand]
    private async Task IdleAsync(CancellationToken token)
    {
        Recount();

        await FlushAsync(false, token);
    }

    private bool Known(string workId, string chapterId)
    {
        return _storage.Entries(workId, WorkDomains.ChapterKey).Any(entry => entry.Id == chapterId);
    }

    private void Recount()
    {
        _counted = _clock.GetUtcNow();

        int words = WorkManuscript.Words(Body);

        if (words == _words)
        {
            return;
        }

        _words = words;

        OnPropertyChanged(nameof(Words));
        OnPropertyChanged(nameof(Counted));
    }

    partial void OnBodyChanged(string value)
    {
        if (_loading)
        {
            return;
        }

        _touched = _clock.GetUtcNow();
        _editVersion++;

        IsDirty = true;
        Status = FormText.StatusUnsaved;

        if ((_touched - _counted).TotalMilliseconds >= CountWindowMilliseconds)
        {
            Recount();
        }
    }
}
