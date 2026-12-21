using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkPackageFields
{
    public static bool Casts(IReadOnlyDictionary<string, JsonElement> plot, IReadOnlySet<string> characters)
    {
        if (characters.Count == 0)
        {
            return false;
        }

        if (Word(plot, "PovCharacter") is { Length: > 0 } pov && characters.Contains(pov))
        {
            return true;
        }

        foreach (string id in Words(plot, "Characters"))
        {
            if (characters.Contains(id))
            {
                return true;
            }
        }

        return false;
    }

    public static bool Conflicted(IReadOnlyDictionary<string, JsonElement> plot)
    {
        return Steps(plot).Any(step => Word(step, "Conflict").Length > 0);
    }

    public static bool Resolved(IReadOnlyDictionary<string, JsonElement> plot)
    {
        return Steps(plot).Any(step => Word(step, "Result").Length > 0);
    }

    public static IEnumerable<Dictionary<string, JsonElement>> Steps(IReadOnlyDictionary<string, JsonElement> plot)
    {
        return Nested(plot, "Steps");
    }

    public static IEnumerable<Dictionary<string, JsonElement>> Nested(
        IReadOnlyDictionary<string, JsonElement> holder,
        string key)
    {
        if (!holder.TryGetValue(key, out JsonElement steps) || steps.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement step in steps.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            Dictionary<string, JsonElement> row = new(StringComparer.Ordinal);

            foreach (JsonProperty property in step.EnumerateObject())
            {
                row[property.Name] = property.Value;
            }

            yield return row;
        }
    }

    public static WorkPackageRow Row(
        string domainKey,
        WorkIndexEntry entry,
        IReadOnlyDictionary<string, JsonElement> fields,
        IReadOnlyList<string> keys)
    {
        WorkPackageRow row = new() { Id = entry.Id, Name = entry.Title, Kind = entry.CategoryKey ?? string.Empty };

        foreach (string key in keys)
        {
            if (Flatten(domainKey, fields, key) is { Length: > 0 } text)
            {
                row.Fields[key] = text;
            }
        }

        return row;
    }

    private static string Flatten(
        string domainKey,
        IReadOnlyDictionary<string, JsonElement> fields,
        string key)
    {
        if (!fields.TryGetValue(key, out JsonElement value))
        {
            return string.Empty;
        }

        WorkFieldRow? field = WorkFields.Find(domainKey, key);

        return value.ValueKind switch
        {
            JsonValueKind.String => WorkFieldText.Named(field, value.GetString() ?? string.Empty),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.Array => string.Join("; ", value.EnumerateArray().Select(item => Line(field, item))),
            _ => string.Empty
        };
    }

    private static string Line(WorkFieldRow? field, JsonElement item)
    {
        if (item.ValueKind == JsonValueKind.String)
        {
            return WorkFieldText.Named(field, item.GetString() ?? string.Empty);
        }

        if (item.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        return string.Join(
            " ",
            item.EnumerateObject()
                .Where(property => property.Value.ValueKind == JsonValueKind.String)
                .Select(property => WorkFieldText.Named(
                    WorkFieldText.Child(field, property.Name),
                    property.Value.GetString() ?? string.Empty))
                .Where(text => text.Length > 0));
    }

    public static IReadOnlyList<string> Words(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return JsonValues.WordsOrSingle(fields, key);
    }

    public static string Word(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return JsonValues.Word(fields, key);
    }

    public static int Whole(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return JsonValues.Whole(fields, key);
    }
}
