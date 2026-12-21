using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkOutput
{
    public static IReadOnlyList<JsonElement> Produced(JsonElement generated)
    {
        if (generated.ValueKind == JsonValueKind.Array)
        {
            return [.. generated.EnumerateArray()];
        }

        if (generated.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        if (generated.TryGetProperty(WorkArguments.Entries, out JsonElement rows)
            && rows.ValueKind == JsonValueKind.Array)
        {
            return [.. rows.EnumerateArray()];
        }

        return [generated];
    }

    public static string Written(JsonElement generated)
    {
        if (generated.ValueKind == JsonValueKind.String)
        {
            return generated.GetString() ?? string.Empty;
        }

        if (generated.ValueKind != JsonValueKind.Object)
        {
            return JsonText.Readable(generated);
        }

        return generated.TryGetProperty(WorkChanges.TextField, out JsonElement prose)
            && prose.ValueKind == JsonValueKind.String
                ? prose.GetString() ?? string.Empty
                : JsonText.Readable(generated);
    }

    public static bool Blank(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => true,
            JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Array => value.GetArrayLength() == 0,
            JsonValueKind.Object => !value.EnumerateObject().Any(),
            _ => false
        };
    }

    public static string? Text(JsonElement holder, string name)
    {
        return JsonValues.Text(holder, name);
    }

    public static int Whole(JsonElement holder, string name)
    {
        return JsonValues.Whole(holder, name);
    }

    public static JsonElement Pack(IReadOnlyDictionary<string, JsonElement> fields)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();

            foreach ((string key, JsonElement value) in fields)
            {
                writer.WritePropertyName(key);

                value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    public static JsonElement Wrap(string body)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStringValue(body);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
