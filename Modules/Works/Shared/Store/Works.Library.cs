using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

public sealed record WorkItem(string Id, string Title, int Order)
{
    public bool Orphaned { get; init; }
}

public sealed class WorkLibrary
{
    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly IJsonStore _store;

    private readonly TimeProvider _clock;

    private readonly ILogger<WorkLibrary> _logger;

    private readonly object _gate = new();

    public WorkLibrary(
        WorkStorage storage,
        WorkScope scope,
        IJsonStore store,
        TimeProvider clock,
        ILogger<WorkLibrary> logger)
    {
        _storage = storage;
        _scope = scope;
        _store = store;
        _clock = clock;
        _logger = logger;
    }

    public async Task<IReadOnlyList<WorkItem>> ListAsync(CancellationToken token = default)
    {
        return await Task.Run(() => List(token), token);
    }

    public async Task<WorkItem> CreateAsync(CancellationToken token = default)
    {
        return await Task.Run(Create, token);
    }

    public async Task<bool> RenameAsync(string workId, string title, CancellationToken token = default)
    {
        return string.IsNullOrWhiteSpace(title)
            ? false
            : await Task.Run(() => Rename(workId, title.Trim()), token);
    }

    public async Task<bool> RemoveAsync(string workId, CancellationToken token = default)
    {
        return await Task.Run(() => Remove(workId), token);
    }

    public bool IsOrphaned(string workId)
    {
        return WorkIdentity.IsValid(workId, WorkIdentity.WorkPrefix) && _storage.ReadRecord(workId) is null;
    }

    private bool Remove(string workId)
    {
        lock (_gate)
        {
            string directory = _storage.Layout.WorkDirectory(workId);

            if (!Directory.Exists(directory))
            {
                return false;
            }

            _storage.Retire(workId);

            try
            {
                _store.Delete(_storage.Layout.WorkFile(workId));
                Directory.Delete(directory, true);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                _storage.Reinstate(workId);
                _storage.Forget(workId);
                _logger.LogWarning(failure, "作品 {WorkId} 没能完整删除", workId);

                return false;
            }

            Sweep(workId);
            _storage.Forget(workId);
            _logger.LogInformation("删掉作品 {WorkId}", workId);

            return true;
        }
    }

    private bool Sweep(string workId)
    {
        bool cleared = true;

        foreach (string directory in _storage.Layout.CachedDirectories(workId))
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                cleared = false;
                _logger.LogWarning(failure, "{WorkId} 的缓存没能清掉 {Directory}", workId, directory);
            }
        }

        return cleared;
    }

    private IReadOnlyList<WorkItem> List(CancellationToken token)
    {
        List<WorkItem> items = [];

        foreach (string id in _storage.WorkIds())
        {
            token.ThrowIfCancellationRequested();
            items.Add(Describe(id));
        }

        items.Sort(Compare);

        return items;
    }

    private WorkItem Create()
    {
        using IDisposable? operation = _scope.TryHoldOperation();

        if (operation is null)
        {
            throw new InvalidOperationException(WorksText.StatusRestoreBusy);
        }

        lock (_gate)
        {
            IReadOnlyList<string> existing = _storage.WorkIds();
            int number = WorkIdentity.VacantNumber(existing, WorkIdentity.WorkPrefix);
            string id = WorkIdentity.Compose(WorkIdentity.WorkPrefix, number);

            if (!Sweep(id))
            {
                throw new IOException("旧作品缓存未能清理，暂停使用该编号");
            }

            DateTimeOffset now = _clock.GetUtcNow();
            WorkRecord record = new()
            {
                Title = WorksText.DefaultWorkName(number),
                Order = existing.Count,
                CreatedAt = now,
                ModifiedAt = now
            };

            _storage.Forget(id);

            if (!_storage.CreateRecord(id, record))
            {
                throw new InvalidOperationException(WorksText.StatusRestoreBusy);
            }

            _scope.Reinstate(id);
            _logger.LogInformation("新建作品 {WorkId}", id);

            return new WorkItem(id, record.Title, record.Order);
        }
    }

    private bool Rename(string workId, string title)
    {
        using IDisposable? operation = _scope.TryHoldOperation();

        if (operation is null)
        {
            return false;
        }

        lock (_gate)
        {
            WorkRecord? stored = _storage.ReadRecord(workId);

            if (stored is null && !Directory.Exists(_storage.Layout.WorkDirectory(workId)))
            {
                _logger.LogWarning("作品 {WorkId} 不存在，改名放弃", workId);

                return false;
            }

            DateTimeOffset now = _clock.GetUtcNow();
            return _storage.WriteRecord(workId, new WorkRecord
            {
                Title = title,
                Order = stored?.Order ?? int.MaxValue,
                CreatedAt = stored?.CreatedAt ?? now,
                ModifiedAt = now
            });
        }
    }

    private WorkItem Describe(string id)
    {
        WorkRecord? record = _storage.ReadRecord(id);

        if (record is null)
        {
            _logger.LogWarning("作品 {WorkId} 缺少作品信息，列为待恢复", id);

            return new WorkItem(id, WorksText.OrphanedWorkName(id), int.MaxValue) { Orphaned = true };
        }

        WorkIdentity.TryParse(id, WorkIdentity.WorkPrefix, out int number);
        string title = string.IsNullOrWhiteSpace(record.Title) ? WorksText.DefaultWorkName(number) : record.Title;

        return new WorkItem(id, title, record.Order);
    }

    private static int Compare(WorkItem left, WorkItem right)
    {
        int byOrder = left.Order.CompareTo(right.Order);
        return byOrder != 0 ? byOrder : string.CompareOrdinal(left.Id, right.Id);
    }
}
