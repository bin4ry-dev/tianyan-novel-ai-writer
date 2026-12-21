using System;
using System.ClientModel;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Assistant.Models;

public sealed class ModelFailover
{
    public const int DefaultAttempts = 3;

    public const int DefaultRetryDelayMilliseconds = 400;

    public const int AlertDebounceSeconds = 30;

    public const int DefaultThrottleCooldownSeconds = 20;

    private const string ToolFaultKey = "TY.ToolFault";

    public static IReadOnlyList<TimeSpan> Cooldowns { get; } =
    [
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromMinutes(60)
    ];

    private static readonly HttpStatusCode[] Transient =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout
    ];

    private readonly TimeProvider _clock;

    private readonly INotifier _notifier;

    private readonly ILogger<ModelFailover> _logger;

    private readonly ConcurrentDictionary<ModelPurpose, PurposeState> _states = new();

    private readonly ConcurrentDictionary<string, DateTimeOffset> _rests = new(StringComparer.Ordinal);

    public ModelFailover(TimeProvider clock, INotifier notifier, ILogger<ModelFailover> logger)
    {
        _clock = clock;
        _notifier = notifier;
        _logger = logger;
    }

    public int Attempts { get; init; } = DefaultAttempts;

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromMilliseconds(DefaultRetryDelayMilliseconds);

    public TimeSpan ThrottleCooldown { get; init; } = TimeSpan.FromSeconds(DefaultThrottleCooldownSeconds);

    public bool UsePrimary(ModelPurpose purpose)
    {
        return !_states.TryGetValue(purpose, out PurposeState? state)
            || _clock.GetUtcNow() >= state.RetryPrimaryAt;
    }

    public bool UsePrimary(ModelPurpose purpose, bool hasFallback, string endpointKey = "")
    {
        return !hasFallback || (UsePrimary(purpose) && Resting(endpointKey) <= TimeSpan.Zero);
    }

    public TimeSpan Resting(string endpointKey)
    {
        if (endpointKey.Length == 0 || !_rests.TryGetValue(endpointKey, out DateTimeOffset until))
        {
            return TimeSpan.Zero;
        }

        TimeSpan left = until - _clock.GetUtcNow();

        return left <= TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    public TimeSpan Pending(ModelPurpose purpose)
    {
        if (!_states.TryGetValue(purpose, out PurposeState? state))
        {
            return TimeSpan.Zero;
        }

        TimeSpan left = state.RetryPrimaryAt - _clock.GetUtcNow();

        return left <= TimeSpan.Zero ? TimeSpan.Zero : left;
    }

    public async Task SettleAsync(
        ModelPurpose purpose,
        bool hasFallback,
        CancellationToken cancellationToken,
        string endpointKey = "")
    {
        if (hasFallback)
        {
            return;
        }

        TimeSpan pending = Pending(purpose);
        TimeSpan resting = Resting(endpointKey);
        TimeSpan left = pending >= resting ? pending : resting;

        if (left <= TimeSpan.Zero)
        {
            return;
        }

        bool throttled = _states.TryGetValue(purpose, out PurposeState? state) && state.Throttled;
        TimeSpan waited = throttled ? pending : pending <= ThrottleCooldown ? pending : ThrottleCooldown;

        if (resting > waited)
        {
            waited = resting;
        }

        if (waited <= TimeSpan.Zero)
        {
            return;
        }

        _logger.LogInformation(
            "这一档没有备选，先等 {Seconds} 秒让端点缓过来再试首选：{Purpose}",
            (int)Math.Ceiling(waited.TotalSeconds),
            purpose);

        await Task.Delay(waited, cancellationToken);
    }

    public int CooldownStep(ModelPurpose purpose)
    {
        return _states.TryGetValue(purpose, out PurposeState? state) ? state.Failures : 0;
    }

    public void PrimaryFailed(ModelPurpose purpose, Exception failure, bool hasFallback = true, string endpointKey = "")
    {
        PurposeState state = _states.GetOrAdd(purpose, _ => new PurposeState());

        if (IsThrottled(failure))
        {
            DateTimeOffset until = Rest(endpointKey, failure);

            lock (state.Gate)
            {
                state.Throttled = true;
                state.RetryPrimaryAt = until;
            }

            _logger.LogWarning(
                failure,
                "首选模型被限流，让它歇 {Seconds} 秒再试，不算失效：{Purpose}",
                (int)Math.Ceiling((until - _clock.GetUtcNow()).TotalSeconds),
                purpose);

            return;
        }

        TimeSpan cooldown;

        lock (state.Gate)
        {
            state.Throttled = false;
            state.Failures = Math.Min(state.Failures + 1, Cooldowns.Count);
            cooldown = Cooldowns[state.Failures - 1];
            state.RetryPrimaryAt = _clock.GetUtcNow().Add(cooldown);
        }

        if (hasFallback)
        {
            _logger.LogWarning(
                failure,
                "首选模型失效，改用备选并冷却 {Minutes} 分钟：{Purpose}",
                (int)cooldown.TotalMinutes,
                purpose);

            return;
        }

        _logger.LogWarning(
            failure,
            "首选模型失效，这一档没有备选可切，冷却 {Minutes} 分钟内每次调用都先等 {Seconds} 秒再试首选：{Purpose}",
            (int)cooldown.TotalMinutes,
            (int)ThrottleCooldown.TotalSeconds,
            purpose);
    }

    public DateTimeOffset Rest(string endpointKey, Exception failure)
    {
        DateTimeOffset until = _clock.GetUtcNow().Add(ThrottleCooldown);

        for (Exception? error = failure; error is not null; error = error.InnerException)
        {
            if (error is ModelEndpointException { RetryAt: { } advised } && advised > until)
            {
                until = advised;
            }
        }

        if (endpointKey.Length > 0)
        {
            until = _rests.AddOrUpdate(endpointKey, until, (_, current) => current > until ? current : until);
        }

        return until;
    }

    public async Task WaitEndpointAsync(string endpointKey, CancellationToken token)
    {
        TimeSpan left = Resting(endpointKey);

        if (left > TimeSpan.Zero)
        {
            await Task.Delay(left, token);
        }
    }

    public void ClientFaulted(ModelPurpose purpose, Exception failure)
    {
        if (failure.Data[ToolFaultKey] is string tool)
        {
            _logger.LogError(
                failure,
                "工具 {Tool} 调用出错，错在工具这一侧，不算模型失效，不冷却：{Purpose}",
                tool,
                purpose);

            return;
        }

        _logger.LogError(failure, "客户端自己抛了异常，不是端点的问题，不算模型失效，不冷却：{Purpose}", purpose);
    }

    public void PrimaryRecovered(ModelPurpose purpose, string endpointKey = "")
    {
        if (endpointKey.Length > 0 && Resting(endpointKey) <= TimeSpan.Zero)
        {
            _rests.TryRemove(endpointKey, out _);
        }

        if (_states.TryRemove(purpose, out _))
        {
            _logger.LogInformation("首选模型恢复正常，冷却阶梯清零：{Purpose}", purpose);
        }
    }

    public void Reset()
    {
        if (_states.IsEmpty && _rests.IsEmpty)
        {
            return;
        }

        _states.Clear();
        _rests.Clear();

        _logger.LogInformation("模型配置有改动，各档失效冷却一并清零，下一次调用重新试首选");
    }

    public void BothFailed(ModelPurpose purpose, Exception failure, bool hasFallback = true)
    {
        PurposeState state = _states.GetOrAdd(purpose, _ => new PurposeState());
        DateTimeOffset now = _clock.GetUtcNow();
        bool alert;

        lock (state.Gate)
        {
            alert = now - state.Alerted >= TimeSpan.FromSeconds(AlertDebounceSeconds);

            if (alert)
            {
                state.Alerted = now;
            }
        }

        if (hasFallback)
        {
            _logger.LogError(failure, "首选与备选都失效：{Purpose}", purpose);
        }
        else
        {
            _logger.LogError(failure, "这一档只配了首选，它这次也失败了：{Purpose}", purpose);
        }

        if (alert)
        {
            _notifier.Show(
                NotificationLevel.Error,
                hasFallback ? ModelsText.StatusBothFailedTitle : ModelsText.StatusPrimaryOnlyFailedTitle,
                Describe(purpose, hasFallback));
        }
    }

    public ModelCallException Unavailable(
        ModelPurpose purpose,
        bool hasFallback = false,
        Exception? cause = null)
    {
        ModelCallException failure = ModelFaults.Exhausted(purpose, hasFallback, cause);

        BothFailed(purpose, failure, hasFallback);

        return failure;
    }

    private static string Describe(ModelPurpose purpose, bool hasFallback)
    {
        string named = ModelPurposes.Describe(purpose);

        return hasFallback
            ? ModelsText.StatusBothFailedMessage(named)
            : ModelsText.StatusPrimaryOnlyFailedMessage(named);
    }

    public static bool Cancelled(Exception failure, CancellationToken cancellationToken)
    {
        return failure is OperationCanceledException && cancellationToken.IsCancellationRequested;
    }

    public static bool IsTransient(Exception failure)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is HttpRequestException request)
            {
                return request.StatusCode is not HttpStatusCode status || Array.IndexOf(Transient, status) >= 0;
            }

            if (walked is ClientResultException served)
            {
                return served.Status == 0 || Array.IndexOf(Transient, (HttpStatusCode)served.Status) >= 0;
            }

            if (walked is TimeoutException or TaskCanceledException or SocketException or IOException)
            {
                return walked is not ModelStallException;
            }
        }

        return false;
    }

    public static bool IsThrottled(Exception failure)
    {
        for (Exception? walked = failure; walked is not null; walked = walked.InnerException)
        {
            if (walked is HttpRequestException request)
            {
                return request.StatusCode == HttpStatusCode.TooManyRequests;
            }

            if (walked is ClientResultException served)
            {
                return served.Status == (int)HttpStatusCode.TooManyRequests;
            }
        }

        return false;
    }

    public static bool IsToolFault(Exception failure)
    {
        return failure.Data[ToolFaultKey] is string;
    }

    public static bool IsClientFault(Exception failure)
    {
        if (failure.Data.Contains(ToolFaultKey))
        {
            return true;
        }

        if (failure is AggregateException aggregate)
        {
            foreach (Exception inner in aggregate.InnerExceptions)
            {
                if (!IsClientFault(inner))
                {
                    return false;
                }
            }

            return aggregate.InnerExceptions.Count > 0;
        }

        return failure is ArgumentException
            or NullReferenceException
            or InvalidCastException
            or IndexOutOfRangeException
            or KeyNotFoundException
            or NotImplementedException;
    }

    public static async ValueTask<object?> InvokeToolAsync(
        FunctionInvocationContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            return await context.Function.InvokeAsync(context.Arguments, cancellationToken);
        }
        catch (Exception failure) when (!Cancelled(failure, cancellationToken))
        {
            failure.Data[ToolFaultKey] = context.Function.Name;

            throw;
        }
    }

    public bool Retries(Exception failure, int attempt, CancellationToken cancellationToken)
    {
        return !Cancelled(failure, cancellationToken)
            && attempt < Attempts
            && !IsClientFault(failure)
            && !IsThrottled(failure)
            && IsTransient(failure);
    }

    public async Task WaitAsync(int attempt, CancellationToken cancellationToken)
    {
        if (RetryDelay <= TimeSpan.Zero)
        {
            return;
        }

        double doubled = RetryDelay.TotalMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1));

        await Task.Delay(
            TimeSpan.FromMilliseconds(doubled * (0.5d + Random.Shared.NextDouble())),
            cancellationToken);
    }

    public async Task<TResult> RunAsync<TResult>(
        ModelPurpose purpose,
        Func<CancellationToken, Task<TResult>>? primary,
        Func<CancellationToken, Task<TResult>>? fallback,
        CancellationToken cancellationToken,
        string endpointKey = "",
        string fallbackKey = "")
    {
        Exception? last = null;

        if (primary is not null && UsePrimary(purpose, fallback is not null, endpointKey))
        {
            await SettleAsync(purpose, fallback is not null, cancellationToken, endpointKey);

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    TResult answered = await primary(cancellationToken);

                    PrimaryRecovered(purpose, endpointKey);

                    return answered;
                }
                catch (Exception failure) when (Retries(failure, attempt, cancellationToken))
                {
                    await WaitAsync(attempt, cancellationToken);
                }
                catch (Exception failure) when (IsClientFault(failure))
                {
                    ClientFaulted(purpose, failure);

                    if (fallback is null)
                    {
                        throw ModelFaults.Localized(failure);
                    }

                    break;
                }
                catch (Exception failure) when (!Cancelled(failure, cancellationToken))
                {
                    PrimaryFailed(purpose, failure, fallback is not null, endpointKey);

                    last = failure;

                    break;
                }
            }
        }

        if (fallback is null)
        {
            throw Unavailable(purpose, cause: last);
        }

        await WaitEndpointAsync(fallbackKey, cancellationToken);

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await fallback(cancellationToken);
            }
            catch (Exception failure) when (Retries(failure, attempt, cancellationToken))
            {
                await WaitAsync(attempt, cancellationToken);
            }
            catch (Exception failure) when (IsClientFault(failure))
            {
                ClientFaulted(purpose, failure);

                throw ModelFaults.Localized(failure);
            }
            catch (Exception failure) when (!Cancelled(failure, cancellationToken))
            {
                if (IsThrottled(failure))
                {
                    Rest(fallbackKey, failure);
                }

                throw Unavailable(purpose, hasFallback: true, cause: failure);
            }
        }
    }

    private sealed class PurposeState
    {
        public object Gate { get; } = new();

        public bool Throttled { get; set; }

        public int Failures { get; set; }

        public DateTimeOffset RetryPrimaryAt { get; set; }

        public DateTimeOffset Alerted { get; set; } = DateTimeOffset.MinValue;
    }
}

