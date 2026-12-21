using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Assistant.Models;

public static class ToolProtocol
{
    public static IReadOnlyList<ChatMessage> Render(
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        string protocol)
    {
        Dictionary<string, string> named = Names(messages);
        List<ChatMessage> rendered = [];
        StringBuilder leading = new();

        Lead(leading, options?.Instructions);

        foreach (ChatMessage message in messages)
        {
            if (message.Role == ChatRole.System)
            {
                Lead(leading, message.Text);

                continue;
            }

            rendered.Add(Converted(message, named));
        }

        Lead(leading, protocol);

        return Merged(Folded(rendered, leading.ToString()));
    }

    public static string Protocol(ChatOptions? options)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            return string.Empty;
        }

        StringBuilder listed = new();

        foreach (AITool tool in tools)
        {
            if (tool is not AIFunctionDeclaration declared)
            {
                continue;
            }

            if (listed.Length > 0)
            {
                listed.Append('\n');
            }

            listed.Append(Declared(declared));
        }

        if (listed.Length == 0)
        {
            return string.Empty;
        }

        StringBuilder protocol = new(ModelsText.DirectiveToolProtocol);

        if (Demanded(options.ToolMode) is { Length: > 0 } demand)
        {
            protocol.Append("\n\n").Append(demand);
        }

        return protocol
            .Append("\n\n")
            .Append(ToolMarkup.ToolsOpen)
            .Append('\n')
            .Append(listed)
            .Append('\n')
            .Append(ToolMarkup.ToolsClose)
            .ToString();
    }

    public static ChatOptions? Shaped(ChatOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        ChatOptions shaped = options.Clone();

        shaped.Tools = null;
        shaped.ToolMode = null;
        shaped.AllowMultipleToolCalls = null;
        shaped.Instructions = null;

        return shaped;
    }

    private static string Declared(AIFunctionDeclaration declared)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();
            writer.WriteString("name", declared.Name);

            if (declared.Description is { Length: > 0 } description)
            {
                writer.WriteString("description", description);
            }

            if (declared.JsonSchema.ValueKind == JsonValueKind.Object)
            {
                writer.WritePropertyName("parameters");
                declared.JsonSchema.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static string Demanded(ChatToolMode? mode)
    {
        return mode switch
        {
            RequiredChatToolMode { RequiredFunctionName: { Length: > 0 } named }
                => ModelsText.DirectiveToolNamed(named),
            RequiredChatToolMode => ModelsText.DirectiveToolRequired,
            _ => string.Empty
        };
    }

    private static Dictionary<string, string> Names(IReadOnlyList<ChatMessage> messages)
    {
        Dictionary<string, string> named = new(StringComparer.Ordinal);

        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                if (content is FunctionCallContent call)
                {
                    named[call.CallId] = call.Name;
                }
            }
        }

        return named;
    }

    private static ChatMessage Converted(ChatMessage message, Dictionary<string, string> named)
    {
        if (!Carries(message))
        {
            return message;
        }

        List<AIContent> contents = [];

        foreach (AIContent content in message.Contents)
        {
            switch (content)
            {
                case FunctionCallContent call:
                    contents.Add(new TextContent(ToolMarkup.Call(call.Name, call.Arguments)));

                    break;

                case FunctionResultContent result:
                    contents.Add(new TextContent(ToolMarkup.Response(
                        named.TryGetValue(result.CallId, out string? name) ? name : result.CallId,
                        Readable(result.Result))));

                    break;

                default:
                    contents.Add(content);

                    break;
            }
        }

        ChatMessage converted = message.Clone();

        converted.Contents = contents;
        converted.Role = message.Role == ChatRole.Tool ? ChatRole.User : message.Role;

        return converted;
    }

    private static bool Carries(ChatMessage message)
    {
        foreach (AIContent content in message.Contents)
        {
            if (content is FunctionCallContent or FunctionResultContent)
            {
                return true;
            }
        }

        return message.Role == ChatRole.Tool;
    }

    private static string Readable(object? result)
    {
        switch (result)
        {
            case null:
                return string.Empty;
            case string text:
                return text;
            case JsonElement { ValueKind: JsonValueKind.String } element:
                return element.GetString() ?? string.Empty;
            case JsonElement element:
                return JsonText.Readable(element);
        }

        try
        {
            return JsonSerializer.Serialize(result, AIJsonUtilities.DefaultOptions.GetTypeInfo(typeof(object)));
        }
        catch (NotSupportedException)
        {
            return result.ToString() ?? string.Empty;
        }
    }

    private static void Lead(StringBuilder leading, string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (leading.Length > 0)
        {
            leading.Append("\n\n");
        }

        leading.Append(text);
    }

    private static List<ChatMessage> Folded(List<ChatMessage> messages, string leading)
    {
        if (leading.Length == 0)
        {
            return messages;
        }

        for (int index = 0; index < messages.Count; index++)
        {
            if (messages[index].Role != ChatRole.User)
            {
                continue;
            }

            ChatMessage folded = messages[index].Clone();

            folded.Contents = [new TextContent(leading + "\n\n"), .. messages[index].Contents];
            messages[index] = folded;

            return messages;
        }

        messages.Insert(0, new ChatMessage(ChatRole.User, leading));

        return messages;
    }

    private static List<ChatMessage> Merged(List<ChatMessage> messages)
    {
        List<ChatMessage> merged = [];

        foreach (ChatMessage message in messages)
        {
            if (merged.Count == 0 || merged[^1].Role != message.Role)
            {
                merged.Add(message);

                continue;
            }

            ChatMessage carrier = merged[^1].Clone();

            carrier.Contents = [.. merged[^1].Contents, .. message.Contents];
            merged[^1] = carrier;
        }

        return merged;
    }
}
