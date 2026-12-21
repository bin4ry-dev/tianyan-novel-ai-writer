using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkAgentState
{
    private readonly IGenerationScope _operations;

    public WorkAgentState(IGenerationScope operations, WorkStorage storage, WorkScope scope)
    {
        _operations = operations;
        storage.OnForget(workId => Complete(workId, null));
        scope.OnRetired(workId => Complete(workId, null));
    }

    public ConcurrentDictionary<(string Work, string Operation, string Entry), WorkReviewResult> Reviewed { get; } = new();

    public ConcurrentDictionary<(string Work, string Operation, string Entry), string> Kept { get; } = new();

    public ConcurrentDictionary<(string Work, string Operation, string Entry), IReadOnlyDictionary<string, JsonElement>> Seen { get; } = new();

    public (string Work, string Operation, string Entry) Key(string workId, string entryId)
    {
        return (workId, _operations.Current, entryId);
    }

    public void Complete(string workId, string? operationId)
    {
        Remove(Reviewed, workId, operationId);
        Remove(Kept, workId, operationId);
        Remove(Seen, workId, operationId);
    }

    private static void Remove<T>(
        ConcurrentDictionary<(string Work, string Operation, string Entry), T> table,
        string workId,
        string? operationId)
    {
        foreach (var key in table.Keys)
        {
            if (key.Work == workId && (operationId is null || key.Operation == operationId))
            {
                table.TryRemove(key, out _);
            }
        }
    }
}