public sealed class PurposeFailoverChatClient : IChatClient
{
    private readonly ModelPurpose _purpose;

    private readonly IChatClient? _primary;

    private readonly IChatClient? _fallback;

    private readonly ModelFailover _failover;

    private readonly string _endpointKey;

    private readonly string _fallbackKey;

    public PurposeFailoverChatClient(
        ModelPurpose purpose,
        IChatClient? primary,
        IChatClient? fallback,
        ModelFailover failover,
        string endpointKey = "",
        string fallbackKey = "")
    {
        _purpose = purpose;
        _primary = primary;
        _fallback = fallback;
        _failover = failover;
        _endpointKey = endpointKey;
        _fallbackKey = fallbackKey;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> replay = messages as IReadOnlyList<ChatMessage> ?? [.. messages];

        Func<CancellationToken, Task<ChatResponse>>? primary = _primary is null
            ? null
            : token => _primary.GetResponseAsync(replay, options, token);

        Func<CancellationToken, Task<ChatResponse>>? fallback = _fallback is null
            ? null
            : token => _fallback.GetResponseAsync(replay, options, token);

        return _failover.RunAsync(_purpose, primary, fallback, cancellationToken, _endpointKey, _fallbackKey);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        IReadOnlyList<ChatMessage> replay = messages as IReadOnlyList<ChatMessage> ?? [.. messages];

        Exception? last = null;

        if (_primary is not null && _failover.UsePrimary(_purpose, _fallback is not null, _endpointKey))
        {
            await _failover.SettleAsync(_purpose, _fallback is not null, cancellationToken, _endpointKey);

            for (int attempt = 1; ; attempt++)
            {
                Attempted attempted = new();

                await foreach (ChatResponseUpdate update in
                    Guarded(_primary, replay, options, attempted, cancellationToken))
                {
                    yield return update;
                }

                if (attempted.Failure is not { } failure)
                {
                    _failover.PrimaryRecovered(_purpose, _endpointKey);

                    yield break;
                }

                if (!attempted.Committed && _failover.Retries(failure, attempt, cancellationToken))
                {
                    await _failover.WaitAsync(attempt, cancellationToken);

                    continue;
                }

                if (ModelFailover.IsClientFault(failure))
                {
                    _failover.ClientFaulted(_purpose, failure);

                    if (attempted.Committed || _fallback is null)
                    {
                        throw ModelFaults.Localized(failure);
                    }

                    break;
                }

                _failover.PrimaryFailed(_purpose, failure, _fallback is not null, _endpointKey);

                if (attempted.Committed)
                {
                    throw ModelFaults.Localized(failure);
                }

                last = failure;

                break;
            }
        }

        if (_fallback is null)
        {
            throw _failover.Unavailable(_purpose, cause: last);
        }

        await _failover.WaitEndpointAsync(_fallbackKey, cancellationToken);

        for (int attempt = 1; ; attempt++)
        {
            Attempted attempted = new();

            await foreach (ChatResponseUpdate update in
                Guarded(_fallback, replay, options, attempted, cancellationToken))
            {
                yield return update;
            }

            if (attempted.Failure is not { } failure)
            {
                yield break;
            }

            if (!attempted.Committed && _failover.Retries(failure, attempt, cancellationToken))
            {
                await _failover.WaitAsync(attempt, cancellationToken);

                continue;
            }

            if (ModelFailover.IsClientFault(failure))
            {
                _failover.ClientFaulted(_purpose, failure);

                throw ModelFaults.Localized(failure);
            }

            if (ModelFailover.IsThrottled(failure))
            {
                _failover.Rest(_fallbackKey, failure);
            }

            throw _failover.Unavailable(_purpose, hasFallback: true, cause: failure);
        }
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Guarded(
        IChatClient client,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options,
        Attempted attempted,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        IAsyncEnumerator<ChatResponseUpdate> stream = client
            .GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        try
        {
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
                catch (Exception failure) when (!ModelFailover.Cancelled(failure, cancellationToken))
                {
                    attempted.Failure = failure;

                    break;
                }

                attempted.Committed = true;

                yield return update;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType.IsInstanceOfType(this))
        {
            return this;
        }

        IChatClient? active = _primary is not null && _failover.UsePrimary(_purpose) ? _primary : _fallback;

        return active?.GetService(serviceType, serviceKey);
    }

    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        List<Exception>? failures = null;

        try
        {
            _primary?.Dispose();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        if (!ReferenceEquals(_primary, _fallback))
        {
            try
            {
                _fallback?.Dispose();
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }

        if (failures is { Count: 1 })
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is { Count: > 1 })
        {
            throw new AggregateException(failures);
        }
    }

    private sealed class Attempted
    {
        public bool Committed { get; set; }

        public Exception? Failure { get; set; }
    }
}

public sealed class FailoverEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
{
    private readonly IEmbeddingGenerator<string, Embedding<float>>? _primary;

