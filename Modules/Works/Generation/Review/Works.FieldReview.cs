using System;
using System.Collections.Generic;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkFieldReview
{
    private readonly WorkDomainRow _domain;

    private readonly string _displayName;

    public WorkFieldReview(WorkDomainRow domain, string displayName)
    {
        _domain = domain;
        _displayName = displayName;
    }

    public AgentReview Run(AgentDomainCall call)
    {
        if (call.Revises)
        {
            return Revised(call);
        }

        bool sorted = WorkSchemas.Categorized(_domain.Key) && WorkCategories.Ambiguous(_domain.Key);

        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(_domain.Key, WorkFieldFill.Generated)];

        if (written.Count == 0 && !sorted)
        {
            return AgentReview.Clean;
        }

        List<string> missing = [];
        bool any = false;

        foreach (JsonElement item in WorkOutput.Produced(call.Generated))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            any = true;

            foreach (WorkFieldRow row in written)
            {
                if (!Satisfied(item, row) && !missing.Contains(row.Key, StringComparer.Ordinal))
                {
                    missing.Add(row.Key);
                }
            }

            if (sorted
                && WorkCategories.Match(_domain.Key, WorkOutput.Text(item, WorkArguments.Category)) is null
                && !missing.Contains(WorkArguments.Category, StringComparer.Ordinal))
            {
                missing.Add(WorkArguments.Category);
            }
        }

        if (!any)
        {
            return new AgentReview(
                false,
                [WorkLedgerRules.Issue(WorkLedgerRules.OutputShapeBroken, _displayName)]);
        }

        return missing.Count == 0
            ? AgentReview.Clean
            : new AgentReview(
                false,
                [WorkLedgerRules.Issue(WorkLedgerRules.FieldsMissing, string.Join("、", missing))]);
    }

    private AgentReview Revised(AgentDomainCall call)
    {
        bool patching = WorkSealing.Patching(call.Arguments);
        bool sorted = !patching && WorkSchemas.Categorized(_domain.Key) && WorkCategories.Ambiguous(_domain.Key);

        IReadOnlyList<WorkFieldRow> asked = patching
            ? Asked(call.Arguments)
            : [.. WorkFields.Filled(_domain.Key, WorkFieldFill.Generated)];

        List<string> missing = [];

        foreach (JsonElement item in WorkOutput.Produced(call.Generated))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (WorkOutput.Text(item, WorkArguments.Entry) is not { Length: > 0 }
                && !missing.Contains(WorkArguments.Entry, StringComparer.Ordinal))
            {
                missing.Add(WorkArguments.Entry);
            }

            foreach (WorkFieldRow row in asked)
            {
                if (!Satisfied(item, row) && !missing.Contains(row.Key, StringComparer.Ordinal))
                {
                    missing.Add(row.Key);
                }
            }

            if (sorted
                && WorkCategories.Match(_domain.Key, WorkOutput.Text(item, WorkArguments.Category)) is null
                && !missing.Contains(WorkArguments.Category, StringComparer.Ordinal))
            {
                missing.Add(WorkArguments.Category);
            }
        }

        return missing.Count == 0
            ? AgentReview.Clean
            : new AgentReview(
                false,
                [WorkLedgerRules.Issue(WorkLedgerRules.FieldsMissing, string.Join("、", missing))]);
    }

    private IReadOnlyList<WorkFieldRow> Asked(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(WorkArguments.Blanks, out JsonElement blanks)
            || blanks.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<WorkFieldRow> rows = [];

        foreach (JsonElement blank in blanks.EnumerateArray())
        {
            if (WorkOutput.Text(blank, WorkSealing.FieldArgument) is { Length: > 0 } key
                && WorkFields.Find(_domain.Key, key) is { } row
                && !rows.Contains(row))
            {
                rows.Add(row);
            }
        }

        return rows;
    }

    private static bool Satisfied(JsonElement item, WorkFieldRow row)
    {
        if (!item.TryGetProperty(row.Key, out JsonElement value))
        {
            return false;
        }

        return row.Kind switch
        {
            WorkFieldKind.Table => Rows(value, row),
            WorkFieldKind.Reference when row.Multiple => Many(value, row),
            WorkFieldKind.Reference => value.ValueKind == JsonValueKind.String,
            WorkFieldKind.Number => value.ValueKind == JsonValueKind.Number,
            _ => value.ValueKind == JsonValueKind.String && value.GetString()?.Trim().Length > 0
        };
    }

    private static bool Rows(JsonElement value, WorkFieldRow row)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        int count = 0;

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (WorkFieldRow child in row.Children)
            {
                if (!Satisfied(item, child))
                {
                    return false;
                }
            }

            count++;
        }

        return !row.NonEmpty || count > 0;
    }

    private static bool Many(JsonElement value, WorkFieldRow row)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        int count = 0;

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString()?.Trim().Length is not > 0)
            {
                return false;
            }

            count++;
        }

        return !row.NonEmpty || count > 0;
    }
}
