using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public sealed record ModelEndpoint(
    string ProviderKey,
    string ProtocolKey,
    string BaseUrl,
    string ApiKey,
    string ModelId)
{
    public string ChatPath { get; init; } = string.Empty;

    public int MaxOutput { get; init; } = ModelsOptions.MinimumOutput;

    public ReasoningSpec Reasoning { get; init; } = ReasoningSpec.Silent;

    public bool Fast { get; init; }

    public CacheDialect Cache { get; init; }

    public IReadOnlyList<ProtocolHeader> Headers { get; init; } = [];
}

public interface IChatClientSource
{
    string ProtocolKey { get; }

    IChatClient CreateChat(ModelEndpoint endpoint, HttpClient client);
}

public interface IEmbeddingSource
{
    string ProtocolKey { get; }

    IEmbeddingGenerator<string, Embedding<float>> CreateEmbedding(ModelEndpoint endpoint, HttpClient client);
}

public sealed record ImageRequest(string Prompt)
{
    public int Count { get; init; } = 1;

    public int Width { get; init; }

    public int Height { get; init; }
}

public sealed record ImageResult(string MediaType, ReadOnlyMemory<byte> Bytes, string Location);

public interface IImageClient
{
    Task<IReadOnlyList<ImageResult>> DrawAsync(ImageRequest request, CancellationToken cancellationToken);
}

public interface IImageSource
{
    string ProtocolKey { get; }

    IImageClient CreateImage(ModelEndpoint endpoint, HttpClient client);
}

public sealed record RerankRequest(string Query, IReadOnlyList<string> Documents)
{
    public int? TopCount { get; init; }
}

public sealed record RerankMatch(int Index, double Score);

public interface IRerankClient
{
    Task<IReadOnlyList<RerankMatch>> RankAsync(RerankRequest request, CancellationToken cancellationToken);
}

public interface IRerankSource
{
    string ProtocolKey { get; }

    IRerankClient CreateRerank(ModelEndpoint endpoint, HttpClient client);
}

public sealed record ModelSources(
    IEnumerable<IChatClientSource> Chats,
    IEnumerable<IEmbeddingSource> Embeddings,
    IEnumerable<IImageSource> Images,
    IEnumerable<IRerankSource> Reranks);

public interface IChatClientFactory
{
    int Revision { get; }

    ModelIdlePolicy Idle { get; }

    bool TryCreate(
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile);

    bool TryCreatePicked(
        ModelPurpose purpose,
        ModelReference reference,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile);

    bool TryCreateFor(
        ModelPurpose purpose,
        [NotNullWhen(true)] out IChatClient? client,
        [NotNullWhen(true)] out ModelProfile? profile);

    bool TryProfileFor(ModelPurpose purpose, [NotNullWhen(true)] out ModelProfile? profile);

    bool CanCreateFor(ModelPurpose purpose)
    {
        return TryProfileFor(purpose, out _);
    }
}

public interface IEmbeddingFactory
{
    bool TryCreateEmbedding(
        ModelReference reference,
        [NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator);

    bool TryCreateEmbeddingFor([NotNullWhen(true)] out IEmbeddingGenerator<string, Embedding<float>>? generator);
}

public interface IImageFactory
{
    bool TryCreateImage(ModelReference reference, [NotNullWhen(true)] out IImageClient? client);

    bool TryCreateImageFor([NotNullWhen(true)] out IImageClient? client);
}

public interface IRerankFactory
{
    bool TryCreateRerank(ModelReference reference, [NotNullWhen(true)] out IRerankClient? client);

    bool TryCreateRerankFor([NotNullWhen(true)] out IRerankClient? client);
}

public sealed class ModelConcurrency
{
    private readonly object _gate = new();
    private readonly Dictionary<(string Provider, string Address, int Permits), Shared> _limits = [];

    public IChatClient Wrap(IChatClient inner, string provider, string address, int permits)
    {
        var key = (provider, address, permits);

        lock (_gate)
        {
            if (!_limits.TryGetValue(key, out Shared? shared))
            {
                shared = new Shared(permits);
                _limits[key] = shared;
            }

            shared.Users++;

            return new ConcurrencyChatClient(inner, shared.Limiter,
                () => Release(key, shared), () =>
                {
                    lock (_gate)
                    {
                        shared.Users++;
                    }
                });
        }
    }

    private void Release((string Provider, string Address, int Permits) key, Shared shared)
    {
        lock (_gate)
        {
            if (--shared.Users == 0)
            {
                _limits.Remove(key);
                shared.Limiter.Dispose();
            }
        }
    }

    private sealed class Shared(int permits)
    {
        public int Users;

        public ConcurrencyLimiter Limiter { get; } = new(new ConcurrencyLimiterOptions
        {
            PermitLimit = permits,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = int.MaxValue
        });
    }
}

public sealed class ConcurrencyChatClient : DelegatingChatClient
{
    private readonly ConcurrencyLimiter _limiter;

    private readonly Action _release;

    private int _disposed;

    private readonly object _gate = new();

    private readonly Action? _retain;

    internal ConcurrencyChatClient(IChatClient inner, ConcurrencyLimiter limiter, Action release, Action retain)
        : base(inner)
    {
        _limiter = limiter;
        _release = release;
        _retain = retain;
    }

    private void Begin()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed != 0, this);
            _retain?.Invoke();
        }
    }

    private void End()
    {
        if (_retain is not null)
        {
            _release();
        }
    }

    public ConcurrencyChatClient(IChatClient inner, int permits)
        : base(inner)
    {
        _limiter = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = permits,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = int.MaxValue
        });
        _release = _limiter.Dispose;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Begin();

        try
        {
            using RateLimitLease lease = await _limiter.AcquireAsync(1, cancellationToken);

            if (!lease.IsAcquired)
            {
                throw new InvalidOperationException("模型并发额度已关闭");
            }

            return await base.GetResponseAsync(messages, options, cancellationToken);
        }
        finally
        {
            End();
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Begin();

        try
        {
            using RateLimitLease lease = await _limiter.AcquireAsync(1, cancellationToken);

            if (!lease.IsAcquired)
            {
                throw new InvalidOperationException("模型并发额度已关闭");
            }

            await foreach (ChatResponseUpdate update in
                base.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                yield return update;
            }
        }
        finally
        {
            End();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_gate)
            {
                if (_disposed == 0)
                {
                    _disposed = 1;
                    _release();
                }
            }
        }

        base.Dispose(disposing);
    }
}
