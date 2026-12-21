using System;
using System.ClientModel;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Assistant.Models;

internal sealed class ResponsesFallbackChatClient : DelegatingChatClient
{
    private readonly Func<IChatClient> _chat;

    private readonly ModelLearningStore _learning;

    private readonly ModelLearningScope _scope;

    private readonly ILogger _logger;

    private IChatClient? _fallback;
    private readonly object _gate = new();
    private bool _disposed;

    public ResponsesFallbackChatClient(
        IChatClient responses,
        Func<IChatClient> chat,
        ModelLearningStore learning,
        ModelLearningScope scope,
        ILogger logger)
        : base(responses)
    {
        _chat = chat;
        _learning = learning;
        _scope = scope;
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];

        try
        {
            return await base.GetResponseAsync(carried, options, cancellationToken);
        }
        catch (Exception failure) when (ShouldFallback(failure, cancellationToken))
        {
            await LearnAsync();

            return await Chat().GetResponseAsync(carried, options, cancellationToken);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> carried = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        IAsyncEnumerator<ChatResponseUpdate>? stream = null;
        bool yielded = false;
        bool downgrade = false;

        try
        {
            stream = base.GetStreamingResponseAsync(carried, options, cancellationToken).GetAsyncEnumerator(cancellationToken);

            while (true)
            {
                ChatResponseUpdate update;

                try
                {
                    if (!await stream.MoveNextAsync())
                    {
                        break;
                    }

                    update = stream.Current;
                }
                catch (Exception failure) when (!yielded && ShouldFallback(failure, cancellationToken))
                {
                    downgrade = true;

                    break;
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

        if (!downgrade)
        {
            yield break;
        }

        await LearnAsync();

        await foreach (ChatResponseUpdate update in
            Chat().GetStreamingResponseAsync(carried, options, cancellationToken))
        {
            yield return update;
        }
    }

    private IChatClient Chat()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _fallback ??= _chat();
        }
    }

    private async Task LearnAsync()
    {
        _logger.LogWarning(
            "端点没有 Responses 接口，改走 Chat Completions 并记住：{Provider} {Model}",
            _scope.ProviderKey,
            _scope.ModelId);

        await _learning.LearnAsync(_scope, RejectedCapability.Responses);
    }

    private static bool ShouldFallback(Exception failure, CancellationToken cancellationToken)
    {
        if (ModelFailover.Cancelled(failure, cancellationToken))
        {
            return false;
        }

        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is ClientResultException served && served.Status is 404 or 405)
            {
                return true;
            }

            if (walked is HttpRequestException request
                && request.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed)
            {
                return true;
            }
        }

        return false;
    }

    protected override void Dispose(bool disposing)
    {
        IChatClient? fallback;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            fallback = _fallback;
            _fallback = null;
        }

        try
        {
            if (disposing)
            {
                fallback?.Dispose();
            }
        }
        finally
        {
            base.Dispose(disposing);
        }
    }
}
