using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Assistant.Models;

public sealed record ModelIdlePolicy(TimeSpan Patience, TimeSpan Limit, TimeSpan Deadline)
{
    public static ModelIdlePolicy Default { get; } = new(
        TimeSpan.FromSeconds(60),
        TimeSpan.FromSeconds(300),
        TimeSpan.FromSeconds(600));

    public TimeSpan Ceiling => Deadline + TimeSpan.FromSeconds(60);

    public static TimeSpan Backstop(TimeSpan timeout)
    {
        return timeout == Timeout.InfiniteTimeSpan ? Default.Ceiling : timeout;
    }

    public TimeSpan Tick
    {
        get
        {
            TimeSpan quarter = TimeSpan.FromTicks(Math.Min(Patience.Ticks, Limit.Ticks) / 4);

            if (quarter < TimeSpan.FromMilliseconds(10))
            {
                return TimeSpan.FromMilliseconds(10);
            }

            return quarter > TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : quarter;
        }
    }

    public static int Seconds(TimeSpan span)
    {
        return (int)Math.Round(span.TotalSeconds, MidpointRounding.AwayFromZero);
    }
}

public sealed class ModelStallException : TimeoutException, TY.Framework.Common.Contracts.IGenerationDiagnosticSource
{
    public ModelStallException(string message, int seconds, bool produced, Exception? cause)
        : base(message, cause)
    {
        Seconds = seconds;
        Produced = produced;
    }

    public TY.Framework.Common.Contracts.GenerationDiagnostic Diagnostic =>
        new(Cause) { Limit = Seconds };

    public TY.Framework.Common.Contracts.GenerationCause Cause { get; init; } =
        TY.Framework.Common.Contracts.GenerationCause.ModelIdleTimeout;

    public int Seconds { get; }

    public bool Produced { get; }

    public static ModelStallException? Find(Exception? error)
    {
        for (Exception? walked = error; walked is not null; walked = walked.InnerException)
        {
            if (walked is ModelStallException stalled)
            {
                return stalled;
            }
        }

        return null;
    }
}

public sealed class ModelIdleImageClient : IImageClient
{
    private readonly IImageClient _inner;

    private readonly Func<ModelIdlePolicy> _policy;

    private readonly TimeProvider _clock;

    public ModelIdleImageClient(IImageClient inner, Func<ModelIdlePolicy> policy, TimeProvider clock)
    {
        _inner = inner;
        _policy = policy;
        _clock = clock;
    }

    public async Task<IReadOnlyList<ImageResult>> DrawAsync(ImageRequest request, CancellationToken cancellationToken)
    {
        ModelIdlePolicy policy = _policy();

        using CancellationTokenSource deadline = new(policy.Deadline, _clock);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            return await _inner.DrawAsync(request, linked.Token);
        }
        catch (Exception failure) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            int seconds = ModelIdlePolicy.Seconds(policy.Deadline);

            throw new ModelStallException(ModelsText.StatusDeadlineMessage(seconds), seconds, false, failure)
            {
                Cause = TY.Framework.Common.Contracts.GenerationCause.RequestTimeout
            };
        }
    }
}

public sealed class ModelIdleChatClient : DelegatingChatClient
{
    private readonly Func<ModelIdlePolicy> _policy;

    private readonly TimeProvider _clock;

    private readonly ILogger _logger;

    public ModelIdleChatClient(
        IChatClient inner,
        Func<ModelIdlePolicy> policy,
        TimeProvider clock,
        ILogger logger)
        : base(inner)
    {
        _policy = policy;
        _clock = clock;
        _logger = logger;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ModelIdlePolicy policy = _policy();

        using CancellationTokenSource deadline = new(policy.Deadline, _clock);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);

        try
        {
            return await base.GetResponseAsync(messages, options, linked.Token);
        }
        catch (Exception failure) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            int seconds = ModelIdlePolicy.Seconds(policy.Deadline);

            throw new ModelStallException(ModelsText.StatusDeadlineMessage(seconds), seconds, false, failure)
            {
                Cause = TY.Framework.Common.Contracts.GenerationCause.RequestTimeout
            };
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ModelIdlePolicy policy = _policy();

        await using ModelIdleWatch watch = new(policy.Limit, policy.Tick, _clock, cancellationToken);

        IAsyncEnumerator<ChatResponseUpdate> stream = base
            .GetStreamingResponseAsync(messages, options, watch.Token)
            .GetAsyncEnumerator(watch.Token);

        long started = _clock.GetTimestamp();
        int received = 0;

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
                catch (Exception failure) when (!cancellationToken.IsCancellationRequested)
                {
                    _logger.LogWarning(
                        "{Model} 的流式调用断在 {Received} 条更新之后，距最后一条 {Quiet} 秒，本次调用已走 {Spent} 秒，异常 {Fault}",
                        options?.ModelId ?? string.Empty,
                        received,
                        ModelIdlePolicy.Seconds(watch.Quiet),
                        ModelIdlePolicy.Seconds(_clock.GetElapsedTime(started)),
                        failure.GetType().Name);

                    if (!watch.Stalled)
                    {
                        throw;
                    }

                    int seconds = ModelIdlePolicy.Seconds(policy.Limit);

                    throw new ModelStallException(
                        ModelsText.StatusStalledMessage(seconds),
                        seconds,
                        received > 0,
                        failure);
                }

                watch.Touch();

                received++;

                yield return update;
            }
        }
        finally
        {
            await stream.DisposeAsync();
        }
    }
}

internal sealed class ModelIdleWatch : IAsyncDisposable
{
    private readonly TimeSpan _limit;

    private readonly TimeProvider _clock;

    private readonly CancellationTokenSource _source;

    private readonly ITimer _timer;

    private long _last;

    private int _stalled;

    public ModelIdleWatch(TimeSpan limit, TimeSpan tick, TimeProvider clock, CancellationToken outer)
    {
        _limit = limit;
        _clock = clock;
        _source = CancellationTokenSource.CreateLinkedTokenSource(outer);
        _last = clock.GetTimestamp();
        _timer = clock.CreateTimer(_ => Check(), null, tick, tick);
    }

    public CancellationToken Token => _source.Token;

    public bool Stalled => Volatile.Read(ref _stalled) == 1;

    public TimeSpan Quiet => _clock.GetElapsedTime(Interlocked.Read(ref _last));

    public void Touch()
    {
        Interlocked.Exchange(ref _last, _clock.GetTimestamp());
    }

    private void Check()
    {
        if (Stalled || Quiet < _limit)
        {
            return;
        }

        Volatile.Write(ref _stalled, 1);

        _source.Cancel();
    }

    public async ValueTask DisposeAsync()
    {
        await _timer.DisposeAsync();

        _source.Dispose();
    }
}
