using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Works;

public sealed class SheetRevisions
{
    private readonly WorkRevisions _revisions;

    private readonly WorkScope _scope;

    private readonly ILogger _logger;

    public SheetRevisions(WorkRevisions revisions, WorkScope scope, ILogger logger)
    {
        _revisions = revisions;
        _scope = scope;
        _logger = logger;
    }

    public Task<bool> Pending { get; private set; } = Task.FromResult(true);

    public Task<bool> Queue(
        string workId,
        string domainKey,
        string entryId,
        Task<WorkIndexEntry?>? written = null)
    {
        IDisposable? hold = _scope.TryHold(workId);

        Task<bool> before = Pending;

        if (hold is null)
        {
            _logger.LogWarning("作品已在删除或还原，不能标记下游：{DomainKey} {EntryId}", domainKey, entryId);
        }

        return Pending = Task.Run(async () =>
        {
            using (hold)
            {
                await before.ConfigureAwait(false);

                if (hold is null)
                {
                    return false;
                }

                try
                {
                    if (written is not null && await written.ConfigureAwait(false) is null)
                    {
                        return true;
                    }

                    _revisions.MarkDownstream(workId, domainKey, entryId, CancellationToken.None);

                    return true;
                }
                catch (OperationCanceledException) when (written?.IsCanceled == true)
                {
                    return true;
                }
                catch (Exception failure)
                {
                    _logger.LogWarning(failure, "条目已保存，但下游待复查标记失败：{DomainKey} {EntryId}", domainKey, entryId);

                    return false;
                }
            }
        });
    }
}
