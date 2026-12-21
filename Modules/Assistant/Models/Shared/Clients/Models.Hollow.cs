using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Modules.Assistant.Models;

public static class HollowContents
{
    public static bool Hollow(AIContent content)
    {
        return content switch
        {
            TextReasoningContent reasoning => string.IsNullOrWhiteSpace(reasoning.Text),
            TextContent text => text.Text.Length == 0,
            _ => false
        };
    }
}

public sealed class HollowContentChatClient : DelegatingChatClient
{
    private readonly Func<AIContent, bool> _hollow;

    public HollowContentChatClient(IChatClient inner, Func<AIContent, bool>? hollow = null)
        : base(inner)
    {
        _hollow = hollow ?? HollowContents.Hollow;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetResponseAsync(
            ReasoningContents.Sendable(messages, _hollow),
            options,
            cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetStreamingResponseAsync(
            ReasoningContents.Sendable(messages, _hollow),
            options,
            cancellationToken);
    }
}
