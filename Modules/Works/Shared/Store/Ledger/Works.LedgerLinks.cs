using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkLedgerLinks
{
    public static bool Mentions(WorkLedgerEntry entry, IReadOnlyList<WorkLedgerField> fields, string entityId)
    {
        for (int index = 0; index < fields.Count; index++)
        {
            if (Mentions(entry, fields[index].Key, entityId))
            {
                return true;
            }
        }

        return false;
    }

    public static bool Mentions(WorkLedgerEntry entry, string field, string entityId)
    {
        if (!entry.Fields.TryGetValue(field, out JsonElement value))
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return string.Equals(value.GetString(), entityId, StringComparison.Ordinal);
        }

        return value.ValueKind == JsonValueKind.Array
            && value.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String
                && string.Equals(item.GetString(), entityId, StringComparison.Ordinal));
    }

    public static bool Rewire(
        IEnumerable<WorkLedgerEntry> entries,
        IReadOnlyList<WorkLedgerField> fields,
        IReadOnlyDictionary<string, string> moved)
    {
        bool touched = false;

        foreach (WorkLedgerEntry entry in entries)
        {
            touched |= Rewire(entry, fields, moved);
        }

        return touched;
    }

    public static bool Rewire(
        WorkLedgerEntry entry,
        IReadOnlyList<WorkLedgerField> fields,
        IReadOnlyDictionary<string, string> moved)
    {
        bool touched = false;

        foreach (WorkLedgerField declared in fields)
        {
            string field = declared.Key;

            if (!entry.Fields.TryGetValue(field, out JsonElement value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                if (value.GetString() is { } single && moved.TryGetValue(single, out string? target))
                {
                    entry.Fields[field] = JsonValues.Of(target);
                    touched = true;
                }

                continue;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            string[] items =
            [
                .. value
                    .EnumerateArray()
                    .Select(item => item.ValueKind == JsonValueKind.String ? item.GetString() ?? string.Empty : string.Empty)
            ];

            if (!items.Any(moved.ContainsKey))
            {
                continue;
            }

            for (int index = 0; index < items.Length; index++)
            {
                if (moved.TryGetValue(items[index], out string? target))
                {
                    items[index] = target;
                }
            }

            entry.Fields[field] = JsonValues.Of(items);

            touched = true;
        }

        return touched;
    }
}
