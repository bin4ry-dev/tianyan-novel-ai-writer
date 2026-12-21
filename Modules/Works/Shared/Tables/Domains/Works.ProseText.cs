using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkProseText
{
    private const string TextKey = "\"" + WorkChanges.TextField + "\"";

    private static readonly char[] Edges = ['\r', '\n', ' ', '\t'];

    private static IReadOnlyList<string> Markers { get; } =
    [
        "<" + WorkChanges.ChangesField,
        "\"" + WorkChanges.ChangesField + "\"",
        WorkChanges.ChangesField + "：",
        WorkChanges.ChangesField + ":"
    ];

    public static string Display(string body, string? domainKey)
    {
        if (!WorkDomains.WritesProse(domainKey) || string.IsNullOrWhiteSpace(body))
        {
            return body;
        }

        string prose = Enveloped(body, out string text) ? text : Fenced(Told(body));

        return Flush(JsonText.Unescape(prose) ?? string.Empty).Trim(Edges);
    }

    public static string Unwrap(string body)
    {
        return Fenced(Told(body)).Trim();
    }

    private static bool Enveloped(string body, out string prose)
    {
        prose = string.Empty;

        int key = body.IndexOf(TextKey, StringComparison.Ordinal);

        if (key < 0)
        {
            return false;
        }

        return Parsed(body, out prose) || Salvaged(body, key, out prose);
    }

    private static bool Parsed(string body, out string prose)
    {
        prose = string.Empty;

        int start = body.IndexOf('{', StringComparison.Ordinal);
        int end = body.LastIndexOf('}');

        if (start < 0 || end <= start)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(body[start..(end + 1)]);

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty(WorkChanges.TextField, out JsonElement text)
                || text.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            prose = text.GetString() ?? string.Empty;

            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool Salvaged(string body, int key, out string prose)
    {
        prose = string.Empty;

        if (body.LastIndexOf('{', key) < 0)
        {
            return false;
        }

        int index = key + TextKey.Length;

        while (index < body.Length && char.IsWhiteSpace(body[index]))
        {
            index++;
        }

        if (index >= body.Length || body[index] != ':')
        {
            return false;
        }

        index++;

        while (index < body.Length && char.IsWhiteSpace(body[index]))
        {
            index++;
        }

        if (index >= body.Length || body[index] != '"')
        {
            return false;
        }

        prose = Literal(body, index + 1);

        return true;
    }

    private static string Literal(string body, int start)
    {
        StringBuilder text = new();

        for (int index = start; index < body.Length; index++)
        {
            char current = body[index];

            if (current == '"')
            {
                break;
            }

            if (current != '\\')
            {
                text.Append(current);

                continue;
            }

            if (++index >= body.Length)
            {
                break;
            }

            char escaped = body[index];

            if (escaped == 'u')
            {
                if (index + 4 >= body.Length
                    || !int.TryParse(
                        body.AsSpan(index + 1, 4),
                        System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int code))
                {
                    break;
                }

                text.Append((char)code);
                index += 4;

                continue;
            }

            text.Append(escaped switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                'b' => '\b',
                'f' => '\f',
                _ => escaped
            });
        }

        return text.ToString();
    }

    private static string Flush(string prose)
    {
        string[] lines = prose.Split('\n');

        for (int index = 0; index < lines.Length; index++)
        {
            lines[index] = lines[index].TrimStart(' ', '\t');
        }

        return string.Join('\n', lines);
    }

    private static string Fenced(string body)
    {
        int fence = body.IndexOf("```", StringComparison.Ordinal);

        if (fence < 0)
        {
            return body;
        }

        int start = fence + 3;
        int line = body.IndexOf('\n', start);

        if (line > start && body[start..line].Trim().Length <= 8)
        {
            start = line + 1;
        }

        int closing = body.IndexOf("```", start, StringComparison.Ordinal);

        return closing > start ? body[start..closing] : body[start..];
    }

    private static string Told(string body)
    {
        foreach (string marker in Markers)
        {
            int mark = body.IndexOf(marker, StringComparison.Ordinal);

            if (mark > 0)
            {
                body = body[..mark];
            }
        }

        return body;
    }
}
