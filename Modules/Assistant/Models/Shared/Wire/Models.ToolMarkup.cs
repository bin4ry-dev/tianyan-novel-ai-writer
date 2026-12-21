using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Text;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Assistant.Models;

public sealed class ToolMarkupReader
{
    public const string CallOpen = "<tool_call>";

    public const string CallClose = "</tool_call>";

    public const string ResponseOpen = "<tool_response>";

    public const string ResponseClose = "</tool_response>";

    private static readonly string[] Tags = [CallOpen, CallClose, ResponseOpen, ResponseClose];

    private readonly StringBuilder _call = new();

    private string _held = string.Empty;

    private Place _place;

    public readonly record struct Segment(string Text, bool IsCall);

    private enum Place
    {
        Text,
        Call,
        Response
    }

    public IReadOnlyList<Segment> Read(string? delta)
    {
        List<Segment> segments = [];

        Scan(_held + (delta ?? string.Empty), segments, holdPartial: true);

        return segments;
    }

    public IReadOnlyList<Segment> Flush()
    {
        List<Segment> segments = [];

        if (_held.Length > 0)
        {
            string tail = _held;

            _held = string.Empty;

            Scan(tail, segments, holdPartial: false);
        }

        if (_place == Place.Call && _call.Length > 0)
        {
            segments.Add(new Segment(_call.ToString(), true));
        }

        _call.Clear();
        _place = Place.Text;

        return segments;
    }

    private void Scan(string buffer, List<Segment> segments, bool holdPartial)
    {
        _held = string.Empty;

        int pos = 0;
        StringBuilder text = new();

        void Flush()
        {
            if (text.Length > 0)
            {
                segments.Add(new Segment(text.ToString(), false));
                text.Clear();
            }
        }

        void Take(string buffer, int from, int length)
        {
            if (length <= 0)
            {
                return;
            }

            switch (_place)
            {
                case Place.Text:
                    text.Append(buffer, from, length);

                    break;

                case Place.Call:
                    _call.Append(buffer, from, length);

                    break;
            }
        }

        while (pos < buffer.Length)
        {
            int mark = buffer.IndexOf('<', pos);

            if (mark < 0)
            {
                Take(buffer, pos, buffer.Length - pos);

                break;
            }

            Take(buffer, pos, mark - pos);

            ReadOnlySpan<char> rest = buffer.AsSpan(mark);

            if (_place == Place.Text && rest.StartsWith(CallOpen, StringComparison.Ordinal))
            {
                Flush();

                _place = Place.Call;
                _call.Clear();
                pos = mark + CallOpen.Length;

                continue;
            }

            if (_place == Place.Text && rest.StartsWith(ResponseOpen, StringComparison.Ordinal))
            {
                Flush();

                _place = Place.Response;
                pos = mark + ResponseOpen.Length;

                continue;
            }

            if (_place == Place.Call && rest.StartsWith(CallClose, StringComparison.Ordinal))
            {
                segments.Add(new Segment(_call.ToString(), true));

                _call.Clear();
                _place = Place.Text;
                pos = mark + CallClose.Length;

                continue;
            }

            if (_place == Place.Response && rest.StartsWith(ResponseClose, StringComparison.Ordinal))
            {
                _place = Place.Text;
                pos = mark + ResponseClose.Length;

                continue;
            }

            if (holdPartial && Partial(rest))
            {
                _held = buffer[mark..];

                Flush();

                return;
            }

            Take(buffer, mark, 1);

            pos = mark + 1;
        }

        Flush();
    }

    private static bool Partial(ReadOnlySpan<char> rest)
    {
        foreach (string tag in Tags)
        {
            if (rest.Length < tag.Length && tag.AsSpan(0, rest.Length).SequenceEqual(rest))
            {
                return true;
            }
        }

        return false;
    }
}

public static class ToolMarkup
{
    public const string ToolsOpen = "<tools>";

    public const string ToolsClose = "</tools>";

    private const string NameField = "name";

    private const string ArgumentsField = "arguments";

    private const string ParametersField = "parameters";

    private const string FunctionField = "function";

    private const string ContentField = "content";

    private const string Fence = "```";

    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public static string Call(string name, IDictionary<string, object?>? arguments)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();
            writer.WriteString(NameField, name);
            writer.WritePropertyName(ArgumentsField);
            writer.WriteStartObject();

