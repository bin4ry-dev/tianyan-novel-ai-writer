using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Modules.Assistant.Models;

internal static class ReasoningOptionsShape
{
    public static ChatOptions? Without(ChatOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        ChatOptions shaped = options.Clone();

        shaped.Reasoning = null;

        if (options.AdditionalProperties is not { } properties)
        {
            return shaped;
        }

        AdditionalPropertiesDictionary kept = [];

        foreach (KeyValuePair<string, object?> pair in properties)
        {
            if (pair.Key != ReasoningKeys.Effort && pair.Key != ReasoningKeys.Budget)
            {
                kept[pair.Key] = pair.Value;
            }
        }

        shaped.AdditionalProperties = kept.Count == 0 ? null : kept;

        return shaped;
    }
}

internal sealed class ReasoningFallbackChatClient : DelegatingChatClient
{
    private readonly ReasoningSpec _reasoning;

    private readonly bool _unknownIsUnsafe;

    public ReasoningFallbackChatClient(IChatClient inner, ReasoningSpec reasoning, bool unknownIsUnsafe)
        : base(inner)
    {
        _reasoning = reasoning;
        _unknownIsUnsafe = unknownIsUnsafe;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetResponseAsync(messages, Shape(options), cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetStreamingResponseAsync(messages, Shape(options), cancellationToken);
    }

    private ChatOptions? Shape(ChatOptions? options)
    {
        return _reasoning.Suppressed || _unknownIsUnsafe && _reasoning.Dialect is null
            ? ReasoningOptionsShape.Without(options)
            : options;
    }
}