    private readonly IEmbeddingGenerator<string, Embedding<float>>? _fallback;

    private readonly ModelFailover _failover;

    public FailoverEmbeddingGenerator(
        IEmbeddingGenerator<string, Embedding<float>>? primary,
        IEmbeddingGenerator<string, Embedding<float>>? fallback,
        ModelFailover failover)
    {
        _primary = primary;
        _fallback = fallback;
        _failover = failover;
    }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> replay = values as IReadOnlyList<string> ?? [.. values];

        Func<CancellationToken, Task<GeneratedEmbeddings<Embedding<float>>>>? primary = _primary is null
            ? null
            : token => _primary.GenerateAsync(replay, options, token);

        Func<CancellationToken, Task<GeneratedEmbeddings<Embedding<float>>>>? fallback = _fallback is null
            ? null
            : token => _fallback.GenerateAsync(replay, options, token);

        return _failover.RunAsync(ModelPurpose.Embedding, primary, fallback, cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        if (serviceKey is null && serviceType.IsInstanceOfType(this))
        {
            return this;
        }

        IEmbeddingGenerator<string, Embedding<float>>? active =
            _primary is not null && _failover.UsePrimary(ModelPurpose.Embedding) ? _primary : _fallback;

        return active?.GetService(serviceType, serviceKey);
    }

