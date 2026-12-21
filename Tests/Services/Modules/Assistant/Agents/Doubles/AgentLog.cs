using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed record AgentLogEntry(LogLevel Level, string Message, Exception? Failure, object?[] Values);

public sealed class AgentLog<T> : ILogger<T>
{
    private readonly object _gate = new();

    private readonly List<AgentLogEntry> _entries = [];

    public IReadOnlyList<AgentLogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        object?[] values = state is IEnumerable<KeyValuePair<string, object?>> fields
            ? [.. fields.Where(field => field.Key != "{OriginalFormat}").Select(field => field.Value)]
            : [];

        lock (_gate)
        {
            _entries.Add(new AgentLogEntry(logLevel, formatter(state, exception), exception, values));
        }
    }
}
