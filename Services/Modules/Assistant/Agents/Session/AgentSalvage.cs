using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentSalvage
{
    private readonly List<AgentResponseUpdate> _updates = [];

    private bool _finished;

    public void Absorb(AgentResponseUpdate update)
    {
        if (!_finished)
        {
            _updates.Add(update);
        }
    }

    public void Finish()
    {
        _finished = true;

        _updates.Clear();
        _updates.TrimExcess();
    }

    public IReadOnlyList<ChatMessage> Taken(string authorName)
    {
        if (_finished || _updates.Count == 0)
        {
            return [];
        }

        List<ChatMessage> said = [];

        foreach (ChatMessage message in _updates.ToAgentResponse().Messages)
        {
            List<AIContent> kept = [.. message.Contents.Where(Kept)];

            if (kept.Count == 0 || (message.Role == ChatRole.Assistant && !kept.Any(Acted)))
            {
                continue;
            }

            message.Contents = kept;
            message.MessageId = message.MessageId is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N");
            message.AuthorName ??= authorName;

            said.Add(message);
        }

        _updates.Clear();
        _updates.TrimExcess();

        AgentRepair.Mend(said, AgentRepairMode.Keep);

        return said;
    }

    public FunctionResultContent? Result(string callId)
    {
        foreach (AgentResponseUpdate update in _updates)
        {
            foreach (AIContent content in update.Contents)
            {
                if (content is FunctionResultContent result
                    && string.Equals(result.CallId, callId, StringComparison.Ordinal))
                {
                    return result;
                }
            }
        }

        return null;
    }

    public static int Into(List<ChatMessage> history, IReadOnlyList<ChatMessage> said)
    {
        HashSet<string> known = new(
            history.Select(message => message.MessageId).OfType<string>(),
            StringComparer.Ordinal);

        int added = 0;

        foreach (ChatMessage message in said)
        {
            if (message.MessageId is { Length: > 0 } id && !known.Add(id))
            {
                continue;
            }

            history.Add(message);

            added++;
        }

        return added;
    }

    private static bool Kept(AIContent content)
    {
        return content switch
        {
            TextReasoningContent reasoning => !string.IsNullOrWhiteSpace(reasoning.Text),
            TextContent text => text.Text.Length > 0,
            FunctionCallContent or FunctionResultContent or ToolApprovalRequestContent => true,
            _ => false
        };
    }

    private static bool Acted(AIContent content)
    {
        return content is TextContent or FunctionCallContent or ToolApprovalRequestContent;
    }
}
