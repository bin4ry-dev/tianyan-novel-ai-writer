using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkDedup
{
    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    private readonly WorkEntityVectors _vectors;

    public WorkDedup(WorkDomainRow domain, WorkStorage storage, WorkEntityVectors vectors)
    {
        _domain = domain;
        _storage = storage;
        _vectors = vectors;
    }

    public IReadOnlyList<AgentIssue> Run(AgentDomainCall call)
    {
        if (!_domain.HasIndex)
        {
            return [];
        }

        List<JsonElement> produced = [.. WorkOutput.Produced(call.Generated)];

        if (produced.Count == 0)
        {
            return [];
        }

        string? editing = Editing(call.Arguments);
        Dictionary<string, HashSet<string>> existing = new(StringComparer.OrdinalIgnoreCase);

        foreach (WorkIndexEntry entry in _storage.Entries(call.WorkId, _domain.Key))
        {
            if (editing is { Length: > 0 } self && string.Equals(entry.Id, self, StringComparison.Ordinal))
            {
                continue;
            }

            if (Normalize(entry.Title) is not { Length: > 0 } name)
            {
                continue;
            }

            if (!existing.TryGetValue(name, out HashSet<string>? ids))
            {
                ids = new HashSet<string>(StringComparer.Ordinal);
                existing[name] = ids;
            }

            ids.Add(entry.Id);
        }

        HashSet<string> batch = new(StringComparer.OrdinalIgnoreCase);
        List<AgentIssue> issues = [];

        foreach (JsonElement item in produced)
        {
            string title = WorkOutput.Text(item, WorkArguments.Title) ?? string.Empty;
            string name = Normalize(title);

            if (name.Length == 0)
            {
                continue;
            }

            string own = WorkOutput.Text(item, WorkArguments.Entry) ?? string.Empty;

            bool taken = existing.TryGetValue(name, out HashSet<string>? holders)
                && holders.Any(id => !string.Equals(id, own, StringComparison.Ordinal));

            if (taken || !batch.Add(name))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.SiblingDuplicate, title));
            }
        }

        return issues;
    }

    public async Task<IReadOnlyList<AgentIssue>> VectorAsync(AgentDomainCall call, CancellationToken token)
    {
        if (!_domain.HasIndex || !WorkEntityProjection.Covers(_domain.Key))
        {
            return [];
        }

        List<JsonElement> produced = [.. WorkOutput.Produced(call.Generated)];

        if (produced.Count == 0)
        {
            return [];
        }

        string? editing = Editing(call.Arguments);
        List<AgentIssue> issues = [];

        foreach (JsonElement item in produced)
        {
            string title = WorkOutput.Text(item, WorkArguments.Title) ?? string.Empty;
            string text = WorkEntityProjection.Text(_domain.Key, title, Fields(item));

            if (text.Length == 0)
            {
                continue;
            }

            string? own = WorkOutput.Text(item, WorkArguments.Entry) ?? editing;

            float score = await _vectors.NearestAsync(call.WorkId, _domain.Key, text, own, token);

            if (score >= WorkLedgerThresholds.DuplicateSimilarity)
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.SiblingDuplicate, title));
            }
        }

        return issues;
    }

    private static IReadOnlyDictionary<string, JsonElement> Fields(JsonElement item)
    {
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        if (item.ValueKind != JsonValueKind.Object)
        {
            return fields;
        }

        foreach (JsonProperty property in item.EnumerateObject())
        {
            fields[property.Name] = property.Value;
        }

        return fields;
    }

    private static string? Editing(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Entry, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
    }

    private static string Normalize(string title)
    {
        string trimmed = title.Trim();
        int open = trimmed.IndexOfAny(['（', '(']);

        return open > 0 ? trimmed[..open].Trim() : trimmed;
    }
}
