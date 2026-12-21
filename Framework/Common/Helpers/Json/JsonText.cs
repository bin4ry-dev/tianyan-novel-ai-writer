using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TY.Framework.Common.Helpers.Json;

public static class JsonText
{
    public static JsonWriterOptions Options { get; } = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string? Unescape(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('\\'))
        {
            return text;
        }

        return text
            .Replace("\\r\\n", "\n")
            .Replace("\\n", "\n")
            .Replace("\\r", "\n")
            .Replace("\\t", "\t");
    }

    public static string Readable(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            return string.Empty;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, Options))
        {
            value.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
