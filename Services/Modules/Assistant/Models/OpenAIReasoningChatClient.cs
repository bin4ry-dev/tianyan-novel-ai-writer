using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using OpenAI.Chat;
using TY.Modules.Assistant.Models;
using ChatMessage = Microsoft.Extensions.AI.ChatMessage;

namespace TY.Services.Modules.Assistant.Models;

internal sealed class OpenAIReasoningChatClient : DelegatingChatClient
{
    public const string PriorityTier = "priority";

    private readonly ReasoningSpec _reasoning;

    private readonly bool _fast;

    public OpenAIReasoningChatClient(IChatClient inner, ReasoningSpec reasoning, bool fast)
        : base(inner)
    {
        _reasoning = reasoning;
        _fast = fast;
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
        string effort = Raw(options);

        if (effort.Length == 0 && !_fast)
        {
            return options;
        }

        ChatOptions shaped = options?.Clone() ?? new ChatOptions();

#pragma warning disable OPENAI001
        shaped.RawRepresentationFactory = _ =>
        {
            ChatCompletionOptions native = new();

            if (effort.Length > 0)
            {
                native.ReasoningEffortLevel = new ChatReasoningEffortLevel(effort);
            }

            if (_fast)
            {
                native.ServiceTier = new ChatServiceTier(PriorityTier);
            }

            return native;
        };
#pragma warning restore OPENAI001

        return shaped;
    }

    private string Raw(ChatOptions? options)
    {
        if (options?.AdditionalProperties?.TryGetValue(ReasoningKeys.Effort, out object? carried) == true
            && carried is string wanted
            && wanted.Length > 0)
        {
            return wanted;
        }

        return _reasoning.Speaks && ReasoningEfforts.NeedsRawValue(_reasoning.Effort)
            ? _reasoning.Effort
            : string.Empty;
    }
}
