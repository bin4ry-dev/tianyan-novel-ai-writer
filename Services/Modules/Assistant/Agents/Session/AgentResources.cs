using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentResources(ILogger logger) : IDisposable
{
    private List<IDisposable>? _owned = [];

    public T Own<T>(T resource) where T : IDisposable
    {
        ObjectDisposedException.ThrowIf(_owned is null, this);
        _owned.Add(resource);

        return resource;
    }

    public T Replace<T>(IDisposable before, T after) where T : IDisposable
    {
        ObjectDisposedException.ThrowIf(_owned is null, this);
        int index = _owned.IndexOf(before);

        if (index < 0)
        {
            throw new InvalidOperationException("包装前的客户端不属于本次构建");
        }

        _owned[index] = after;

        return after;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _owned, null) is not { } resources)
        {
            return;
        }

        for (int index = resources.Count - 1; index >= 0; index--)
        {
            try
            {
                resources[index].Dispose();
            }
            catch (Exception failure)
            {
                logger.LogWarning(failure, "会话资源释放失败，继续处理其余资源");
            }
        }
    }
}