            foreach (KeyValuePair<string, object?> pair in arguments ?? new Dictionary<string, object?>())
            {
                writer.WritePropertyName(pair.Key);

                Write(writer, pair.Value);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return string.Concat(
            ToolMarkupReader.CallOpen,
            "\n",
            Encoding.UTF8.GetString(buffer.ToArray()),
            "\n",
            ToolMarkupReader.CallClose);
    }

    public static string Response(string name, string content)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();
            writer.WriteString(NameField, name);
            writer.WriteString(ContentField, content);
            writer.WriteEndObject();
        }

        return string.Concat(
            ToolMarkupReader.ResponseOpen,
            "\n",
            Encoding.UTF8.GetString(buffer.ToArray()),
            "\n",
            ToolMarkupReader.ResponseClose);
    }

    public static bool TryParse(
        string body,
        [NotNullWhen(true)] out string? name,
        [NotNullWhen(true)] out Dictionary<string, object?>? arguments)
    {
        name = null;
        arguments = null;

        string trimmed = Unfenced(body.Trim());

        if (trimmed.Length == 0)
        {
            return false;
        }

        if (!TryRead(trimmed, out JsonDocument? document))
        {
            return false;
        }

        using JsonDocument parsed = document;

        JsonElement root = parsed.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in root.EnumerateArray())
            {
                if (Named(item, out name, out arguments))
                {
                    return true;
                }
            }

            return false;
        }

        return Named(root, out name, out arguments);
    }

    private static bool TryRead(string body, [NotNullWhen(true)] out JsonDocument? document)
    {
        document = null;

        try
        {
            document = JsonDocument.Parse(body, Lenient);

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool Named(
        JsonElement element,
        [NotNullWhen(true)] out string? name,
        [NotNullWhen(true)] out Dictionary<string, object?>? arguments)
    {
        name = null;
        arguments = null;

        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        JsonElement carrier = element.TryGetProperty(FunctionField, out JsonElement wrapped)
            && wrapped.ValueKind == JsonValueKind.Object
                ? wrapped
                : element;

        if (!carrier.TryGetProperty(NameField, out JsonElement named)
            || named.ValueKind != JsonValueKind.String
            || named.GetString() is not { Length: > 0 } found)
        {
            return false;
        }

        name = found;
        arguments = Bag(carrier);

        return true;
    }

    private static Dictionary<string, object?> Bag(JsonElement carrier)
    {
        Dictionary<string, object?> bag = [];

        if (!Argued(carrier, out JsonElement argued))
        {
            return bag;
        }

        if (argued.ValueKind == JsonValueKind.String)
        {
            if (argued.GetString() is not { Length: > 0 } inner
                || !TryRead(Unfenced(inner.Trim()), out JsonDocument? nested))
            {
                return bag;
            }

            using JsonDocument parsed = nested;

            return Fill(parsed.RootElement, bag);
        }

        return Fill(argued, bag);
    }

    private static bool Argued(JsonElement carrier, out JsonElement argued)
    {
        if (carrier.TryGetProperty(ArgumentsField, out argued))
        {
            return true;
        }

        return carrier.TryGetProperty(ParametersField, out argued);
    }

    private static Dictionary<string, object?> Fill(JsonElement source, Dictionary<string, object?> bag)
    {
        if (source.ValueKind != JsonValueKind.Object)
        {
            return bag;
        }

        foreach (JsonProperty property in source.EnumerateObject())
        {
            bag[property.Name] = Plain(property.Value);
        }

        return bag;
    }

    private static object? Plain(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text)
        {
            return value.Clone();
        }

        string unlinked = Unlinked(text);

        return ReferenceEquals(unlinked, text) ? value.Clone() : Text(unlinked);
    }

    private static JsonElement Text(string value)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStringValue(value);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static string Unlinked(string text)
    {
        string trimmed = text.Trim();

        if (trimmed.Length < 5 || trimmed[0] != '[' || trimmed[^1] != ')')
        {
            return text;
        }

        int split = trimmed.IndexOf("](", StringComparison.Ordinal);

        if (split < 0)
        {
            return text;
        }

        string target = trimmed[(split + 2)..^1].Trim();

        return target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? target
                : text;
    }

    private static string Unfenced(string body)
    {
        if (!body.StartsWith(Fence, StringComparison.Ordinal))
        {
            return body;
        }

        int line = body.IndexOf('\n');

        if (line < 0)
        {
            return body;
        }

        string inner = body[(line + 1)..].TrimEnd();

        return inner.EndsWith(Fence, StringComparison.Ordinal)
            ? inner[..^Fence.Length].TrimEnd()
            : inner;
    }

    private static void Write(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonElement element:
                element.WriteTo(writer);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }
}
