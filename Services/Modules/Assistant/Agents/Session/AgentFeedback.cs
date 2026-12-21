using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

internal static class AgentFeedback
{
    private const string Key = "ty.diagnostic";

    public static ChatMessage Message(GenerationDiagnostic diagnostic, IAgentDirectives directives)
    {
        ChatMessage message = AgentHistory.Directed(directives.Feedback(diagnostic));
        message.MessageId = Guid.NewGuid().ToString("N");
        message.CreatedAt = DateTimeOffset.UtcNow;
        message.AdditionalProperties![Key] = GenerationDiagnostics.Pack(diagnostic);

        return message;
    }

    public static GenerationDiagnostic? Read(ChatMessage message)
    {
        if (message.AdditionalProperties?.TryGetValue(Key, out object? raw) != true)
        {
            return null;
        }

        string? packed = raw switch
        {
            string text => text,
            JsonElement { ValueKind: JsonValueKind.String } json => json.GetString(),
            _ => null
        };

        return packed is null ? new(GenerationCause.Unknown) : GenerationDiagnostics.Unpack(packed);
    }

    public static bool Remember(AgentHandle handle, GenerationDiagnostic diagnostic, IAgentDirectives directives)
    {
        List<ChatMessage> history = handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? current)
            && current is not null
                ? current
                : [];

        bool changed = false;

        for (int index = history.Count - 1; index >= 0; index--)
        {
            ChatMessage message = history[index];
            GenerationDiagnostic? previous = Read(message);

            if (diagnostic.Cause == GenerationCause.FirstResponseTimeout && previous?.Cause == GenerationCause.Cancelled)
            {
                history.RemoveAt(index);
                changed = true;
                continue;
            }

            if (previous == diagnostic)
            {
                if (changed)
                {
                    handle.Session.SetInMemoryChatHistory(history);
                    handle.Saved = false;
                }

                return changed;
            }

            if (message.Role == ChatRole.User
                && message.AdditionalProperties?.ContainsKey(AgentHistory.DirectiveKey) != true
                && message.Text.Length > 0)
            {
                break;
            }
        }

        history.Add(Message(diagnostic, directives));
        handle.Session.SetInMemoryChatHistory(history);
        handle.Saved = false;

        return true;
    }
}
