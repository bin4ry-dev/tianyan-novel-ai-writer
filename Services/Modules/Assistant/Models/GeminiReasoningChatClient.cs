using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

internal sealed class GeminiReasoningChatClient : DelegatingChatClient
{
    private readonly ReasoningSpec _reasoning;

    public GeminiReasoningChatClient(IChatClient inner, ReasoningSpec reasoning)
        : base(inner)
    {
        _reasoning = reasoning;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetResponseAsync(
            ReasoningContents.Sendable(messages, Hollow),
            Shape(options),
            cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetStreamingResponseAsync(
            ReasoningContents.Sendable(messages, Hollow),
            Shape(options),
            cancellationToken);
    }

    private ChatOptions? Shape(ChatOptions? options)
    {
        if (_reasoning.Dialect is null)
        {
            return ReasoningOptionsShape.Without(options);
        }

        if (!_reasoning.Speaks)
        {
            return options;
        }

        ThinkingConfig? thinking = Thinking(options);

        if (thinking is null)
        {
            return options;
        }

        ChatOptions shaped = options?.Clone() ?? new ChatOptions();

        shaped.RawRepresentationFactory = _ => new GenerateContentConfig { ThinkingConfig = thinking };

        return shaped;
    }

    private ThinkingConfig? Thinking(ChatOptions? options)
    {
        bool? thoughts = _reasoning.ShowThinking;

        if (_reasoning.Dialect == ReasoningDialect.Budget)
        {
            int? budget = Budget(options);

            return budget is null
                ? null
                : new ThinkingConfig { ThinkingBudget = budget, IncludeThoughts = thoughts };
        }

        return Wanted(options) switch
        {
            ReasoningEfforts.Minimal => Levelled(ThinkingLevel.Minimal, thoughts),
            ReasoningEfforts.Low => Levelled(ThinkingLevel.Low, thoughts),
            ReasoningEfforts.Medium => Levelled(ThinkingLevel.Medium, thoughts),
            ReasoningEfforts.High or ReasoningEfforts.ExtraHigh or ReasoningEfforts.Max
                => Levelled(ThinkingLevel.High, thoughts),
            _ => null
        };
    }

    private static ThinkingConfig Levelled(ThinkingLevel level, bool? thoughts)
    {
        return new ThinkingConfig { ThinkingLevel = level, IncludeThoughts = thoughts };
    }

    private int? Budget(ChatOptions? options)
    {
        if (options?.AdditionalProperties?.TryGetValue(ReasoningKeys.Budget, out object? carried) == true
            && carried is int wanted)
        {
            return wanted;
        }

        return _reasoning.Budget;
    }

    private string Wanted(ChatOptions? options)
    {
        if (options?.AdditionalProperties?.TryGetValue(ReasoningKeys.Effort, out object? carried) == true
            && carried is string raw
            && raw.Length > 0)
        {
            return raw;
        }

        return _reasoning.Effort;
    }

    private static bool Hollow(AIContent content)
    {
        return HollowContents.Hollow(content)
            || content.GetType() == typeof(AIContent) && content.RawRepresentation is Part part && !Carries(part);
    }

    private static bool Carries(Part part)
    {
        return part.Text is { Length: > 0 }
            || part.InlineData is not null
            || part.FileData is not null
            || part.FunctionCall is not null
            || part.FunctionResponse is not null
            || part.ExecutableCode is not null
            || part.CodeExecutionResult is not null
            || part.ToolCall is not null
            || part.ToolResponse is not null;
    }
}
