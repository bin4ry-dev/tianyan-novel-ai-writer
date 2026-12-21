using System;
using System.Collections.Generic;
using System.Threading;

namespace TY.Modules.Works;

public sealed class WorkScope
{
    private readonly List<Action<string?>> _listeners = [];

    private readonly List<Action<string, string>> _retitles = [];

    private readonly List<Action<string>> _touches = [];

    private readonly List<Action<string, WorkDoomed>> _drops = [];

    private readonly List<Action<string, string, IReadOnlyList<string>>> _writes = [];

    private readonly List<Action<string>> _retirements = [];

    private readonly object _admission = new();

    private readonly Dictionary<string, int> _holds = new(StringComparer.Ordinal);

    private readonly HashSet<string> _retiring = new(StringComparer.Ordinal);

    private bool _sealing;

    private readonly List<Action> _reopenings = [];

    public string? ActiveWorkId { get; private set; }

    public string ActiveTitle { get; private set; } = string.Empty;

    public IDisposable Hold(string workId)
    {
        return TryHold(workId) ?? throw new InvalidOperationException("作品已进入删除或还原状态，不能开始新任务");
    }

    public IDisposable? TryHold(string workId)
    {
        lock (_admission)
        {
            if (_sealing || _retiring.Contains(workId))
            {
                return null;
            }

            _holds[workId] = _holds.TryGetValue(workId, out int standing) ? standing + 1 : 1;
        }

        return new Ticket(() =>
        {
            lock (_admission)
            {
                if (!_holds.TryGetValue(workId, out int standing))
                {
                    return;
                }

                if (standing <= 1)
                {
                    _holds.Remove(workId);
                }
                else
                {
                    _holds[workId] = standing - 1;
                }
            }
        });
    }

    public IDisposable? TryHoldOperation()
    {
        return TryHold(string.Empty);
    }

    public bool Holds(string workId)
    {
        lock (_admission)
        {
            return _holds.ContainsKey(workId);
        }
    }

    public bool IsRetiring(string workId)
    {
        lock (_admission)
        {
            return _retiring.Contains(workId);
        }
    }

    public void Retire(string workId)
    {
        lock (_admission)
        {
            _retiring.Add(workId);
        }

        Retired(workId);
    }

    public bool TryRetire(string workId)
    {
        lock (_admission)
        {
            if (_sealing || _holds.ContainsKey(workId) || _retiring.Contains(workId))
            {
                return false;
            }

            _retiring.Add(workId);
        }

        Retired(workId);

        return true;
    }

    private void Retired(string workId)
    {
        if (ActiveWorkId == workId)
        {
            Clear();
        }

        Action<string>[] listeners;

        lock (_retirements)
        {
            listeners = [.. _retirements];
        }

        foreach (Action<string> listener in listeners)
        {
            listener(workId);
        }
    }

    public void Reinstate(string workId)
    {
        lock (_admission)
        {
            _retiring.Remove(workId);
        }
    }

