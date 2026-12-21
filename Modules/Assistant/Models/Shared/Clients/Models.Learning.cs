using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Modules.Assistant.Models;

public sealed class LearningChatClient : DelegatingChatClient
{
    private readonly ModelLearningStore _store;

    private readonly ModelLearningScope _scope;

    private readonly ReasoningSpec _reasoning;

    public LearningChatClient(
        IChatClient inner,
        ModelLearningStore store,
        ModelLearningScope scope,
        ReasoningSpec reasoning)
        : base(inner)
    {
        _store = store;
        _scope = scope;
        _reasoning = reasoning;
    }

    public LearningChatClient(
        IChatClient inner,
        ModelLearningStore store,
        string providerKey,
        string modelId,
        ReasoningSpec reasoning)
        : this(inner, store, ModelLearningScope.Legacy(providerKey, modelId), reasoning)
    {
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        ChatOptions? shaped = Shape(options);

        try
        {
            ChatResponse response = await base.GetResponseAsync(carried, shaped, cancellationToken);

            await JudgeAsync(shaped, response.Text);

            return response;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            if (await Learn(failure, options) is { } rejected)
            {
                ChatOptions? retried = Retried(options, rejected);
                ChatResponse response = await base.GetResponseAsync(carried, retried, cancellationToken);

                await JudgeAsync(retried, response.Text);

                return response;
            }

            throw;
        }
    }

    private async Task JudgeAsync(ChatOptions? sent, string? text)
    {
        if (sent?.ResponseFormat is not ChatResponseFormatJson)
        {
            return;
        }

        if (StructuredReplies.LooksJson(text))
        {
            _store.Obeyed(_scope);

            return;
        }

        await _store.StrikeAsync(_scope);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        ChatOptions? requestOptions = Shape(options);
        IAsyncEnumerator<ChatResponseUpdate>? stream = null;
        bool yielded = false;

        try
        {
            while (true)
            {
                ChatResponseUpdate? update = null;
                bool finished = false;

                try
                {
                    stream ??= base
                        .GetStreamingResponseAsync(carried, requestOptions, cancellationToken)
                        .GetAsyncEnumerator(cancellationToken);

                    if (!await stream.MoveNextAsync())
                    {
                        finished = true;
                    }
                    else
                    {
                        update = stream.Current;
                    }
                }
                catch (Exception failure) when (failure is not OperationCanceledException)
                {
                    RejectedCapability? rejected = await Learn(failure, options);

                    if (rejected is null || yielded)
                    {
                        throw;
                    }

                    if (stream is not null)
                    {
                        await stream.DisposeAsync();
                        stream = null;
                    }

                    requestOptions = Retried(options, rejected.Value);

                    continue;
                }

                if (finished)
                {
                    break;
                }

                if (update is null)
                {
                    continue;
                }

                yielded = true;

                yield return update;
            }
        }
        finally
        {
            if (stream is not null)
            {
                await stream.DisposeAsync();
            }
        }
    }

    private ChatOptions? Shape(ChatOptions? options)
    {
        if (options is null)
        {
            return null;
        }

        if (options.ResponseFormat is not ChatResponseFormatJson)
        {
            return options;
        }

        ChatResponseFormat? format = Formatted(options.ResponseFormat, _store.Find(_scope).Structured);

        if (ReferenceEquals(format, options.ResponseFormat))
        {
            return options;
        }

        ChatOptions shaped = options.Clone();

        shaped.ResponseFormat = format;

        return shaped;
    }

    private static ChatResponseFormat? Formatted(ChatResponseFormat? asked, StructuredTier tier)
    {
        if (asked is not ChatResponseFormatJson json)
        {
            return asked;
        }

        return tier switch
        {
            StructuredTier.Prompt => null,
            StructuredTier.JsonMode => json.Schema is null ? asked : ChatResponseFormat.Json,
            _ => asked
        };
    }

    private static bool HasReasoning(ChatOptions? options)
    {
        return options?.Reasoning is not null
            || options?.AdditionalProperties?.ContainsKey(ReasoningKeys.Effort) == true
            || options?.AdditionalProperties?.ContainsKey(ReasoningKeys.Budget) == true;
    }

    private async Task<RejectedCapability?> Learn(Exception failure, ChatOptions? options)
    {
        if (ModelFailover.IsClientFault(failure) || RejectionWords.Read(failure) is not { } rejected)
        {
            return null;
        }

        bool retry = rejected switch
        {
            RejectedCapability.Reasoning => !_reasoning.Suppressed
                && (_reasoning.Speaks || HasReasoning(options)),
            RejectedCapability.Schema or RejectedCapability.JsonMode => options?.ResponseFormat is not null
                && _store.Find(_scope).Structured != StructuredTier.Prompt,
            RejectedCapability.Cache => true,
            _ => false
        };

        if (retry && rejected == RejectedCapability.Reasoning)
        {
            _reasoning.Suppress();
        }

        await _store.LearnAsync(_scope, rejected);

        return retry ? rejected : null;
    }

    private ChatOptions? Retried(ChatOptions? options, RejectedCapability rejected)
    {
        ChatOptions? shaped = Shape(options);

        return rejected == RejectedCapability.Reasoning
            ? ReasoningOptionsShape.Without(shaped)
            : shaped;
    }
}
