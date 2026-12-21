using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace TY.Framework.UI.Shell;

public interface ICloseGuard
{
    bool AllowsClose();
}

public interface IBusyRegistry
{
    IReadOnlyList<string> Busy { get; }

    IDisposable Enter(string label);
}

public sealed class BusyRegistry : IBusyRegistry
{
    private readonly ConcurrentDictionary<long, string> _entered = new();

    private long _next;

    public IReadOnlyList<string> Busy => [.. _entered.OrderBy(pair => pair.Key).Select(pair => pair.Value)];

    public IDisposable Enter(string label)
    {
        long ticket = Interlocked.Increment(ref _next);

        _entered[ticket] = label;

        return new Ticket(this, ticket);
    }

    private void Leave(long ticket)
    {
        _entered.TryRemove(ticket, out _);
    }

    private sealed class Ticket : IDisposable
    {
        private readonly BusyRegistry _registry;

        private readonly long _ticket;

        private bool _left;

        public Ticket(BusyRegistry registry, long ticket)
        {
            _registry = registry;
            _ticket = ticket;
        }

        public void Dispose()
        {
            if (_left)
            {
                return;
            }

            _left = true;

            _registry.Leave(_ticket);
        }
    }
}
