using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TY.Modules.Works;

public static class WorkFieldText
{
    public static string Flatten(WorkFieldRow row, JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => Named(row, value.GetString() ?? string.Empty),
            JsonValueKind.Number => value.ToString(),
            JsonValueKind.True or JsonValueKind.False => value.ToString(),
            JsonValueKind.Array => Rows(row, value),
            JsonValueKind.Object => Pairs(row, value),
            _ => string.Empty
        };
    }

    public static string Named(WorkFieldRow? row, string value)
    {
        if (row is not { Kind: WorkFieldKind.Choice } || value.Length == 0)
        {
            return value;
        }

        foreach (WorkFieldChoice choice in row.Choices)
        {
            if (string.Equals(choice.Key, value, StringComparison.Ordinal))
            {
                return choice.Name;
            }
        }

        return value;
    }

    public static WorkFieldRow? Child(WorkFieldRow? row, string key)
    {
        if (row is null)
        {
            return null;
        }

        foreach (WorkFieldRow child in row.Children)
        {
            if (string.Equals(child.Key, key, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    public static string Read(JsonElement holder, string name)
    {
        if (holder.ValueKind != JsonValueKind.Object
            || !holder.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.String)
        {
            return string.Empty;
        }

        return value.GetString()?.Trim() ?? string.Empty;
    }

    public static string Preview(string domainKey, JsonElement arguments, string target)
    {
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        List<string> lines = [];

        if (target.Length > 0)
        {
            lines.Add(WorksText.PreviewTarget(target));
        }

        if (WorkDomains.WritesProse(domainKey))
        {
            lines.Add(WorksText.PreviewProse);
        }
        else
        {
            foreach (JsonProperty property in arguments.EnumerateObject())
            {
                if (WorkFields.Find(domainKey, property.Name) is not { Fill: WorkFieldFill.Input } row)
                {
                    continue;
                }

                if (Flatten(row, property.Value) is { Length: > 0 } text)
                {
                    lines.Add(string.Concat(row.Name, "：", text));
                }
            }
        }

        if (Read(arguments, WorkArguments.Query) is { Length: > 0 } query)
        {
            lines.Add(WorksText.PreviewRequest(query));
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string Rows(WorkFieldRow row, JsonElement value)
    {
        List<string> parts = [];

        foreach (JsonElement item in value.EnumerateArray())
        {
            string text = item.ValueKind == JsonValueKind.Object
                ? Pairs(row, item)
                : item.ValueKind == JsonValueKind.String
                    ? item.GetString() ?? string.Empty
                    : item.ToString();

            if (text.Length > 0)
            {
                parts.Add(text);
            }
        }

        return string.Join("；", parts);
    }

    private static string Pairs(WorkFieldRow row, JsonElement value)
    {
        List<string> parts = [];

        foreach (JsonProperty property in value.EnumerateObject())
        {
            WorkFieldRow? child = Child(row, property.Name);
            string text = property.Value.ValueKind == JsonValueKind.String
                ? Named(child, property.Value.GetString() ?? string.Empty)
                : property.Value.ToString();

            if (text.Length == 0)
            {
                continue;
            }

            parts.Add(child is null ? text : child.Name + "：" + text);
        }

        return string.Join("，", parts);
    }
}
