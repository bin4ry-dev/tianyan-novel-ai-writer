using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using global::TY.Framework.Platform.Network;
using Xunit;

namespace TY.Tests.Framework.Platform.Network;

public sealed class NetworkLifetimeTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task ReportLoopbackRequestsWithAndWithoutLeaseTracking()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("真实本地网络租用成本");
        using LoopbackServer server = new();
        using HttpClient direct = new(new SocketsHttpHandler { UseProxy = false });
        var pipeline = Create(new SocketsHttpHandler { UseProxy = false });
        using HttpClient leased = new(pipeline.Lease(), true);

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            var variants = round % 2 == 0
                ? new[] { (Name: "D14 原直接网络", Client: direct), (Name: "D14 带租用网络", Client: leased) }
                : new[] { (Name: "D14 带租用网络", Client: leased), (Name: "D14 原直接网络", Client: direct) };

            foreach (var pair in variants)
            {
                int count = await report.MeasureAsync(pair.Name, async () =>
                {
                    int passed = 0;

                    for (int index = 0; index < 20; index++)
                    {
                        using var response = await pair.Client.GetAsync(server.Url, Token);

                        if (response.IsSuccessStatusCode)
                        {
                            passed++;
                        }
                    }

                    return passed;
                });
                Assert.Equal(20, count);
            }
        }

        pipeline.Retire();
        report.Output("请求次数", server.Requests.ToString());
        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact(Explicit = true)]
    public async Task ReportRepeatedRetirementOwnershipAndRequestOverhead()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("网络管线退役");
        using HttpClient direct = new(new TrackingHandler());
        TrackingHandler shared = new();
        var pipeline = Create(shared);
        using HttpClient leased = new(pipeline.Lease(), true);

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;

            foreach (var pair in new[] { (Name: "D14 直接请求", Client: direct), (Name: "D14 租用请求", Client: leased) })
            {
                int size = await report.MeasureAsync(pair.Name, async () =>
                {
                    int total = 0;

                    for (int index = 0; index < 100; index++)
                    {
                        using var response = await pair.Client.GetAsync("https://example.test", HttpCompletionOption.ResponseHeadersRead, Token);
                        total += (await response.Content.ReadAsStringAsync(Token)).Length;
                    }

                    return total;
                });
                Assert.Equal(400, size);
            }
        }

        leased.Dispose();
        pipeline.Retire();
        report.Count("退役后释放", shared.Disposed);
        report.Output("请求正文", "完整正文");
        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public void SynchronousRequestsRetainHeadersAndReleaseTheBufferedResponse()
    {
        using LoopbackServer server = new();
        var pipeline = Create(new SocketsHttpHandler { UseProxy = false });
        using HttpClient client = new(pipeline.Lease(), true);
        using HttpRequestMessage request = new(HttpMethod.Get, server.Url);
        using HttpResponseMessage response = client.Send(request, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0L, response.Content.Headers.ContentLength);
        Assert.Equal(0, response.Content.ReadAsStream(Token).Length);
        pipeline.Retire();
    }

    [Fact]
    public async Task GetStreamAsyncReleasesItsLeaseWhenOnlyTheReturnedStreamIsDisposed()
    {
        TrackingHandler handler = new();
        var pipeline = Create(handler);
        HttpClient client = new(pipeline.Lease(), true);
        Stream stream = await client.GetStreamAsync("https://example.test", Token);
        pipeline.Retire();
        client.Dispose();
        Assert.Equal(0, handler.Disposed);
        using StreamReader reader = new(stream);
        Assert.Equal("完整正文", await reader.ReadToEndAsync(Token));
        await stream.DisposeAsync();
        Assert.Equal(1, handler.Disposed);
    }

    [Fact]
    public async Task RetiredTransportWaitsForAllClientsAndTheUnconsumedResponse()
    {
        TrackingHandler handler = new();
        var pipeline = Create(handler);
        using HttpClient first = new(pipeline.Lease(), true);
        HttpClient second = new(pipeline.Lease(), true);
        HttpResponseMessage response = await first.GetAsync("https://example.test", HttpCompletionOption.ResponseHeadersRead, Token);
        pipeline.Retire();
        first.Dispose();
        second.Dispose();
        Assert.Equal(0, handler.Disposed);
        Assert.Equal("完整正文", await response.Content.ReadAsStringAsync(Token));
        response.Dispose();
        response.Dispose();
        pipeline.Retire();
        Assert.Equal(1, handler.Disposed);
    }

    [Fact]
    public async Task RetiringWhileARequestWaitsDoesNotDisposeItsTransport()
    {
        TrackingHandler handler = new() { Hold = true };
        var pipeline = Create(handler);
        using HttpClient client = new(pipeline.Lease(), true);
        Task<HttpResponseMessage> pending = client.GetAsync("https://example.test", HttpCompletionOption.ResponseHeadersRead, Token);
        await handler.Entered.Task.WaitAsync(Token);
        pipeline.Retire();
        Assert.Equal(0, handler.Disposed);
        handler.Continue.TrySetResult();
        using HttpResponseMessage response = await pending;
        Assert.Equal("完整正文", await response.Content.ReadAsStringAsync(Token));
        client.Dispose();
        Assert.Equal(0, handler.Disposed);
        response.Dispose();
        Assert.Equal(1, handler.Disposed);
    }

    [Fact]
    public async Task CancellationReleasesTheRequestReferenceAndIdleRetirementReleasesImmediately()
    {
        TrackingHandler handler = new() { Hold = true };
        var pipeline = Create(handler);
        using CancellationTokenSource stop = new();
        HttpClient client = new(pipeline.Lease(), true);
        Task<HttpResponseMessage> pending = client.GetAsync("https://example.test", stop.Token);
        await handler.Entered.Task.WaitAsync(Token);
        pipeline.Retire();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        client.Dispose();
        Assert.Equal(1, handler.Disposed);

        TrackingHandler idle = new();
        Create(idle).Retire();
        Assert.Equal(1, idle.Disposed);
    }

    [Fact]
    public async Task FailedRequestsReleaseReferencesAndLaterCallsStillWork()
    {
        TrackingHandler handler = new() { Fail = true };
        var pipeline = Create(handler);
        using HttpClient client = new(pipeline.Lease(), true);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://example.test", Token));
        handler.Fail = false;
        using HttpResponseMessage response = await client.GetAsync("https://example.test", Token);
        Assert.Equal("完整正文", await response.Content.ReadAsStringAsync(Token));
        response.Dispose();
        client.Dispose();
        pipeline.Retire();
        Assert.Equal(1, handler.Disposed);
    }

    private static (Func<HttpMessageHandler> Lease, Action Retire) Create(HttpMessageHandler handler)
    {
        ConstructorInfo constructor = typeof(NetworkClient).Assembly.GetTypes()
            .SelectMany(type => type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            .Single(ctor => ctor.GetParameters().Select(parameter => parameter.ParameterType)
                .SequenceEqual([typeof(HttpMessageHandler), typeof(TimeSpan), typeof(Version)]));
        object pipeline = constructor.Invoke([handler, TimeSpan.FromSeconds(30), HttpVersion.Version20]);
        MethodInfo lease = pipeline.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(method => method.ReturnType == typeof(HttpMessageHandler) && method.GetParameters().Length == 0);
        MethodInfo retire = pipeline.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0);

        return (() => (HttpMessageHandler)lease.Invoke(pipeline, null)!, () => retire.Invoke(pipeline, null));
    }

    private sealed class TrackingHandler : HttpMessageHandler
    {
        public int Disposed;

        public bool Hold { get; init; }

        public bool Fail { get; set; }

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Entered.TrySetResult();

            if (Hold)
            {
                await Continue.Task.WaitAsync(token);
            }

            if (Fail)
            {
                throw new HttpRequestException("测试网络失败");
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("完整正文") };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Interlocked.Increment(ref Disposed);
            }

            base.Dispose(disposing);
        }
    }
}
