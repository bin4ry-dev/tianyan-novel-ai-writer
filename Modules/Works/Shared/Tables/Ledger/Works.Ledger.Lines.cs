using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TY.Modules.Works;

public static class WorkLedgerLines
{
    public static string Line(
        WorkLedgerEntry entry,
        WorkLedgerRow partition,
        IReadOnlyDictionary<string, string> names,
        int ceiling,
        bool slim = false)
    {
        string? anchor = WorkLedger.Anchor(partition.Key);
        string entity = anchor is null ? string.Empty : WorkLedgerStore.Text(entry, anchor);
        string? alias = anchor is null ? null : partition.Fields.FirstOrDefault(field => field.Key == anchor)?.NameKey;
        bool known = names.TryGetValue(entity, out string? name);
        WorkLedgerField? ladder = slim ? WorkLedger.Ladder(partition.Key) : null;

        StringBuilder line = new();

        if (entity.Length > 0)
        {
            line.Append(known ? name : entity);
            line.Append('（');
            line.Append(entity);
            line.Append('）');
        }

        foreach (WorkLedgerField field in partition.Fields)
        {
            if (field.Key == anchor
                || (slim && field != ladder && !field.Momentary)
                || (field.Key == alias && known && Same(entry, field.Key, name)))
            {
                continue;
            }

            if (!entry.Fields.TryGetValue(field.Key, out JsonElement value)
                || Text(value) is not { Length: > 0 } text)
            {
                continue;
            }

            line.Append(' ');
            line.Append(field.Key);
            line.Append('=');
            line.Append(text.Length <= ceiling ? text : text[..ceiling]);
        }

        return line.ToString();
    }

    public static string Text(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
            JsonValueKind.Array => string.Join(
                "、",
                value.EnumerateArray().Select(Text).Where(text => text.Length > 0)),
            JsonValueKind.Object => Pairs(value),
            _ => string.Empty
        };
    }

    private static string Pairs(JsonElement value)
    {
        List<string> pairs = [];

        foreach (JsonProperty property in value.EnumerateObject())
        {
            if (Text(property.Value) is { Length: > 0 } text)
            {
                pairs.Add(string.Concat(property.Name, "=", text));
            }
        }

        return pairs.Count == 0 ? string.Empty : string.Concat("{", string.Join(" ", pairs), "}");
    }

    private static bool Same(WorkLedgerEntry entry, string key, string? name)
    {
        return string.Equals(WorkLedgerStore.Text(entry, key).Trim(), name, StringComparison.Ordinal);
    }
}
