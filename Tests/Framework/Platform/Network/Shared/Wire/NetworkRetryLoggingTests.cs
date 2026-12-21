using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using global::TY.Framework.Platform.Network;
using Xunit;

namespace TY.Tests.Framework.Platform.Network;

public class NetworkRetryLoggingTests
{
    private const string PrivateAddress = "https://private-user:private-password@private-host.example.test/private-route?token=private-token";

    [Fact]
    public async Task 请求异常的重试只记录调试次数而不记录地址方法或异常()
    {
        RetryLogger logger = new();
        HttpRequestException failure = new("private-exception-message");
        int calls = 0;
        using RetryHandler retry = new(2, RetryBackoff.Fixed, 0, logger)
        {
            InnerHandler = new ReplyHandler((request, _) =>
            {
                calls++;

                return calls == 1 ? throw failure : new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
            })
        };
        using HttpMessageInvoker client = new(retry);
        using HttpRequestMessage request = new(new HttpMethod("PRIVATEOP"), PrivateAddress);
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, calls);

        RetryEntry entry = Assert.Single(logger.Entries);
        Assert.Equal(1, Assert.IsType<int>(Assert.Single(entry.Values)));
        AssertSafe(logger);
    }

    [Theory]
    [InlineData(-1, 2, HttpStatusCode.OK)]
    [InlineData(0, 2, HttpStatusCode.OK)]
    [InlineData(61, 1, HttpStatusCode.ServiceUnavailable)]
    public async Task 状态码和等待分支只记录调试数字且不改变重试边界(int advisedSeconds, int expectedCalls, HttpStatusCode expectedStatus)
    {
        RetryLogger logger = new();
        int calls = 0;
        using RetryHandler retry = new(2, RetryBackoff.Fixed, 0, logger)
        {
            InnerHandler = new ReplyHandler((request, _) =>
            {
                HttpResponseMessage response = new(++calls == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
                {
                    RequestMessage = request
                };

                if (advisedSeconds >= 0)
                {
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(advisedSeconds));
                }

                return response;
            })
        };
        using HttpMessageInvoker client = new(retry);
        using HttpRequestMessage request = new(HttpMethod.Get, PrivateAddress);
        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectedCalls, calls);
        Assert.Single(logger.Entries);
        AssertSafe(logger);
    }

    [Fact]
    public async Task 重试耗尽仍抛出原异常而不把异常写入日志()
    {
        RetryLogger logger = new();
        HttpRequestException failure = new("private-exception-message");
        int calls = 0;
        using RetryHandler retry = new(1, RetryBackoff.Fixed, 0, logger)
        {
            InnerHandler = new ReplyHandler((_, _) =>
            {
                calls++;

                throw failure;
            })
        };
        using HttpMessageInvoker client = new(retry);
        using HttpRequestMessage request = new(HttpMethod.Get, PrivateAddress);

        HttpRequestException thrown = await Assert.ThrowsAsync<HttpRequestException>(
            () => client.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Same(failure, thrown);
        Assert.Equal(2, calls);
        Assert.Single(logger.Entries);
        AssertSafe(logger);
    }

    private static void AssertSafe(RetryLogger logger)
    {
        Assert.All(logger.Entries, entry =>
        {
            Assert.Equal(LogLevel.Debug, entry.Level);
            Assert.Null(entry.Failure);
            Assert.DoesNotContain("private", entry.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("https://", entry.Message, StringComparison.Ordinal);
            Assert.All(entry.Values, value => Assert.True(value is int or long));
        });
    }

    private sealed class ReplyHandler(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            return Task.FromResult(reply(request, token));
        }
    }

    private sealed record RetryEntry(LogLevel Level, string Message, Exception? Failure, object?[] Values);

    private sealed class RetryLogger : ILogger
    {
        public List<RetryEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            object?[] values = state is IEnumerable<KeyValuePair<string, object?>> fields
                ? [.. fields.Where(field => field.Key != "{OriginalFormat}").Select(field => field.Value)]
                : [];

            Entries.Add(new RetryEntry(logLevel, formatter(state, exception), exception, values));
        }
    }
}
