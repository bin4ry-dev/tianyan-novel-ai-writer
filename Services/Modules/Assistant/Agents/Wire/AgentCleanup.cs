using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentCleanup(ILogger? logger)
{
    private Exception? _primary;
    private List<Exception>? _failures;

    public void Failed(Exception failure)
    {
        _primary ??= failure;
    }

    public async ValueTask AttemptAsync(Func<ValueTask> action)
    {
        try
        {
            await action().ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            Record(failure);
        }
    }

    public async ValueTask WaitAsync(Task pending, CancellationToken stopped)
    {
        await Task.WhenAny(pending).ConfigureAwait(false);

        if (pending.IsFaulted)
        {
            foreach (Exception failure in pending.Exception!.Flatten().InnerExceptions)
            {
                if (failure is not OperationCanceledException || !stopped.IsCancellationRequested)
                {
                    Record(failure);
                }
            }
        }
        else if (pending.IsCanceled && !stopped.IsCancellationRequested)
        {
            Record(new TaskCanceledException(pending));
        }
    }

    private void Record(Exception failure)
    {
        (_failures ??= []).Add(failure);
    }

    public void Finish()
    {
        if (_failures is not { Count: > 0 } failures)
        {
            return;
        }

        if (_primary is not null)
        {
            if (_primary.Data["TY.Agents.Cleanup"] is AggregateException earlier)
            {
                failures.InsertRange(0, earlier.InnerExceptions);
            }

            _primary.Data["TY.Agents.Cleanup"] = new AggregateException(failures);

            foreach (Exception failure in failures)
            {
                logger?.LogWarning(failure, "生成收尾发生附加异常，保留原始业务异常");
            }

            return;
        }

        if (failures.Count == 1)
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        throw new AggregateException("生成收尾的多个步骤失败", failures);
    }
}
