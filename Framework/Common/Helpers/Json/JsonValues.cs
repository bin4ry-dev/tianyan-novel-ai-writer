using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TY.Framework.Common.Helpers.Json;

public static class JsonValues
{
    public static string? Text(JsonElement holder, string name)
    {
        if (holder.ValueKind != JsonValueKind.Object
            || !holder.TryGetProperty(name, out JsonElement value)
            || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        string? text = value.GetString();

        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    public static string Word(JsonElement holder, string name)
    {
        return holder.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    public static int Whole(JsonElement holder, string name)
    {
        return holder.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : 0;
    }

    public static string Word(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    public static int Whole(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        return fields.TryGetValue(key, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : 0;
    }

    public static IReadOnlyList<string> Words(IReadOnlyDictionary<string, JsonElement> fields, string key)
    {
        if (!fields.TryGetValue(key, out JsonElement value) || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        List<string> words = [];

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } text)
            {
                words.Add(text);
            }
        }

        return words;
    }

    public static IReadOnlyList<string> WordsOrSingle(
        IReadOnlyDictionary<string, JsonElement> fields,
        string key)
    {
        if (!fields.TryGetValue(key, out JsonElement value))
        {
            return [];
        }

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

    public static JsonElement Of(int value)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteNumberValue(value);
        }

        return Parse(buffer);
    }

    public static JsonElement Of(string value)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStringValue(value);
        }

        return Parse(buffer);
    }

    public static JsonElement Of(IReadOnlyList<string> values)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (string value in values)
            {
                writer.WriteStringValue(value);
            }

            writer.WriteEndArray();
        }

        return Parse(buffer);
    }

    public static JsonElement Parse(MemoryStream buffer)
    {
        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
