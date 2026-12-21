using System;
using System.Collections.Generic;
using Microsoft.Extensions.AI;

namespace TY.Modules.Assistant.Models;

public static class ReasoningContents
{
    public static bool Hollow(AIContent content)
    {
        return content is TextReasoningContent reasoning && string.IsNullOrWhiteSpace(reasoning.Text);
    }

    public static bool Carries(ChatMessage message)
    {
        return Carries(message, Hollow);
    }

    public static IEnumerable<ChatMessage> Sendable(IEnumerable<ChatMessage> messages)
    {
        return Sendable(messages, Hollow);
    }

    public static IEnumerable<ChatMessage> Sendable(
        IEnumerable<ChatMessage> messages,
        Func<AIContent, bool> hollow)
    {
        IReadOnlyList<ChatMessage> source = messages as IReadOnlyList<ChatMessage> ?? [.. messages];

        if (!Hollowed(source, hollow))
        {
            return source;
        }

        List<ChatMessage> kept = new(source.Count);

        foreach (ChatMessage message in source)
        {
            if (Trimmed(message, hollow) is { } sendable)
            {
                kept.Add(sendable);
            }
        }

        return kept;
    }

    public static int Prune(IList<ChatMessage> messages)
    {
        int pruned = 0;

        for (int index = messages.Count - 1; index >= 0; index--)
        {
            ChatMessage message = messages[index];

            if (!Carries(message, Hollow))
            {
                continue;
            }

            List<AIContent> kept = Keep(message, Hollow);

            pruned += message.Contents.Count - kept.Count;

            if (kept.Count == 0)
            {
                messages.RemoveAt(index);

                continue;
            }

            message.Contents = kept;
        }

        return pruned;
    }

    private static bool Carries(ChatMessage message, Func<AIContent, bool> hollow)
    {
        foreach (AIContent content in message.Contents)
        {
            if (hollow(content))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Hollowed(IReadOnlyList<ChatMessage> messages, Func<AIContent, bool> hollow)
    {
        foreach (ChatMessage message in messages)
        {
            if (Carries(message, hollow))
            {
                return true;
            }
        }

        return false;
    }

    private static ChatMessage? Trimmed(ChatMessage message, Func<AIContent, bool> hollow)
    {
        if (!Carries(message, hollow))
        {
            return message;
        }

        List<AIContent> kept = Keep(message, hollow);

        if (kept.Count == 0)
        {
            return null;
        }

        ChatMessage sendable = message.Clone();

        sendable.Contents = kept;

        return sendable;
    }

    private static List<AIContent> Keep(ChatMessage message, Func<AIContent, bool> hollow)
    {
        List<AIContent> kept = new(message.Contents.Count);

        foreach (AIContent content in message.Contents)
        {
            if (!hollow(content))
            {
                kept.Add(content);
            }
        }

        return kept;
    }
}
