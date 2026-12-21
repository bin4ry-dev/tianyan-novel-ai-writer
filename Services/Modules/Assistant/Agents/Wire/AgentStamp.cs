using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentStampAgent : DelegatingAIAgent
{
    public AgentStampAgent(AIAgent innerAgent)
        : base(innerAgent)
    {
    }

    protected override Task<AgentResponse> RunCoreAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.RunCoreAsync(Stamped(messages), session, options, cancellationToken);
    }

    protected override IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.RunCoreStreamingAsync(Stamped(messages), session, options, cancellationToken);
    }

    public static List<ChatMessage> Stamped(IEnumerable<ChatMessage> messages)
    {
        List<ChatMessage> stamped = [.. messages];

        foreach (ChatMessage message in stamped)
        {
            if (string.IsNullOrEmpty(message.MessageId))
            {
                message.MessageId = Guid.NewGuid().ToString("N");
            }
        }

        return stamped;
    }
}
