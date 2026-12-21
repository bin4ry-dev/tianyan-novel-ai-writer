using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Controls;

namespace TY.Framework.Platform.Network;

public sealed record RetryBackoffRow(RetryBackoff Kind, string Name, bool Doubles, bool Jitters);

public static class NetworkRetries
{
    public static readonly TimeSpan MaximumDelay = TimeSpan.FromSeconds(60);

    public const int MaximumReplayBytes = 8 * 1024 * 1024;

    public static IReadOnlyList<RetryBackoffRow> Table { get; } =
    [
        new RetryBackoffRow(RetryBackoff.Fixed, NetworkText.BackoffFixed, false, false),
        new RetryBackoffRow(RetryBackoff.Exponential, NetworkText.BackoffExponential, true, false),
        new RetryBackoffRow(RetryBackoff.Jitter, NetworkText.BackoffJitter, true, true)
    ];

    public static IReadOnlyList<Choice<RetryBackoff>> Choices { get; } =
        [.. Table.Select(row => new Choice<RetryBackoff>(row.Name, row.Kind))];

    public static ImmutableArray<HttpStatusCode> RetryableStatusCodes { get; } =
    [
        HttpStatusCode.RequestTimeout,
        HttpStatusCode.TooManyRequests,
        HttpStatusCode.InternalServerError,
        HttpStatusCode.BadGateway,
        HttpStatusCode.ServiceUnavailable,
        HttpStatusCode.GatewayTimeout
    ];

    public static RetryBackoffRow Find(RetryBackoff kind)
    {
        return Table.FirstOrDefault(row => row.Kind == kind) ?? Table[0];
    }

    public static string Describe(RetryBackoff kind)
    {
        return Find(kind).Name;
    }

    public static bool IsRetryable(HttpStatusCode status)
    {
        return RetryableStatusCodes.Contains(status);
    }

    public static TimeSpan Delay(RetryBackoff kind, int attempt, int baseMilliseconds, double jitter)
    {
        RetryBackoffRow row = Find(kind);

        double milliseconds = row.Doubles
            ? baseMilliseconds * Math.Pow(2, Math.Max(0, attempt - 1))
            : baseMilliseconds;

        if (row.Jitters)
        {
            milliseconds *= 0.5d + Math.Clamp(jitter, 0d, 1d);
        }

        return TimeSpan.FromMilliseconds(Math.Clamp(milliseconds, 0d, MaximumDelay.TotalMilliseconds));
    }

    public static TimeSpan? Advised(HttpResponseMessage response, DateTimeOffset now)
    {
        RetryConditionHeaderValue? header = response.Headers.RetryAfter;

        if (header is null)
        {
            return null;
        }

        if (header.Delta is TimeSpan delta)
        {
            return delta > TimeSpan.Zero ? delta : TimeSpan.Zero;
        }

        if (header.Date is DateTimeOffset moment)
        {
            TimeSpan wait = moment - now;

            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    public static bool CanReplay(HttpRequestMessage request)
    {
        return request.Content is null or ByteArrayContent;
    }

    public static bool CanBuffer(HttpRequestMessage request)
    {
        return request.Content is not null
            && request.Content.Headers.ContentLength is long length
            && length >= 0
            && length <= MaximumReplayBytes;
    }

    public static async Task<bool> TryBufferAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (CanReplay(request))
        {
            return true;
        }

        if (!CanBuffer(request))
        {
            return false;
        }

        await request.Content!.LoadIntoBufferAsync(token);

        return true;
    }

    public static HttpRequestMessage Replay(HttpRequestMessage request)
    {
        HttpRequestMessage copy = new(request.Method, request.RequestUri)
        {
            Version = request.Version,
            VersionPolicy = request.VersionPolicy,
            Content = request.Content
        };

        foreach (KeyValuePair<string, IEnumerable<string>> header in request.Headers)
        {
            copy.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (KeyValuePair<string, object?> option in request.Options)
        {
            ((IDictionary<string, object?>)copy.Options)[option.Key] = option.Value;
        }

        return copy;
    }
}

public sealed class RetryHandler : DelegatingHandler
{
    private readonly int _count;

    private readonly RetryBackoff _backoff;

    private readonly int _delayMilliseconds;

    private readonly ILogger _logger;

    public RetryHandler(int count, RetryBackoff backoff, int delayMilliseconds, ILogger logger)
    {
        _count = count;
        _backoff = backoff;
        _delayMilliseconds = delayMilliseconds;
        _logger = logger;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        if (_count <= 0 || !await NetworkRetries.TryBufferAsync(request, token))
        {
            return await base.SendAsync(request, token);
        }

        for (int attempt = 0; ; attempt++)
        {
            HttpResponseMessage? response = null;

            try
            {
                response = await base.SendAsync(NetworkRetries.Replay(request), token);

                if (attempt >= _count || !NetworkRetries.IsRetryable(response.StatusCode))
                {
                    return response;
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception failure) when (failure is HttpRequestException or OperationCanceledException)
            {
                if (attempt >= _count)
                {
                    throw;
                }

                _logger.LogDebug("第 {Attempt} 次请求失败，准备重试", attempt + 1);
            }

            TimeSpan? wait = Wait(response, attempt + 1);

            if (wait is null)
            {
                return response!;
            }

            response?.Dispose();

            await Task.Delay(wait.Value, token);
        }
    }

    private TimeSpan? Wait(HttpResponseMessage? response, int attempt)
    {
        if (response is null)
        {
            return NetworkRetries.Delay(_backoff, attempt, _delayMilliseconds, Random.Shared.NextDouble());
        }

        TimeSpan? advised = NetworkRetries.Advised(response, DateTimeOffset.UtcNow);

        if (advised is null)
        {
            _logger.LogDebug(
                "服务端返回 {Status}，准备第 {Attempt} 次重试",
                (int)response.StatusCode,
                attempt);

            return NetworkRetries.Delay(_backoff, attempt, _delayMilliseconds, Random.Shared.NextDouble());
        }

        if (advised.Value > NetworkRetries.MaximumDelay)
        {
            _logger.LogDebug(
                "服务端要求等待 {Seconds} 秒后再试，超过上限，不再重试",
                (long)advised.Value.TotalSeconds);

            return null;
        }

        _logger.LogDebug(
            "服务端返回 {Status} 并要求等待 {Milliseconds} 毫秒，准备第 {Attempt} 次重试",
            (int)response.StatusCode,
            (long)advised.Value.TotalMilliseconds,
            attempt);

        return advised;
    }
}
