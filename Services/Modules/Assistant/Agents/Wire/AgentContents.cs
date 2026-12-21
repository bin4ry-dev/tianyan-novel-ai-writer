using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Services.Modules.Assistant.Agents;

internal static class AgentContents
{
    public static IReadOnlyList<string> Query(FunctionCallContent call)
    {
        return call.Arguments?.TryGetValue(WebTools.Query, out object? value) == true
            && value?.ToString() is { Length: > 0 } text
                ? [text]
                : [];
    }

    public static IReadOnlyList<string> Keywords(WebSearchToolCallContent search)
    {
        return search.Queries is { Count: > 0 } queries ? [.. queries] : [];
    }

    public static IReadOnlyList<string> Lines(FunctionResultContent result)
    {
        return Rendered(result.Result) is { Length: > 0 } text
            ? [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
            : [];
    }

    public static IReadOnlyList<string> Outputs(WebSearchToolResultContent found)
    {
        if (found.Outputs is not { Count: > 0 } outputs)
        {
            return [];
        }

        List<string> lines = [];

        foreach (AIContent output in outputs)
        {
            if (Described(output) is { Length: > 0 } line)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    public static string Returned(FunctionResultContent result)
    {
        return Rendered(result.Result);
    }

    private static string Described(AIContent output)
    {
        string title = output.AdditionalProperties?.TryGetValue("title", out object? value) == true
            ? value?.ToString() ?? string.Empty
            : string.Empty;

        string address = output switch
        {
            UriContent link => link.Uri.ToString(),
            TextContent body => body.Text,
            _ => string.Empty
        };

        if (title.Length == 0)
        {
            return address;
        }

        return address.Length == 0 ? title : string.Concat(title, "  ", address);
    }

    private static string Rendered(object? value)
    {
        switch (value)
        {
            case null:
                return string.Empty;

            case string text:
                return text.Trim();

            case AgentEntryRef entry:
                return entry.Title.Length > 0
                    ? string.Concat(entry.Title, "  ", entry.EntryId)
                    : entry.EntryId;

            case AgentDomainOutcome outcome:
                return Rendered(outcome.Entries);

            case JsonElement element:
                return element.ValueKind == JsonValueKind.String
                    ? element.GetString()?.Trim() ?? string.Empty
                    : JsonText.Readable(element).Trim();

            case IEnumerable items:
                List<string> lines = [];

                foreach (object? item in items)
                {
                    if (Rendered(item) is { Length: > 0 } line)
                    {
                        lines.Add(line);
                    }
                }

                return string.Join(Environment.NewLine, lines);

            default:
                return value.ToString()?.Trim() ?? string.Empty;
        }
    }
}
