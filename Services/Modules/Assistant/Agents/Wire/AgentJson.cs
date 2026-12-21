using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Services.Modules.Assistant.Agents;

public readonly record struct AgentReading(JsonElement Value, AgentOutputShape Shape);

public static class AgentJson
{
    public static AgentReading? Read(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        if (Parse(body) is { } whole)
        {
            return new AgentReading(whole, AgentOutputShape.Parsed);
        }

        if (Repair(body) is { } mended)
        {
            return new AgentReading(mended, AgentOutputShape.Salvaged);
        }

        return new AgentReading(Wrap(body), AgentOutputShape.Unparsed);
    }

    public static JsonElement? Parse(string body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);

            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static JsonElement Clean(JsonElement value)
    {
        if (!Dirty(value))
        {
            return value;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            WriteClean(writer, value);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    public static string? Normalize(string? text)
    {
        return JsonText.Unescape(text);
    }

    private static bool Dirty(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in value.EnumerateObject())
                {
                    if (Dirty(property.Value))
                    {
                        return true;
                    }
                }

                return false;

            case JsonValueKind.Array:
                foreach (JsonElement item in value.EnumerateArray())
                {
                    if (Dirty(item))
                    {
                        return true;
                    }
                }

                return false;

            case JsonValueKind.String:
                return value.GetString() is { } text && text.Contains('\\');

            default:
                return false;
        }
    }

    private static void WriteClean(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();

                foreach (JsonProperty property in value.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);

                    WriteClean(writer, property.Value);
                }

                writer.WriteEndObject();

                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();

                foreach (JsonElement item in value.EnumerateArray())
                {
                    WriteClean(writer, item);
                }

                writer.WriteEndArray();

                break;

            case JsonValueKind.String:
                writer.WriteStringValue(Normalize(value.GetString()));

                break;

            default:
                value.WriteTo(writer);

