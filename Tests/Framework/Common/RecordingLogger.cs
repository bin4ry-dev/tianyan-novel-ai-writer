using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;

namespace TY.Tests.Framework.Common;

public sealed class RecordingLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = new();

    public List<int> Threads { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull
    {
        return null;
    }

    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
        Threads.Add(Environment.CurrentManagedThreadId);
    }
}
