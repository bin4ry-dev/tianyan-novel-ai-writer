using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentGrantChatClient : DelegatingChatClient
{
    private readonly Func<string, bool> _granted;

    public AgentGrantChatClient(IChatClient inner, Func<string, bool> granted)
        : base(inner)
    {
        _granted = granted;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetResponseAsync(messages, Granted(options), cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetStreamingResponseAsync(messages, Granted(options), cancellationToken);
    }

    private ChatOptions? Granted(ChatOptions? options)
    {
        if (options?.Tools is not { Count: > 0 } tools)
        {
            return options;
        }

        List<AITool>? rewritten = null;

        for (int index = 0; index < tools.Count; index++)
        {
            if (tools[index] is not AIFunction function
                || function.GetService<ApprovalRequiredAIFunction>() is null
                || !_granted(function.Name))
            {
                continue;
            }

            rewritten ??= [.. tools];
            rewritten[index] = new AgentGrantedFunction(function);
        }

        if (rewritten is null)
        {
            return options;
        }

        ChatOptions copied = options.Clone();

        copied.Tools = rewritten;

        return copied;
    }
}

public sealed class AgentGrantedFunction : DelegatingAIFunction
{
    public AgentGrantedFunction(AIFunction inner)
        : base(inner)
    {
    }

    public override object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceType == typeof(ApprovalRequiredAIFunction)
            ? null
            : base.GetService(serviceType, serviceKey);
    }
}
