using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkDetachFields
{
    private static JsonElement Blank { get; } = JsonDocument.Parse("\"\"").RootElement.Clone();

    public static IReadOnlyList<string> Pointing(
        IReadOnlyDictionary<string, JsonElement> values,
        string holderKey,
        WorkDoomed doomed)
    {
        if (values.Count == 0)
        {
            return [];
        }

        List<string> pointing = [];

        foreach (WorkFieldRow field in WorkFields.For(holderKey))
        {
            if (!values.TryGetValue(field.Key, out JsonElement value))
            {
                continue;
            }

            switch (field.Kind)
            {
                case WorkFieldKind.Reference
                    when field.ReferenceDomainKey is { Length: > 0 } pointed
                        && Mentions(value, doomed.For(pointed)):
                    pointing.Add(field.Name);

                    break;

                case WorkFieldKind.Table when Nested(field, value, doomed):
                    pointing.Add(field.Name);

                    break;
            }
        }

        return pointing;
    }

    private static bool Nested(WorkFieldRow table, JsonElement value, WorkDoomed doomed)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (WorkFieldRow child in table.Children)
            {
                if (child.Kind != WorkFieldKind.Reference
                    || child.ReferenceDomainKey is not { Length: > 0 } pointed)
                {
                    continue;
                }

                if (item.TryGetProperty(child.Key, out JsonElement held)
                    && Mentions(held, doomed.For(pointed)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool Mentions(JsonElement value, IReadOnlySet<string> gone)
    {
        if (gone.Count == 0)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() is { Length: > 0 } single && gone.Contains(single);
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String
                && item.GetString() is { Length: > 0 } held
                && gone.Contains(held))
            {
                return true;
            }
        }

        return false;
    }

    public static Dictionary<string, JsonElement> Stripped(
        IReadOnlyDictionary<string, JsonElement> values,
        string holderKey,
        WorkDoomed doomed)
    {
        Dictionary<string, JsonElement> patch = new(StringComparer.Ordinal);

        if (values.Count == 0)
        {
            return patch;
        }

        foreach (WorkFieldRow field in WorkFields.For(holderKey))
        {
            if (!values.TryGetValue(field.Key, out JsonElement value))
            {
                continue;
            }

            switch (field.Kind)
            {
                case WorkFieldKind.Reference
                    when field.ReferenceDomainKey is { Length: > 0 } pointed
                        && TryStrip(value, doomed.For(pointed), out JsonElement cleaned):
                    patch[field.Key] = cleaned;

                    break;

                case WorkFieldKind.Table when TryStripRows(field, value, doomed, out JsonElement rows):
                    patch[field.Key] = rows;

                    break;
            }
        }

        return patch;
    }

    private static bool TryStrip(JsonElement value, IReadOnlySet<string> gone, out JsonElement cleaned)
    {
        cleaned = default;

        if (gone.Count == 0)
        {
            return false;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            if (value.GetString() is not { Length: > 0 } single || !gone.Contains(single))
            {
                return false;
            }

            cleaned = Blank;

            return true;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        List<string> kept = [];
        bool dropped = false;

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } held)
            {
                continue;
            }

            if (gone.Contains(held))
            {
                dropped = true;

                continue;
            }

            kept.Add(held);
        }

        if (!dropped)
        {
            return false;
        }

        cleaned = Listed(kept);

        return true;
    }

    private static bool TryStripRows(
        WorkFieldRow table,
        JsonElement value,
        WorkDoomed doomed,
        out JsonElement cleaned)
    {
        cleaned = default;

        if (value.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        bool touched = false;

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartArray();

            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    item.WriteTo(writer);

                    continue;
                }

                writer.WriteStartObject();

                foreach (JsonProperty property in item.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);

                    if (Child(table, property.Name) is { ReferenceDomainKey: { Length: > 0 } pointed }
                        && TryStrip(property.Value, doomed.For(pointed), out JsonElement held))
                    {
                        held.WriteTo(writer);

                        touched = true;
                    }
                    else
                    {
                        property.Value.WriteTo(writer);
                    }
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        if (!touched)
        {
            return false;
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        cleaned = document.RootElement.Clone();

        return true;
    }

    private static WorkFieldRow? Child(WorkFieldRow table, string fieldKey)
    {
        foreach (WorkFieldRow child in table.Children)
        {
            if (child.Kind == WorkFieldKind.Reference && child.Key == fieldKey)
            {
                return child;
            }
        }

        return null;
    }

    private static JsonElement Listed(IReadOnlyList<string> values)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartArray();

            foreach (string value in values)
            {
                writer.WriteStringValue(value);
            }

            writer.WriteEndArray();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
