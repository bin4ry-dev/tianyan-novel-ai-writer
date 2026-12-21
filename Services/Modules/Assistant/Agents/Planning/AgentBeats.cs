using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Agents.AI;

namespace TY.Services.Modules.Assistant.Agents;

public readonly record struct AgentArrival(AgentResponseUpdate? Current, DomainBeat? Beat, bool Cancelled);

public sealed class AgentBeats : IAsyncDisposable
{
    private readonly DomainSink _sink;

    private readonly Channel<DomainBeat> _beats = Channel.CreateUnbounded<DomainBeat>(
        new UnboundedChannelOptions { SingleReader = true });

    private Task<bool>? _pending;

    private Task<bool>? _waiting;

    private CancellationToken _waitingFor;

    private bool _closed;

    public AgentBeats(DomainSink sink)
    {
        _sink = sink;

        _sink.Beating += Heard;
    }

    public async Task<AgentArrival> NextAsync(
        IAsyncEnumerator<AgentResponseUpdate> updates,
        CancellationToken token)
    {
        try
        {
            _pending ??= updates.MoveNextAsync().AsTask();

            if (await Raced(_pending, token) is { } beat)
            {
                return new AgentArrival(null, beat, false);
            }

            bool moved = await _pending;

            _pending = null;

            return new AgentArrival(moved ? updates.Current : null, null, false);
        }
        catch (OperationCanceledException)
        {
            _pending = null;

            return new AgentArrival(null, null, true);
        }
    }

    public async IAsyncEnumerable<DomainBeat> AlongsideAsync(
        Task running,
        [EnumeratorCancellation] CancellationToken token)
    {
        while (!running.IsCompleted && !token.IsCancellationRequested)
        {
            if (await AheadAsync(running, token) is { } ahead)
            {
                yield return ahead;
            }
        }

        await Task.WhenAny(running);

        while (_beats.Reader.TryRead(out DomainBeat? trailing))
        {
            yield return trailing;
        }
    }

    public async Task<DomainBeat?> AheadAsync(Task running, CancellationToken token)
    {
        try
        {
            return await Raced(running, token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<DomainBeat?> Raced(Task running, CancellationToken token)
    {
        if (!running.IsCompleted && !_beats.Reader.TryPeek(out _))
        {
            await Task.WhenAny(running, Waiting(token));
        }

        return _beats.Reader.TryRead(out DomainBeat? beat) ? beat : null;
    }

    private Task<bool> Waiting(CancellationToken token)
    {
        if (_waiting is { IsCompleted: false } standing && _waitingFor == token)
        {
            return standing;
        }

        _waitingFor = token;
        _waiting = _beats.Reader.WaitToReadAsync(token).AsTask();

        return _waiting;
    }

    public IReadOnlyList<DomainBeat> Close()
    {
        if (!_closed)
        {
            _closed = true;

            _sink.Beating -= Heard;
            _beats.Writer.TryComplete();
            _waiting = null;
        }

        List<DomainBeat> trailing = [];

        while (_beats.Reader.TryRead(out DomainBeat? beat))
        {
            trailing.Add(beat);
        }

        return trailing;
    }

    public async ValueTask DisposeAsync()
    {
        Close();

        if (_pending is not { } pending)
        {
            return;
        }

        _pending = null;

        await Task.WhenAny(pending);

        if (pending.IsFaulted && pending.Exception?.InnerException is not OperationCanceledException)
        {
            await pending;
        }
    }

    private void Heard(DomainBeat beat)
    {
        _beats.Writer.TryWrite(beat);
    }
}
