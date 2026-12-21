using System;
using System.Threading;
using System.Threading.Tasks;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentIdle : IAsyncDisposable
{
    private readonly ModelIdlePolicy _policy;

    private readonly TimeProvider _clock;

    private readonly Action<TimeSpan> _waited;

    private readonly ITimer _timer;

    private long _last;

    private int _warned;

    public AgentIdle(ModelIdlePolicy policy, TimeProvider clock, Action<TimeSpan> waited)
    {
        _policy = policy;
        _clock = clock;
        _waited = waited;
        _last = clock.GetTimestamp();
        _timer = clock.CreateTimer(_ => Check(), null, policy.Tick, policy.Tick);
    }

    public void Touch()
    {
        Interlocked.Exchange(ref _last, _clock.GetTimestamp());
        Volatile.Write(ref _warned, 0);
    }

    private void Check()
    {
        TimeSpan quiet = _clock.GetElapsedTime(Interlocked.Read(ref _last));

        if (quiet >= _policy.Patience && Interlocked.Exchange(ref _warned, 1) == 0)
        {
            _waited(quiet);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _timer.DisposeAsync();
    }
}
