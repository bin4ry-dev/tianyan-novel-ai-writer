using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Numerics;
using TY.Modules.Assistant.Models;
using TY.Modules.Works;

namespace TY.Services.Modules.Works;

public sealed class WorkEmbeddingRouter : IWorkEmbeddings, IDisposable
{
    public const int RemoteBatch = 16;

    private const char KeySeparator = '|';

    private readonly OnnxEmbeddings _local;

    private readonly ModelsOptionsStore _options;

    private readonly IEmbeddingFactory _factory;

    private readonly ILogger<WorkEmbeddingRouter> _logger;

    private readonly object _gate = new();

    private readonly object _rebuild = new();

    private readonly ConcurrentDictionary<string, int> _widths = new(StringComparer.Ordinal);

    private Route? _route;

    private bool _disposed;

    private long _revision;

    public WorkEmbeddingRouter(
        OnnxEmbeddings local,
        ModelsOptionsStore options,
        IEmbeddingFactory factory,
        ILogger<WorkEmbeddingRouter> logger)
    {
        _local = local;
        _options = options;
        _factory = factory;
        _logger = logger;

        _options.Changed += Reroute;
    }

    public event Action? Changed;

    public WorkEmbeddingStamp Stamp => Current().Stamp;

    public long Revision => Interlocked.Read(ref _revision);

    public bool UsesBuiltin => Current().Remote is null;

    public async ValueTask<IReadOnlyList<float[]>> EncodeAsync(
        IReadOnlyList<string> texts,
        WorkEmbeddingKind kind,
        CancellationToken token)
    {
        Route route;

        lock (_gate)
        {
            route = Current();
            route.Users++;
        }

        try
        {
            if (route.Remote is null)
            {
                return await _local.EncodeAsync(texts, kind, token);
            }

            if (texts.Count == 0)
            {
                return [];
            }

            long started = Stopwatch.GetTimestamp();
            IReadOnlyList<float[]> encoded = await RemoteAsync(route.Remote, texts, token);

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                _logger.LogDebug(
                    "在线嵌入编码 {Count} 条，模型 {Model}，用时 {Elapsed} 毫秒",
                    texts.Count,
                    route.Stamp.ModelKey,
                    (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }

            if (encoded.Count > 0)
            {
                Learn(route, encoded[0].Length);
            }

            return encoded;
        }
        catch (Exception failure) when (route.Remote is not null && !ModelFailover.Cancelled(failure, token))
        {
            _logger.LogWarning(
                failure,
                "在线嵌入模型这一次没答上来，向量那一路本次不出结果：{Model}",
                route.Stamp.ModelKey);

            return [];
        }
        finally
        {
            bool release;

            lock (_gate)
            {
                release = --route.Users == 0 && route.Retired;
            }

            if (release)
            {
                route.Remote?.Dispose();
            }
        }
    }

    private void Learn(Route route, int width)
    {
        if (width <= 0)
        {
            return;
        }

        lock (_gate)
        {
            if (!ReferenceEquals(_route, route) || route.Stamp.Width == width)
            {
                return;
            }

            _widths[route.Stamp.ModelKey] = width;

            if (route.Stamp.Width > 0)
            {
                Interlocked.Increment(ref _revision);
            }

            route.Stamp = route.Stamp with { Dimension = width, Stored = 0 };
        }

        _logger.LogInformation(
            "在线嵌入模型这一次答的维度和索引指纹上的不一样，指纹改成量到的宽度：{Model} {Width}",
            route.Stamp.ModelKey,
            width);

        Changed?.Invoke();
    }

    public void Dispose()
    {
        IEmbeddingGenerator<string, Embedding<float>>? released;

        lock (_rebuild)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _options.Changed -= Reroute;
                released = Retire();
            }
        }

        released?.Dispose();
    }

    private IEmbeddingGenerator<string, Embedding<float>>? Retire()
    {
        Route? route = _route;
        _route = null;
        Interlocked.Increment(ref _revision);

        if (route is null)
        {
            return null;
        }

        route.Retired = true;

        return route.Users == 0 ? route.Remote : null;
    }

    private static async ValueTask<IReadOnlyList<float[]>> RemoteAsync(
        IEmbeddingGenerator<string, Embedding<float>> generator,
        IReadOnlyList<string> texts,
        CancellationToken token)
    {
        List<float[]> encoded = new(texts.Count);

        for (int start = 0; start < texts.Count; start += RemoteBatch)
        {
            token.ThrowIfCancellationRequested();

            string[] slice = [.. texts.Skip(start).Take(RemoteBatch)];

            GeneratedEmbeddings<Embedding<float>> produced = await generator.GenerateAsync(slice, null, token);

            if (produced.Count != slice.Length)
            {
                return [];
            }

            foreach (Embedding<float> embedding in produced)
            {
                float[] vector = embedding.Vector.ToArray();

                if (vector.Length == 0)
                {
                    return [];
                }

                VectorMath.Normalize(vector);

                encoded.Add(vector);
            }
        }

        return encoded;
    }

    private Route Current()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _route ??= Build(Wanted());
        }
    }

    private Route Build(ModelReference wanted)
    {
        if (ModelReferences.IsBuiltinEmbedding(wanted))
        {
            return new Route(_local.Stamp, null);
        }

        if (!_factory.TryCreateEmbedding(wanted, out IEmbeddingGenerator<string, Embedding<float>>? remote))
        {
            _logger.LogWarning(
                "在线嵌入模型建不出客户端，这一路退回内置模型：{Provider} {Model}",
                wanted.ProviderKey,
                wanted.ModelId);

            return new Route(_local.Stamp, null);
        }

        _logger.LogInformation(
            "向量那一路改走在线嵌入模型：{Provider} {Model}",
            wanted.ProviderKey,
            wanted.ModelId);

        return new Route(Remembered(Key(wanted)), remote);
    }

    private void Reroute()
    {
        lock (_rebuild)
        {
            WorkEmbeddingStamp before;
            IEmbeddingGenerator<string, Embedding<float>>? retired;

            lock (_gate)
            {
                if (_disposed || _route is not { } built)
                {
                    return;
                }

                before = built.Stamp;
                retired = Retire();
            }

            retired?.Dispose();

            if (!WorkEmbeddingStamp.Same(Current().Stamp, before.Text))
            {
                Changed?.Invoke();
            }
        }
    }

    private ModelReference Wanted()
    {
        ModelReference? primary = Assignment()?.Primary;

        return primary is { IsSet: true } ? primary : ModelReferences.BuiltinEmbedding();
    }

    private ModelAssignment? Assignment()
    {
        return _options.Current.Assignments
            .FirstOrDefault(row => row.Purpose == ModelPurpose.Embedding);
    }

    private static string Key(ModelReference reference)
    {
        return string.Concat(reference.ProviderKey, KeySeparator, reference.ModelId);
    }

    private WorkEmbeddingStamp Remembered(string modelKey)
    {
        return _widths.TryGetValue(modelKey, out int width) && width > 0
            ? new WorkEmbeddingStamp(modelKey, width)
            : WorkEmbeddingStamp.Measured(modelKey);
    }

    private sealed class Route(WorkEmbeddingStamp stamp, IEmbeddingGenerator<string, Embedding<float>>? remote)
    {
        public WorkEmbeddingStamp Stamp { get; set; } = stamp;

        public IEmbeddingGenerator<string, Embedding<float>>? Remote { get; } = remote;

        public int Users { get; set; }

        public bool Retired { get; set; }
    }
}
