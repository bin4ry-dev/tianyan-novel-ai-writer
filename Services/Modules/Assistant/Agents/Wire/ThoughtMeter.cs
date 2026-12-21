using System;
using System.Collections.Generic;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class ThoughtMeter
{
    private readonly TimeProvider _clock;

    private readonly Dictionary<string, int> _seconds = new(StringComparer.Ordinal);

    private DateTimeOffset _since;

    private DateTimeOffset _openStart;

    private string _openId = string.Empty;

    private bool _open;

    public ThoughtMeter(TimeProvider clock)
    {
        _clock = clock;
        _since = clock.GetUtcNow();
    }

    public IReadOnlyDictionary<string, int> Seconds => _seconds;

    public int? Observe(string messageId, bool reasoning, bool acted, bool settled)
    {
        if (reasoning && !_open && messageId.Length > 0)
        {
            _open = true;
            _openId = messageId;
            _openStart = _since;
        }

        int? closed = null;

        if (acted && _open)
        {
            closed = Seal();
        }

        if (acted || settled)
        {
            _since = _clock.GetUtcNow();
        }

        return closed;
    }

    public int? Finish()
    {
        return _open ? Seal() : null;
    }

    private int Seal()
    {
        int seconds = (int)Math.Round(
            (_clock.GetUtcNow() - _openStart).TotalSeconds,
            MidpointRounding.AwayFromZero);

        _seconds[_openId] = _seconds.TryGetValue(_openId, out int prior) ? prior + seconds : seconds;

        _open = false;
        _openId = string.Empty;

        return seconds;
    }
}
