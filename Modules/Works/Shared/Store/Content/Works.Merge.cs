using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkMerge
{
    private const char Separator = '\u001f';

    public static JsonElement Field(
        string domainKey,
        string fieldKey,
        JsonElement mine,
        JsonElement theirs,
        IReadOnlyDictionary<string, JsonElement>? baseline,
        bool patch = false)
    {
        if (patch)
        {
            return Reciprocal(domainKey, fieldKey) is { IsTabled: true } tabled
                ? Patched(tabled, mine, theirs)
                : mine;
        }

        if (baseline is null)
        {
            return mine;
        }

        baseline.TryGetValue(fieldKey, out JsonElement was);

        if (Reciprocal(domainKey, fieldKey) is { } field)
        {
            return field.IsTabled
                ? Rows(field, was, mine, theirs)
                : Set(was, mine, theirs);
        }

        return Same(mine, was) && theirs.ValueKind != JsonValueKind.Undefined ? theirs : mine;
    }

    private static JsonElement Patched(WorkReciprocalField field, JsonElement mine, JsonElement theirs)
    {
        if (theirs.ValueKind != JsonValueKind.Array)
        {
            return mine;
        }

        Dictionary<string, JsonElement> byTarget = new(StringComparer.Ordinal);

        if (mine.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement row in mine.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object
                    && row.TryGetProperty(field.Row.Key, out JsonElement held)
                    && Words(held).FirstOrDefault() is { Length: > 0 } target)
                {
                    byTarget[target] = row;
                }
            }
        }

        if (byTarget.Count == 0)
        {
            return theirs;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement row in theirs.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object
                    && row.TryGetProperty(field.Row.Key, out JsonElement held)
                    && Words(held).FirstOrDefault() is { Length: > 0 } target
                    && byTarget.TryGetValue(target, out JsonElement filled))
                {
                    Merged(writer, field, row, filled);

                    continue;
                }

                row.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static void Merged(
        Utf8JsonWriter writer,
        WorkReciprocalField field,
        JsonElement original,
        JsonElement filled)
    {
        writer.WriteStartObject();

        foreach (JsonProperty property in original.EnumerateObject())
        {
            writer.WritePropertyName(property.Name);

            if (!string.Equals(property.Name, field.Row.Key, StringComparison.Ordinal)
                && Blank(property.Value)
                && filled.TryGetProperty(property.Name, out JsonElement given)
                && !Blank(given))
            {
                given.WriteTo(writer);

                continue;
            }

            property.Value.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    public static IReadOnlySet<string> Removed(
        string domainKey,
        string fieldKey,
        JsonElement merged,
        IReadOnlyDictionary<string, JsonElement>? baseline)
    {
        if (baseline is null
            || Reciprocal(domainKey, fieldKey) is not { } field
            || !baseline.TryGetValue(fieldKey, out JsonElement was))
        {
            return Nothing;
        }

        HashSet<string> removed = new(Targets(field, was), StringComparer.Ordinal);

        removed.ExceptWith(Targets(field, merged));

        return removed;
    }

    public static WorkReciprocalField? Reciprocal(string domainKey, string fieldKey)
    {
        return WorkFields.Reciprocals(domainKey).FirstOrDefault(field => field.Key == fieldKey);
    }

    public static IEnumerable<string> Targets(WorkReciprocalField field, JsonElement value)
    {
        if (!field.IsTabled)
        {
            return Words(value);
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return value
            .EnumerateArray()
            .Where(row => row.ValueKind == JsonValueKind.Object)
            .SelectMany(row => row.TryGetProperty(field.Row.Key, out JsonElement held) ? Words(held) : []);
    }

    public static IEnumerable<string> Words(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() is { Length: > 0 } single ? [single] : [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return value
            .EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(word => word.Length > 0);
    }

    private static readonly IReadOnlySet<string> Nothing = new HashSet<string>(StringComparer.Ordinal);

    private static JsonElement Set(JsonElement was, JsonElement mine, JsonElement theirs)
    {
        HashSet<string> before = new(Words(was), StringComparer.Ordinal);
        HashSet<string> outside = new(Words(theirs), StringComparer.Ordinal);
        List<string> merged = [];
        HashSet<string> taken = new(StringComparer.Ordinal);

        foreach (string id in Words(mine))
        {
            if ((!before.Contains(id) || outside.Contains(id)) && taken.Add(id))
            {
                merged.Add(id);
            }
        }

        foreach (string id in outside)
        {
            if (!before.Contains(id) && taken.Add(id))
            {
                merged.Add(id);
            }
        }

        return JsonValues.Of(merged);
    }

    private static JsonElement Rows(WorkReciprocalField field, JsonElement was, JsonElement mine, JsonElement theirs)
    {
        Dictionary<string, JsonElement> before = Keyed(field, was);
        Dictionary<string, JsonElement> outside = Keyed(field, theirs);
        List<JsonElement> merged = [];
        HashSet<string> taken = new(StringComparer.Ordinal);

        foreach ((string identity, JsonElement row) in Ordered(field, mine))
        {
            if (before.TryGetValue(identity, out JsonElement prior) && Signature(field, prior) == Signature(field, row))
            {
                if (outside.TryGetValue(identity, out JsonElement kept) && taken.Add(identity))
                {
                    merged.Add(kept);
                }

                continue;
            }

            if (taken.Add(identity))
            {
                merged.Add(row);
            }
        }

        foreach ((string identity, JsonElement row) in Ordered(field, theirs))
        {
            if (!before.ContainsKey(identity) && taken.Add(identity))
            {
                merged.Add(row);
            }
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement row in merged)
            {
                row.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return JsonValues.Parse(buffer);
    }

    private static Dictionary<string, JsonElement> Keyed(WorkReciprocalField field, JsonElement value)
    {
        Dictionary<string, JsonElement> keyed = new(StringComparer.Ordinal);

        foreach ((string identity, JsonElement row) in Ordered(field, value))
        {
            keyed[identity] = row;
        }

        return keyed;
    }

    private static IEnumerable<(string Identity, JsonElement Row)> Ordered(WorkReciprocalField field, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        Dictionary<string, int> seen = new(StringComparer.Ordinal);

        foreach (JsonElement row in value.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string key = Identity(field, row);
            int occurrence = seen.TryGetValue(key, out int count) ? count : 0;

            seen[key] = occurrence + 1;

            yield return (string.Concat(key, Separator, occurrence), row);
        }
    }

    private static string Identity(WorkReciprocalField field, JsonElement row)
    {
        string target = row.TryGetProperty(field.Row.Key, out JsonElement held)
            ? string.Join(Separator, Words(held))
            : string.Empty;

        return target.Length > 0 ? "@" + target : "#" + Signature(field, row);
    }

    private static string Signature(WorkReciprocalField field, JsonElement row)
    {
        return string.Join(
            Separator,
            field.Table!.Children.Select(child =>
                row.TryGetProperty(child.Key, out JsonElement value) ? Flat(value) : string.Empty));
    }

    private static string Flat(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Array => string.Join(Separator, Words(value)),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };
    }

    private static bool Same(JsonElement left, JsonElement right)
    {
        bool leftBlank = Blank(left);
        bool rightBlank = Blank(right);

        if (leftBlank || rightBlank)
        {
            return leftBlank && rightBlank;
        }

        return JsonElement.DeepEquals(left, right);
    }

    private static bool Blank(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Undefined or JsonValueKind.Null => true,
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() == 0,
            JsonValueKind.Object => !value.EnumerateObject().Any(),
            JsonValueKind.Number => value.TryGetDouble(out double number) && number == 0,
            _ => false
        };
    }
}
