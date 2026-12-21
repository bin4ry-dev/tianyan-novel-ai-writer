using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Services.Modules.Assistant.Agents;

internal readonly record struct AgentHandleVersion(long Epoch, long Work);

internal sealed class AgentHandles(Action<string, AgentHandle> evicted) : IDisposable
{
    public const int IdleCapacity = 16;
    private readonly object _gate = new();
    private readonly Dictionary<string, AgentHandle> _handles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _holds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _versions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _released = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _discarded = new(StringComparer.Ordinal);
    private readonly HashSet<string> _releasedWorks = new(StringComparer.Ordinal);
    private readonly List<(string Key, AgentHandle Handle, bool Notify)> _retired = [];
    private long _used;
    private long _epoch;
    private string _current = string.Empty;
    private bool _closed;
    private int _releasing;
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task CloseAsync(CancellationToken token)
    {
        Dispose();

        return _drained.Task.WaitAsync(token);
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _handles.Count;
            }
        }
    }

    public AgentHandleVersion Version(string workId)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);

            return new(_epoch, _versions.GetValueOrDefault(workId));
        }
    }

    public IDisposable Hold(string workId)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            _holds[workId] = _holds.GetValueOrDefault(workId) + 1;
        }

        return new Lease(() =>
        {
            lock (_gate)
            {
                if (_holds[workId] == 1)
                {
                    _holds.Remove(workId);
                    Trim();
                }
                else
                {
                    _holds[workId]--;
                }
            }

            Drain();
        });
    }

    public bool TryGetValue(string key, [NotNullWhen(true)] out AgentHandle? handle)
    {
        lock (_gate)
        {
            if (!_handles.TryGetValue(key, out handle))
            {
                return false;
            }

            handle.LastUsed = ++_used;

            return true;
        }
    }

    public bool Put(string key, AgentHandle handle, AgentHandleVersion version)
    {
        lock (_gate)
        {
            if (_closed || version != new AgentHandleVersion(_epoch, _versions.GetValueOrDefault(handle.WorkId)))
            {
                return false;
            }

            if (_handles.TryGetValue(key, out AgentHandle? previous) && !ReferenceEquals(previous, handle))
            {
                _retired.Add((key, previous, false));
            }

            handle.LastUsed = ++_used;
            _handles[key] = handle;
            _released.Remove(key);
        }

        Drain();

        return true;
    }

    public void Select(string key)
    {
        lock (_gate)
        {
            int separator = key.IndexOf('|');

            if (separator >= 0)
            {
                _releasedWorks.Remove(key[..separator]);
            }

            _current = key;
            _released.Remove(key);
            Trim();
        }

        Drain();
    }

    public void Release(string workId, string? sessionKey, string? scopeId)
    {
        lock (_gate)
        {
            if (sessionKey is null)
            {
                _releasedWorks.Add(workId);

                if (_current.StartsWith(workId + "|", StringComparison.Ordinal))
                {
                    _current = string.Empty;
                }
            }
            else
            {
                string key = string.Concat(workId, "|", sessionKey, "|", scopeId ?? string.Empty);
                _discarded[key] = workId;

                if (_current == key)
                {
                    _current = string.Empty;
                }
            }

            foreach ((string key, AgentHandle handle) in _handles)
            {
                if (handle.WorkId == workId && (sessionKey is null || handle.SessionKey == sessionKey
                    && string.Equals(handle.ScopeId ?? string.Empty, scopeId ?? string.Empty, StringComparison.Ordinal)))
                {
                    _released.Add(key);

                    if (_current == key)
                    {
                        _current = string.Empty;
                    }
                }
            }

            Trim();
        }

        Drain();
    }

    public void Forget(string? workId = null)
    {
        lock (_gate)
        {
            Invalidate(workId);
        }

        Drain();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            _closed = true;
            Invalidate(null);
        }

        Drain();
    }

    private void Invalidate(string? workId)
    {
        if (workId is null)
        {
            _epoch++;
            _versions.Clear();
            _releasedWorks.Clear();
            _discarded.Clear();
        }
        else
        {
            _versions[workId] = _versions.GetValueOrDefault(workId) + 1;
            _releasedWorks.Remove(workId);

            foreach (string key in _discarded.Where(pair => pair.Value == workId).Select(pair => pair.Key).ToArray())
            {
                _discarded.Remove(key);
            }
        }

        foreach ((string key, AgentHandle handle) in _handles.ToArray())
        {
            if (workId is null || handle.WorkId == workId)
            {
                Remove(key, false);
            }
        }
    }

    private void Remove(string key, bool notify)
    {
        if (_handles.Remove(key, out AgentHandle? handle))
        {
            _retired.Add((key, handle, notify));
        }

        _released.Remove(key);

        if (_current == key)
        {
            _current = string.Empty;
        }
    }

    private void Trim()
    {
        if (_released.Count == 0
            && _releasedWorks.Count == 0
            && _discarded.Count == 0
            && _handles.Count <= IdleCapacity + (_handles.ContainsKey(_current) ? 1 : 0))
        {
            return;
        }

        foreach ((string key, string workId) in _discarded.ToArray())
        {
            if (!_holds.ContainsKey(workId))
            {
                Remove(key, true);
                _discarded.Remove(key);
            }
        }

        var idle = _handles.Where(pair => !_holds.ContainsKey(pair.Value.WorkId)
            && pair.Key != _current
            && pair.Value.Saved
            && pair.Value.Pending.IsEmpty
            && pair.Value.Dispatch?.Pending is null
            && pair.Value.Dispatch?.Scheduled != true
            && AgentInbound.Unanswered(pair.Value).Count == 0)
            .OrderByDescending(pair => pair.Value.LastUsed).ToArray();
        int retained = 0;

        foreach ((string key, AgentHandle handle) in idle)
        {
            if (_released.Contains(key) || _releasedWorks.Contains(handle.WorkId) || retained++ >= IdleCapacity)
            {
                Remove(key, true);
            }
        }

        foreach (string workId in _releasedWorks.ToArray())
        {
            if (!_holds.ContainsKey(workId) && !_handles.Values.Any(handle => handle.WorkId == workId))
            {
                _releasedWorks.Remove(workId);
            }
        }
    }

    private void Drain()
    {
        List<(string Key, AgentHandle Handle, bool Notify)>? ready = null;

        lock (_gate)
        {
            for (int index = _retired.Count - 1; index >= 0; index--)
            {
                var item = _retired[index];

                if (!_holds.ContainsKey(item.Handle.WorkId))
                {
                    (ready ??= []).Add(item);
                    _retired.RemoveAt(index);
                }
            }

            _releasing += ready?.Count ?? 0;
            Signal();
        }

        if (ready is null)
        {
            return;
        }

        foreach (var item in ready)
        {
            try
            {
                if (item.Notify)
                {
                    evicted(item.Key, item.Handle);
                }
            }
            finally
            {
                try
                {
                    item.Handle.Dispose();
                }
                finally
                {
                    lock (_gate)
                    {
                        _releasing--;
                        Signal();
                    }
                }
            }
        }
    }

    private void Signal()
    {
        if (_closed && _holds.Count == 0 && _retired.Count == 0 && _releasing == 0)
        {
            _drained.TrySetResult();
        }
    }

    private sealed class Lease(Action leave) : IDisposable
    {
        private Action? _leave = leave;

        public void Dispose()
        {
            Interlocked.Exchange(ref _leave, null)?.Invoke();
        }
    }
}
