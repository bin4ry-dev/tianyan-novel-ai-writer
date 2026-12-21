using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Platform.Network;

namespace TY.Tests.Framework.Platform.Network;

public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _replies = new();

    public List<HttpRequestMessage> Requests { get; } = [];

    public List<byte[]> Bodies { get; } = [];

    public StubHttpHandler Reply(HttpStatusCode status, string? retryAfter = null)
    {
        _replies.Enqueue(() =>
        {
            HttpResponseMessage response = new(status);

            if (retryAfter is not null)
            {
                response.Headers.TryAddWithoutValidation("Retry-After", retryAfter);
            }

            return response;
        });

        return this;
    }

    public StubHttpHandler Fail()
    {
        _replies.Enqueue(() => throw new HttpRequestException("测试用连接失败"));

        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken token)
    {
        Requests.Add(request);

        if (request.Content is not null)
        {
            Bodies.Add(await request.Content.ReadAsByteArrayAsync(token));
        }

        token.ThrowIfCancellationRequested();

        return _replies.Count == 0
            ? new HttpResponseMessage(HttpStatusCode.OK)
            : _replies.Dequeue()();
    }
}

public sealed class RecordingNetworkProbe : INetworkProbe
{
    public List<NetworkOptions> Runs { get; } = [];

    public List<string> Passwords { get; } = [];

    public NetworkProbeResult Result { get; set; } = new(true, 200, 12, string.Empty);

    public bool Cancels { get; set; }

    public Task<NetworkProbeResult> RunAsync(NetworkOptions options, string password, CancellationToken token)
    {
        Runs.Add(options);
        Passwords.Add(password);

        if (Cancels)
        {
            throw new OperationCanceledException();
        }

        return Task.FromResult(Result);
    }
}