    public IDisposable OnRetired(Action<string> listener)
    {
        lock (_retirements)
        {
            _retirements.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_retirements)
            {
                _retirements.Remove(listener);
            }
        });
    }

    public bool IsSealed
    {
        get
        {
            lock (_admission)
            {
                return _sealing;
            }
        }
    }

    public bool RetiringAny()
    {
        lock (_admission)
        {
            return _retiring.Count > 0;
        }
    }

    public bool HoldsAny()
    {
        lock (_admission)
        {
            return _holds.Count > 0;
        }
    }

    public bool TrySeal(IReadOnlyList<string> workIds, Action closeWrites)
    {
        lock (_admission)
        {
            if (_sealing || _holds.Count > 0 || _retiring.Count > 0)
            {
                return false;
            }

            closeWrites();
            _sealing = true;
        }

        Clear();

        Action<string>[] listeners;

        lock (_retirements)
        {
            listeners = [.. _retirements];
        }

        foreach (string workId in workIds)
        {
            foreach (Action<string> listener in listeners)
            {
                listener(workId);
            }
        }

        return true;
    }

    public void Unseal()
    {
        Unseal(static () => { });
    }

    public void Unseal(Action reopenWrites)
    {
        lock (_admission)
        {
            _sealing = false;
            reopenWrites();
        }

        Action[] listeners;

        lock (_reopenings)
        {
            listeners = [.. _reopenings];
        }

        foreach (Action listener in listeners)
        {
            listener();
        }
    }

    public IDisposable OnReopened(Action listener)
    {
        lock (_reopenings)
        {
            _reopenings.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_reopenings)
            {
                _reopenings.Remove(listener);
            }
        });
    }

    public bool Activate(string workId, string title)
    {
        lock (_admission)
        {
            if (_sealing || _retiring.Contains(workId))
            {
                return false;
            }

            if (ActiveWorkId == workId)
            {
                ActiveTitle = title;

                return false;
            }

            ActiveWorkId = workId;
            ActiveTitle = title;
        }

        Announce(workId);

        return true;
    }

    public void Retitle(string workId, string title)
    {
        if (ActiveWorkId == workId)
        {
            ActiveTitle = title;
        }

        Action<string, string>[] listeners;

        lock (_retitles)
        {
            listeners = [.. _retitles];
        }

        foreach (Action<string, string> listener in listeners)
        {
            listener(workId, title);
        }
    }

    public void Clear()
    {
        lock (_admission)
        {
            if (ActiveWorkId is null)
            {
                return;
            }

            ActiveWorkId = null;
            ActiveTitle = string.Empty;
        }

        Announce(null);
    }

    public IDisposable OnChanged(Action<string?> listener)
    {
        lock (_listeners)
        {
            _listeners.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_listeners)
            {
                _listeners.Remove(listener);
            }
        });
    }

    public IDisposable OnRetitled(Action<string, string> listener)
    {
        lock (_retitles)
        {
            _retitles.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_retitles)
            {
                _retitles.Remove(listener);
            }
        });
    }

    public void Touch(string workId)
    {
        Action<string>[] listeners;

        lock (_touches)
        {
            listeners = [.. _touches];
        }

        foreach (Action<string> listener in listeners)
        {
            listener(workId);
        }
    }

    public IDisposable OnTouched(Action<string> listener)
    {
        lock (_touches)
        {
            _touches.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_touches)
            {
                _touches.Remove(listener);
            }
        });
    }

    public void Drop(string workId, WorkDoomed dropped)
    {
        if (dropped.IsEmpty)
        {
            return;
        }

        Action<string, WorkDoomed>[] listeners;

        lock (_drops)
        {
            listeners = [.. _drops];
        }

        foreach (Action<string, WorkDoomed> listener in listeners)
        {
            listener(workId, dropped);
        }
    }

    public IDisposable OnDropped(Action<string, WorkDoomed> listener)
    {
        lock (_drops)
        {
            _drops.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_drops)
            {
                _drops.Remove(listener);
            }
        });
    }

    public IDisposable OnWritten(Action<string, string, IReadOnlyList<string>> listener)
    {
        lock (_writes)
        {
            _writes.Add(listener);
        }

        return new Ticket(() =>
        {
            lock (_writes)
            {
                _writes.Remove(listener);
            }
        });
    }

    public IReadOnlyList<Exception> Written(string workId, string domainKey, IReadOnlyList<string> entryIds)
    {
        if (entryIds.Count == 0)
        {
            return [];
        }

        Action<string, string, IReadOnlyList<string>>[] listeners;

        lock (_writes)
        {
            listeners = [.. _writes];
        }

        List<Exception> failures = [];

        foreach (Action<string, string, IReadOnlyList<string>> listener in listeners)
        {
            try
            {
                listener(workId, domainKey, entryIds);
            }
            catch (Exception failure)
            {
                failures.Add(failure);
            }
        }

        return failures;
    }

    private void Announce(string? workId)
    {
        Action<string?>[] listeners;

        lock (_listeners)
        {
            listeners = [.. _listeners];
        }

        foreach (Action<string?> listener in listeners)
        {
            listener(workId);
        }
    }

    private sealed class Ticket : IDisposable
    {
        private readonly Action _leave;

        private int _left;

        public Ticket(Action leave)
        {
            _leave = leave;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _left, 1) == 0)
            {
                _leave();
            }
        }
    }
}
