using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkReferenceReview
{
    private readonly WorkDomainRow _domain;

    private readonly WorkReferenceResolver _resolver;

    public WorkReferenceReview(WorkDomainRow domain, WorkReferenceCanon canon)
        : this(domain, canon.Resolver)
    {
    }

    public WorkReferenceReview(WorkDomainRow domain, WorkReferenceResolver resolver)
    {
        _domain = domain;
        _resolver = resolver;
    }

    public IReadOnlyList<AgentIssue> Run(AgentDomainCall call)
    {
        IReadOnlyList<WorkFieldRow> fields = [.. WorkFields.For(_domain.Key).Where(Carries)];

        if (fields.Count == 0)
        {
            return [];
        }

        List<JsonElement> produced = [.. WorkOutput.Produced(call.Generated)];

        if (produced.Count == 0)
        {
            return [];
        }

        HashSet<string> batch = new(StringComparer.Ordinal);

        foreach (JsonElement item in produced)
        {
            if (WorkOutput.Text(item, WorkArguments.Title) is { Length: > 0 } title)
            {
                batch.Add(title);
            }
        }

        List<AgentIssue> issues = [];
        WorkReferenceResolver resolver = _resolver.ForBatch();

        foreach (JsonElement item in produced)
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string owner = WorkOutput.Text(item, WorkArguments.Title) is { Length: > 0 } named
                ? named
                : _domain.Name;

            foreach (WorkFieldRow field in fields)
            {
                if (field.Kind == WorkFieldKind.Reference)
                {
                    Check(resolver, call.WorkId, owner, field, item, batch, issues);

                    continue;
                }

                foreach (JsonElement row in Table(item, field.Key))
                {
                    foreach (WorkFieldRow child in field.Children)
                    {
                        if (child.Kind == WorkFieldKind.Reference)
                        {
                            Check(resolver, call.WorkId, owner, child, row, batch, issues);
                        }
                    }
                }
            }
        }

        return issues;
    }

    private void Check(
        WorkReferenceResolver resolver,
        string workId,
        string owner,
        WorkFieldRow field,
        JsonElement holder,
        IReadOnlySet<string> batch,
        List<AgentIssue> issues)
    {
        if (field.ReferenceDomainKey is not { Length: > 0 } refDomain
            || holder.ValueKind != JsonValueKind.Object
            || !holder.TryGetProperty(field.Key, out JsonElement value))
        {
            return;
        }

        bool self = string.Equals(refDomain, _domain.Key, StringComparison.Ordinal);

        foreach (string reference in Values(value))
        {
            WorkReferenceVerdict verdict = resolver.Resolve(workId, refDomain, reference, self, batch);

            if (verdict.Resolved)
            {
                continue;
            }

            issues.Add(Issue(owner, field, reference, verdict));
        }
    }

    private static AgentIssue Issue(
        string owner,
        WorkFieldRow field,
        string reference,
        WorkReferenceVerdict verdict)
    {
        return verdict.Kind switch
        {
            WorkReferenceKind.DomainMismatch => WorkLedgerRules.Issue(
                WorkLedgerRules.ReferenceDomainMismatch,
                owner,
                field.Name,
                verdict.Id,
                verdict.Detail),

            WorkReferenceKind.Contained => WorkLedgerRules.Issue(
                WorkLedgerRules.ReferenceProse,
                owner,
                field.Name,
                verdict.Detail),

            WorkReferenceKind.Packed => WorkLedgerRules.Issue(
                WorkLedgerRules.ReferencePacked,
                owner,
                field.Name,
                verdict.Detail),

            WorkReferenceKind.Ambiguous => WorkLedgerRules.Issue(
                WorkLedgerRules.ReferenceAmbiguous,
                owner,
                field.Name,
                verdict.Detail),

            _ => WorkLedgerRules.Issue(WorkLedgerRules.ReferenceDangling, owner, reference)
        };
    }

    private static bool Carries(WorkFieldRow field)
    {
        return field.Kind == WorkFieldKind.Reference
            || (field.Kind == WorkFieldKind.Table
                && field.Children.Any(child => child.Kind == WorkFieldKind.Reference));
    }

    private static IReadOnlyList<string> Values(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() is { Length: > 0 } single ? [single] : [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)
                .Where(text => text.Length > 0)
        ];
    }

    private static IReadOnlyList<JsonElement> Table(JsonElement holder, string key)
    {
        if (holder.ValueKind != JsonValueKind.Object
            || !holder.TryGetProperty(key, out JsonElement value)
            || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object)];
    }
}