    private int _disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        List<Exception>? failures = null;

        try
        {
            _primary?.Dispose();
        }
        catch (Exception failure)
        {
            (failures ??= []).Add(failure);
        }

        if (!ReferenceEquals(_primary, _fallback))
        {
            try
            {
                _fallback?.Dispose();
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }

        if (failures is { Count: 1 })
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is { Count: > 1 })
        {
            throw new AggregateException(failures);
        }
    }
}

public sealed class FailoverImageClient : IImageClient
{
    private readonly IImageClient? _primary;

    private readonly IImageClient? _fallback;

    private readonly ModelFailover _failover;

    public FailoverImageClient(IImageClient? primary, IImageClient? fallback, ModelFailover failover)
    {
        _primary = primary;
        _fallback = fallback;
        _failover = failover;
    }

    public Task<IReadOnlyList<ImageResult>> DrawAsync(ImageRequest request, CancellationToken cancellationToken)
    {
        Func<CancellationToken, Task<IReadOnlyList<ImageResult>>>? primary = _primary is null
            ? null
            : token => _primary.DrawAsync(request, token);

        Func<CancellationToken, Task<IReadOnlyList<ImageResult>>>? fallback = _fallback is null
            ? null
            : token => _fallback.DrawAsync(request, token);

        return _failover.RunAsync(ModelPurpose.Image, primary, fallback, cancellationToken);
    }
}

public sealed class FailoverRerankClient : IRerankClient
{
    private readonly IRerankClient? _primary;

    private readonly IRerankClient? _fallback;

    private readonly ModelFailover _failover;

    public FailoverRerankClient(IRerankClient? primary, IRerankClient? fallback, ModelFailover failover)
    {
        _primary = primary;
        _fallback = fallback;
        _failover = failover;
    }

    public Task<IReadOnlyList<RerankMatch>> RankAsync(RerankRequest request, CancellationToken cancellationToken)
    {
        Func<CancellationToken, Task<IReadOnlyList<RerankMatch>>>? primary = _primary is null
            ? null
            : token => _primary.RankAsync(request, token);

        Func<CancellationToken, Task<IReadOnlyList<RerankMatch>>>? fallback = _fallback is null
            ? null
            : token => _fallback.RankAsync(request, token);

        return _failover.RunAsync(ModelPurpose.Rerank, primary, fallback, cancellationToken);
    }
}
