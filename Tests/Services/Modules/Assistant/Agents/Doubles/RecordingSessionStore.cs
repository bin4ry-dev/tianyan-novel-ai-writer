using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class RecordingSessionStore : IAgentSessionStore
{
    private readonly ConcurrentDictionary<string, string> _states = new(StringComparer.Ordinal);

    public List<string> Writes { get; } = [];

    public List<int> ReadThreads { get; } = [];

    public List<int> WriteThreads { get; } = [];

    public List<string> Deletes { get; } = [];

    public List<string> Broken { get; } = [];

    public ManualResetEventSlim? Entered { get; init; }

    public ManualResetEventSlim? Release { get; init; }

    public bool FailWrites { get; set; }

    public int Count => _states.Count;

    public string? Raw(string workId, string sessionKey, string? scopeId)
    {
        return _states.TryGetValue(Key(workId, sessionKey, scopeId), out string? body) ? body : null;
    }

    public ValueTask<JsonElement?> ReadAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        ReadThreads.Add(Environment.CurrentManagedThreadId);

        Entered?.Set();
        Release?.Wait(TimeSpan.FromSeconds(5));

        if (!_states.TryGetValue(Key(workId, sessionKey, scopeId), out string? body))
        {
            return ValueTask.FromResult<JsonElement?>(null);
        }

        using JsonDocument document = JsonDocument.Parse(body);

        return ValueTask.FromResult<JsonElement?>(document.RootElement.Clone());
    }

    public ValueTask WriteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        JsonElement state,
        CancellationToken token)
    {
        if (FailWrites)
        {
            throw new System.IO.IOException("测试用会话写入失败");
        }

        string key = Key(workId, sessionKey, scopeId);

        _states[key] = state.GetRawText();
        Writes.Add(key);
        WriteThreads.Add(Environment.CurrentManagedThreadId);

        return ValueTask.CompletedTask;
    }

    public ValueTask DeleteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        string key = Key(workId, sessionKey, scopeId);

        _states.TryRemove(key, out _);
        Deletes.Add(key);

        return ValueTask.CompletedTask;
    }

    public Dictionary<string, List<GenerationMessage>> Salvage { get; } = new(StringComparer.Ordinal);

    public ValueTask<IReadOnlyList<GenerationMessage>> BrokeAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        string key = Key(workId, sessionKey, scopeId);

        _states.TryRemove(key, out _);
        Broken.Add(key);

        return ValueTask.FromResult<IReadOnlyList<GenerationMessage>>(
            Salvage.TryGetValue(sessionKey, out List<GenerationMessage>? kept) ? [.. kept] : []);
    }

    public ValueTask DeleteAllAsync(string workId, CancellationToken token)
    {
        Purged.Add(workId);

        foreach (string key in _states.Keys)
        {
            string[] parts = key.Split('|');

            if (parts.Length == 3 && parts[0] == workId)
            {
                _states.TryRemove(key, out _);
                Deletes.Add(key);
            }
        }

        return ValueTask.CompletedTask;
    }

    public List<string> Purged { get; } = [];

    public static string Key(string workId, string sessionKey, string? scopeId)
    {
        return string.Concat(workId, "|", sessionKey, "|", scopeId ?? string.Empty);
    }
}
