using System;
using System.Collections.Generic;
using Microsoft.Extensions.AI;

namespace TY.Services.Modules.Assistant.Agents;

public enum AgentRepairMode
{
    Keep,
    Seal
}

public sealed record AgentRepairReport(int Orphaned, int Dangling, int Closed)
{
    public static AgentRepairReport None { get; } = new(0, 0, 0);

    public bool Mended => Orphaned > 0 || Dangling > 0 || Closed > 0;
}

public static class AgentRepair
{
    private const string Interrupted =
        "[Interrupted] This tool call did not finish and its result is unavailable. Call the tool again if you still need it.";

    public static AgentRepairReport Mend(IList<ChatMessage> messages, AgentRepairMode mode)
    {
        if (messages.Count == 0)
        {
            return AgentRepairReport.None;
        }

        int closed = mode == AgentRepairMode.Seal ? Seal(messages) : 0;
        int orphaned = Strip(messages);
        int dangling = Fill(messages, mode);

        return new AgentRepairReport(orphaned, dangling, closed);
    }

    private static int Seal(IList<ChatMessage> messages)
    {
        HashSet<string> waiting = Waiting(messages);

        return waiting.Count == 0 ? 0 : Remove(messages, content => Gated(content, waiting));
    }

    private static int Strip(IList<ChatMessage> messages)
    {
        HashSet<string> called = Called(messages);

        return Remove(messages, content => Stray(content, called));
    }

    private static int Fill(IList<ChatMessage> messages, AgentRepairMode mode)
    {
        HashSet<string> settled = Settled(messages);
        HashSet<string> waiting = mode == AgentRepairMode.Keep ? Waiting(messages) : [];
        int filled = 0;

        for (int index = messages.Count - 1; index >= 0; index--)
        {
            List<AIContent>? owed = Owed(messages[index], settled, waiting);

            if (owed is null)
            {
                continue;
            }

            messages.Insert(index + 1, new ChatMessage(ChatRole.Tool, owed));

            filled += owed.Count;
        }

        return filled;
    }

    private static List<AIContent>? Owed(
        ChatMessage message,
        HashSet<string> settled,
        HashSet<string> waiting)
    {
        List<AIContent>? owed = null;

        foreach (AIContent content in message.Contents)
        {
            if (Invoked(content) is not { Length: > 0 } callId
                || settled.Contains(callId)
                || waiting.Contains(callId))
            {
                continue;
            }

            settled.Add(callId);
            owed ??= [];
            owed.Add(new FunctionResultContent(callId, Interrupted));
        }

        return owed;
    }

    private static string? Invoked(AIContent content)
    {
        return content switch
        {
            FunctionCallContent call => call.CallId,
            ToolApprovalRequestContent request => request.ToolCall.CallId,
            _ => null
        };
    }

    private static bool Gated(AIContent content, HashSet<string> waiting)
    {
        return content switch
        {
            ToolApprovalRequestContent request => Known(request.ToolCall.CallId, waiting),
            FunctionCallContent call => Known(call.CallId, waiting),
            _ => false
        };
    }

    private static bool Stray(AIContent content, HashSet<string> called)
    {
        return content switch
        {
            FunctionResultContent result => !Known(result.CallId, called),
            ToolApprovalResponseContent response => !Known(response.ToolCall.CallId, called),
            WebSearchToolResultContent found => !Known(found.CallId, called),
            _ => false
        };
    }

    private static bool Known(string? callId, HashSet<string> ids)
    {
        return callId is { Length: > 0 } settled && ids.Contains(settled);
    }

    private static HashSet<string> Called(IEnumerable<ChatMessage> messages)
    {
        HashSet<string> called = new(StringComparer.Ordinal);

        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case FunctionCallContent call:
                        Add(called, call.CallId);

                        break;

                    case ToolApprovalRequestContent request:
                        Add(called, request.ToolCall.CallId);

                        break;

                    case WebSearchToolCallContent searching:
                        Add(called, searching.CallId);

                        break;
                }
            }
        }

        return called;
    }

    private static HashSet<string> Settled(IEnumerable<ChatMessage> messages)
    {
        HashSet<string> settled = new(StringComparer.Ordinal);

        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                if (content is FunctionResultContent result)
                {
                    Add(settled, result.CallId);
                }
            }
        }

        return settled;
    }

    private static HashSet<string> Waiting(IEnumerable<ChatMessage> messages)
    {
        HashSet<string> asked = new(StringComparer.Ordinal);
        HashSet<string> answered = new(StringComparer.Ordinal);

        foreach (ChatMessage message in messages)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case ToolApprovalRequestContent request:
                        Add(asked, request.ToolCall.CallId);

                        break;

                    case ToolApprovalResponseContent response:
                        Add(answered, response.ToolCall.CallId);

                        break;
                }
            }
        }

        asked.ExceptWith(answered);

        return asked;
    }

    public static int Interrupt(
        List<ChatMessage> history,
        ChatMessage answered,
        Func<string, FunctionResultContent?> recovered,
        Func<string, string> interrupted)
    {
        HashSet<string> approved = new(StringComparer.Ordinal);

        foreach (AIContent content in answered.Contents)
        {
            if (content is ToolApprovalResponseContent { Approved: true } response)
            {
                Add(approved, response.ToolCall.CallId);
            }
        }

        approved.ExceptWith(Settled(history));

        if (approved.Count == 0)
        {
            return 0;
        }

        HashSet<string> settled = new(StringComparer.Ordinal);

        for (int index = history.Count - 1; index >= 0; index--)
        {
            ChatMessage message = history[index];
            List<AIContent> kept = new(message.Contents.Count);
            List<AIContent> results = [];

            foreach (AIContent content in message.Contents)
            {
                if (content is ToolApprovalRequestContent { ToolCall: FunctionCallContent call }
                    && call.CallId is { Length: > 0 } callId
                    && approved.Contains(callId)
                    && settled.Add(callId))
                {
                    kept.Add(call);
                    results.Add(recovered(callId) ?? new FunctionResultContent(callId, interrupted(call.Name)));

                    continue;
                }

                kept.Add(content);
            }

            if (results.Count == 0)
            {
                continue;
            }

            message.Contents = kept;
            history.Insert(index + 1, new ChatMessage(ChatRole.Tool, results));
        }

        if (settled.Count > 0)
        {
            Remove(history, content => content is ToolApprovalResponseContent response
                && Known(response.ToolCall.CallId, settled));
        }

        return settled.Count;
    }

    private static void Add(HashSet<string> ids, string? callId)
    {
        if (callId is { Length: > 0 } settled)
        {
            ids.Add(settled);
        }
    }

    private static int Remove(IList<ChatMessage> messages, Func<AIContent, bool> unwanted)
    {
        int removed = 0;

        for (int index = messages.Count - 1; index >= 0; index--)
        {
            ChatMessage message = messages[index];
            IList<AIContent> contents = message.Contents;
            List<AIContent>? kept = null;

            for (int position = 0; position < contents.Count; position++)
            {
                AIContent content = contents[position];

                if (unwanted(content))
                {
                    removed++;

                    if (kept is null)
                    {
                        kept = new List<AIContent>(contents.Count);

                        for (int earlier = 0; earlier < position; earlier++)
                        {
                            kept.Add(contents[earlier]);
                        }
                    }

                    continue;
                }

                kept?.Add(content);
            }

            if (kept is null)
            {
                continue;
            }

            if (kept.Count == 0)
            {
                messages.RemoveAt(index);

                continue;
            }

            message.Contents = kept;
        }

        return removed;
    }
}