                break;
        }
    }

    private static JsonElement? Repair(string body)
    {
        int curly = body.IndexOf('{', StringComparison.Ordinal);
        int square = body.IndexOf('[', StringComparison.Ordinal);

        if (curly < 0 && square < 0)
        {
            return null;
        }

        bool asObject = curly >= 0 && (square < 0 || curly < square);
        int start = asObject ? curly : square;
        char open = asObject ? '{' : '[';
        char close = asObject ? '}' : ']';

        return Trimmed(body, start, close)
            ?? Rows(body)
            ?? Mended(body[start..], open, close);
    }

    private static JsonElement? Trimmed(string body, int start, char close)
    {
        int last = body.LastIndexOf(close);

        return last > start ? Parse(body[start..(last + 1)]) : null;
    }

    private static JsonElement? Rows(string body)
    {
        int open = body.IndexOf('[', StringComparison.Ordinal);

        if (open < 0)
        {
            return null;
        }

        int depth = 0;
        int last = -1;
        bool quoted = false;
        bool escaped = false;

        for (int index = open + 1; index < body.Length; index++)
        {
            char current = body[index];

            if (quoted)
            {
                Walk(current, ref quoted, ref escaped);

                continue;
            }

            switch (current)
            {
                case '"':
                    quoted = true;

                    break;

                case '{' or '[':
                    depth++;

                    break;

                case '}' or ']':
                    if (depth == 0)
                    {
                        return null;
                    }

                    if (--depth == 0)
                    {
                        last = index;
                    }

                    break;
            }
        }

        return last < 0
            ? null
            : Parse(string.Concat(body.AsSpan(0, last + 1), "]", new string('}', Unclosed(body, open))));
    }

    private static int Unclosed(string body, int limit)
    {
        int depth = 0;
        bool quoted = false;
        bool escaped = false;

        for (int index = 0; index < limit; index++)
        {
            char current = body[index];

            if (quoted)
            {
                Walk(current, ref quoted, ref escaped);

                continue;
            }

            switch (current)
            {
                case '"':
                    quoted = true;

                    break;

                case '{':
                    depth++;

                    break;

                case '}':
                    depth--;

                    break;
            }
        }

        return Math.Max(0, depth);
    }

    private static void Walk(char current, ref bool quoted, ref bool escaped)
    {
        if (escaped)
        {
            escaped = false;
        }
        else if (current == '\\')
        {
            escaped = true;
        }
        else if (current == '"')
        {
            quoted = false;
        }
    }

    private static JsonElement? Mended(string payload, char open, char close)
    {
        StringBuilder rebuilt = new(payload.Length + 16);
        bool quoted = false;
        char quote = '"';
        bool escaped = false;
        int safe = -1;

        for (int index = 0; index < payload.Length; index++)
        {
            char current = payload[index];

            if (quoted)
            {
                Inside(rebuilt, current, quote, ref quoted, ref escaped);

                continue;
            }

            if (current is '"' or '\'')
            {
                quoted = true;
                quote = current;

                rebuilt.Append('"');

                continue;
            }

            if (current == '：')
            {
                rebuilt.Append(':');

                continue;
            }

            if (current is ',' or '，')
            {
                if (Dangling(payload, index))
                {
                    continue;
                }

                safe = rebuilt.Length;

                rebuilt.Append(',');

                continue;
            }

            rebuilt.Append(current);

            if (current is '}' or ']' || (current == open && safe < 0))
            {
                safe = rebuilt.Length;
            }
        }

        string normalized = rebuilt.ToString();

        if (safe > 0 && safe < normalized.Length && Closing(normalized[..safe], close) is { } cut && Filled(cut))
        {
            return cut;
        }

        return Closing(normalized, close);
    }

    private static bool Filled(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().MoveNext(),
            JsonValueKind.Array => value.GetArrayLength() > 0,
            _ => true
        };
    }

    private static bool Dangling(string payload, int index)
    {
        for (int ahead = index + 1; ahead < payload.Length; ahead++)
        {
            if (!char.IsWhiteSpace(payload[ahead]))
            {
                return payload[ahead] is '}' or ']';
            }
        }

        return true;
    }

    private static JsonElement? Closing(string body, char close)
    {
        string closed = Closed(Trailing(body));

        return Parse(closed.EndsWith(close) ? closed : string.Concat(closed, close));
    }

    private static string Trailing(string body)
    {
        int last = body.Length;

        while (last > 0 && char.IsWhiteSpace(body[last - 1]))
        {
            last--;
        }

        return last > 0 && body[last - 1] == ',' ? body[..(last - 1)] : body;
    }

    private static void Inside(
        StringBuilder rebuilt,
        char current,
        char quote,
        ref bool quoted,
        ref bool escaped)
    {
        if (escaped)
        {
            escaped = false;

            rebuilt.Append(current);

            return;
        }

        if (current == '\\')
        {
            escaped = true;

            rebuilt.Append(current);

            return;
        }

        if (current == quote)
        {
            quoted = false;

            rebuilt.Append('"');

            return;
        }

        if (current == '"')
        {
            rebuilt.Append("\\\"");

            return;
        }

        rebuilt.Append(current >= ' ' ? current.ToString() : Control(current));
    }

    private static string Control(char current)
    {
        return current switch
        {
            '\n' => "\\n",
            '\r' => string.Empty,
            '\t' => "\\t",
            '\b' => "\\b",
            '\f' => "\\f",
            _ => string.Concat("\\u", ((int)current).ToString("X4", CultureInfo.InvariantCulture))
        };
    }

    private static string Closed(string body)
    {
        StringBuilder rebuilt = new(body.Length + 8);
        Stack<char> open = new();
        bool quoted = false;
        bool escaped = false;

        foreach (char current in body)
        {
            rebuilt.Append(current);

            if (quoted)
            {
                Walk(current, ref quoted, ref escaped);

                continue;
            }

            switch (current)
            {
                case '"':
                    quoted = true;

                    break;

                case '{' or '[':
                    open.Push(current);

                    break;

                case '}' when open.Count > 0 && open.Peek() == '{':
                case ']' when open.Count > 0 && open.Peek() == '[':
                    open.Pop();

                    break;
            }
        }

        if (quoted)
        {
            rebuilt.Append('"');
        }

        while (open.Count > 0)
        {
            rebuilt.Append(open.Pop() == '[' ? ']' : '}');
        }

        return rebuilt.ToString();
    }

    private static JsonElement Wrap(string body)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStringValue(body);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
