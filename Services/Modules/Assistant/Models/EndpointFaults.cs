using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Models;

internal static class EndpointFaults
{
    public static ModelEndpointException? FromOpenAI(Exception failure, string apiKey)
    {
        return Walk(failure, apiKey, static (walked, key) => walked switch
        {
            ClientResultException { Status: > 0 } served =>
                new Reply((HttpStatusCode)served.Status, Body(served), key, RetryAt(served)),
            _ => null
        });
    }

    public static ModelEndpointException? FromAnthropic(Exception failure, string apiKey)
    {
        return Walk(failure, apiKey, static (walked, key) => walked switch
        {
            Anthropic.Exceptions.AnthropicApiException served =>
                new Reply(served.StatusCode, served.ResponseBody ?? string.Empty, key),
            _ => null
        });
    }

    public static ModelEndpointException? FromGemini(Exception failure, string apiKey)
    {
        return Walk(failure, apiKey, static (walked, key) => walked switch
        {
            Google.GenAI.ClientError served => new Reply((HttpStatusCode)served.StatusCode, served.Message, key),
            Google.GenAI.ServerError served => new Reply((HttpStatusCode)served.StatusCode, served.Message, key),
            _ => null
        });
    }

    private readonly record struct Reply(HttpStatusCode Status, string Body, string ApiKey, DateTimeOffset? RetryAt = null);

    private static DateTimeOffset? RetryAt(ClientResultException served)
    {
        if (served.GetRawResponse()?.Headers.TryGetValue("Retry-After", out string? value) == true
            && System.Net.Http.Headers.RetryConditionHeaderValue.TryParse(value, out var retry))
        {
            return retry.Date ?? (retry.Delta is { } delta ? DateTimeOffset.UtcNow.Add(delta) : null);
        }

        return null;
    }

    private static ModelEndpointException? Walk(
        Exception failure,
        string apiKey,
        Func<Exception, string, Reply?> read)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is ModelEndpointException)
            {
                return null;
            }

            if (read(walked, apiKey) is { } answered)
            {
                return new ModelEndpointException(
                    answered.Status,
                    ModelFaults.Quote(answered.Body, answered.ApiKey),
                    walked) { RetryAt = answered.RetryAt };
            }
        }

        return null;
    }

    private static string Body(ClientResultException served)
    {
        try
        {
            return served.GetRawResponse()?.Content?.ToString() ?? served.Message;
        }
        catch (InvalidOperationException)
        {
            return served.Message;
        }
    }
}

internal sealed class EndpointFaultChatClient : DelegatingChatClient
{
    private readonly Func<Exception, ModelEndpointException?> _read;

    public EndpointFaultChatClient(IChatClient inner, Func<Exception, ModelEndpointException?> read)
        : base(inner)
    {
        _read = read;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        catch (Exception failure) when (_read(failure) is { } normalized)
        {
            throw normalized;
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IAsyncEnumerator<ChatResponseUpdate> stream = base
            .GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        try
        {
            while (true)
            {
                bool more;

                try
                {
                    more = await stream.MoveNextAsync();
                }
                catch (Exception failure) when (_read(failure) is { } normalized)
                {
                    throw normalized;
                }

                if (!more)
                {
                    break;
                }

                yield return stream.Current;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }
}

internal sealed class EndpointFaultEmbeddingGenerator : DelegatingEmbeddingGenerator<string, Embedding<float>>
{
    private readonly Func<Exception, ModelEndpointException?> _read;

    public EndpointFaultEmbeddingGenerator(
        IEmbeddingGenerator<string, Embedding<float>> inner,
        Func<Exception, ModelEndpointException?> read)
        : base(inner)
    {
        _read = read;
    }

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GenerateAsync(values, options, cancellationToken);
        }
        catch (Exception failure) when (_read(failure) is { } normalized)
        {
            throw normalized;
        }
    }
}
