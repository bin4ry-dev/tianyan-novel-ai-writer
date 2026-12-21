using System;
using System.Text.Json.Nodes;

namespace TY.Services.Modules.Assistant.Models;

public static class AnthropicCacheMarkup
{
    private const int MaxBreakpoints = 4;

    private static readonly Func<JsonObject, JsonObject?>[] Picks =
    [
        SystemBlock,
        TailBlock,
        HistoryBlock
    ];

    private static readonly string[] Stampable = ["tools", "system"];

    public static string Mark(string body)
    {
        if (AnthropicPayload.Read(body) is not JsonObject payload)
        {
            return body;
        }

        return Mark(payload) ? payload.ToJsonString() : body;
    }

    public static bool Mark(JsonObject payload)
    {
        int room = MaxBreakpoints - Stamped(payload);
        bool marked = false;

        foreach (Func<JsonObject, JsonObject?> pick in Picks)
        {
            if (room <= 0)
            {
                break;
            }

            if (Breakpoint(pick(payload)))
            {
                marked = true;
                room--;
            }
        }

        return marked;
    }

    private static JsonObject? SystemBlock(JsonObject payload)
    {
        if (!payload.TryGetPropertyValue("system", out JsonNode? system) || system is null)
        {
            return null;
        }

        return system switch
        {
            JsonArray array => Last(array),
            JsonValue value when value.TryGetValue(out string? text) => Wrap(payload, "system", text),
            _ => null
        };
    }

    private static JsonObject? TailBlock(JsonObject payload)
    {
        return MessageBlock(payload, 1, 2);
    }

    private static JsonObject? HistoryBlock(JsonObject payload)
    {
        return MessageBlock(payload, 2, 3);
    }

    private static JsonObject? MessageBlock(JsonObject payload, int fromEnd, int least)
    {
        if (!payload.TryGetPropertyValue("messages", out JsonNode? messages)
            || messages is not JsonArray list
            || list.Count < least
            || list[^fromEnd] is not JsonObject message
            || !message.TryGetPropertyValue("content", out JsonNode? content)
            || content is null)
        {
            return null;
        }

        return content switch
        {
            JsonArray blocks => Markable(blocks),
            JsonValue value when value.TryGetValue(out string? text) => Wrap(message, "content", text),
            _ => null
        };
    }

    private static JsonObject? Markable(JsonArray blocks)
    {
        for (int index = blocks.Count - 1; index >= 0; index--)
        {
            if (blocks[index] is JsonObject block
                && (string?)block["type"] is not ("thinking" or "redacted_thinking"))
            {
                return block;
            }
        }

        return null;
    }

    private static int Stamped(JsonObject payload)
    {
        int count = 0;

        foreach (string section in Stampable)
        {
            if (payload[section] is JsonArray items)
            {
                count += Counted(items);
            }
        }

        if (payload["messages"] is JsonArray list)
        {
            foreach (JsonNode? message in list)
            {
                if (message?["content"] is JsonArray blocks)
                {
                    count += Counted(blocks);
                }
            }
        }

        return count;
    }

    private static int Counted(JsonArray items)
    {
        int count = 0;

        foreach (JsonNode? item in items)
        {
            if (item is JsonObject block && block["cache_control"] is not null)
            {
                count++;
            }
        }

        return count;
    }

    private static bool Breakpoint(JsonObject? block)
    {
        if (block is null || block["cache_control"] is not null)
        {
            return false;
        }

        block["cache_control"] = new JsonObject { ["type"] = "ephemeral" };

        return true;
    }

    private static JsonObject? Last(JsonArray array)
    {
        for (int index = array.Count - 1; index >= 0; index--)
        {
            if (array[index] is JsonObject found)
            {
                return found;
            }
        }

        return null;
    }

    private static JsonObject Wrap(JsonObject owner, string property, string? text)
    {
        JsonObject block = new()
        {
            ["type"] = "text",
            ["text"] = text ?? string.Empty
        };

        owner[property] = new JsonArray { block };

        return block;
    }
}
