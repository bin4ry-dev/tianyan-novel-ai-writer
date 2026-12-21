using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace TY.Modules.Works;

public static class WorkEntityProjection
{
    private static readonly HashSet<string> Projected = new(StringComparer.Ordinal)
    {
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey,
        WorkDomains.PlotKey
    };

    public static IReadOnlyList<string> Domains { get; } =
    [
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey,
        WorkDomains.PlotKey
    ];

    public static bool Covers(string domainKey)
    {
        return Projected.Contains(domainKey);
    }

    public static string Text(string domainKey, string title, IReadOnlyDictionary<string, JsonElement> fields)
    {
        StringBuilder body = new();

        Append(body, title);

        foreach (WorkFieldRow field in WorkFields.For(domainKey))
        {
            if (field.Kind == WorkFieldKind.Reference)
            {
                continue;
            }

            if (!fields.TryGetValue(field.Key, out JsonElement value))
            {
                continue;
            }

            Append(body, field.Kind == WorkFieldKind.Table ? Table(field, value) : WorkFieldText.Flatten(field, value));
        }

        return body.ToString();
    }

    private static string Table(WorkFieldRow table, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        List<string> rows = [];

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            List<string> cells = [];

            foreach (WorkFieldRow child in table.Children)
            {
                if (child.Kind == WorkFieldKind.Reference)
                {
                    continue;
                }

                if (item.TryGetProperty(child.Key, out JsonElement held)
                    && WorkFieldText.Flatten(child, held) is { Length: > 0 } text)
                {
                    cells.Add(text);
                }
            }

            if (cells.Count > 0)
            {
                rows.Add(string.Join("，", cells));
            }
        }

        return string.Join("；", rows);
    }

    private static void Append(StringBuilder body, string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (body.Length > 0)
        {
            body.Append('\n');
        }

        body.Append(text);
    }
}
