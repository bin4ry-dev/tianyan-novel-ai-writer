using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkInjectionJson
{
    public static JsonElement Parse(MemoryStream buffer)
    {
        if (!buffer.TryGetBuffer(out ArraySegment<byte> written))
        {
            return JsonValues.Parse(buffer);
        }

        using JsonDocument document = JsonDocument.Parse(written.AsMemory());

        return document.RootElement.Clone();
    }

    public static JsonElement Merge(JsonElement arguments, IReadOnlyDictionary<string, JsonElement> extra)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    if (extra.ContainsKey(property.Name))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);

                    property.Value.WriteTo(writer);
                }
            }

            foreach ((string key, JsonElement value) in extra)
            {
                writer.WritePropertyName(key);

                value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    public static JsonElement Number(int value)
    {
        return JsonValues.Of(value);
    }

    public static int Read(JsonElement holder, string name)
    {
        return JsonValues.Whole(holder, name);
    }

    public static string Word(JsonElement holder, string name)
    {
        return JsonValues.Word(holder, name);
    }

    public static IReadOnlyList<string> Words(IReadOnlyDictionary<string, JsonElement> fields, string name)
    {
        return JsonValues.Words(fields, name);
    }
}
