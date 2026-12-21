using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Platform.Network;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.Platform.Network;

public sealed class NetworkReplayBufferTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheOriginalContentKeepsOwnershipAndSerializesOnceAcrossRetries()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("完整请求体与签名 Ab+/=\\u4e2d\r\n😀");
        GeneratedContent original = new(bytes);
        original.Headers.TryAddWithoutValidation("X-Content-Probe", "unchanged");
        Capture sink = new();
        using HttpClient client = new(new RetryHandler(2, RetryBackoff.Fixed, 0, NullLogger.Instance) { InnerHandler = sink });
        HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid") { Content = original };

        using (request)
        {
            using (HttpResponseMessage response = await client.SendAsync(request, Token))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(3, sink.Bodies.Count);
                Assert.All(sink.Bodies, actual => Assert.Equal(bytes, actual));
                Assert.All(sink.Headers, headers => Assert.Equal("unchanged", headers));
                Assert.Equal(1, original.Serialized);
                Assert.Same(original, request.Content);
                Assert.False(original.Disposed);
            }
        }

        Assert.True(original.Disposed);
    }

    [Fact]
    public async Task BufferingFailureLeavesTheOriginalContentOwnedByTheRequest()
    {
        GeneratedContent original = new([1, 2, 3]) { Fails = true };

        using (HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid") { Content = original })
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => NetworkRetries.TryBufferAsync(request, Token));
            Assert.Same(original, request.Content);
            Assert.False(original.Disposed);
        }

        Assert.True(original.Disposed);
    }

    [Fact]
    public async Task CancellingBufferingNeverSendsAPartialRequest()
    {
        using CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(Token);
        GeneratedContent original = new([1, 2, 3]) { Wait = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        Capture sink = new();
        using HttpClient client = new(new RetryHandler(2, RetryBackoff.Fixed, 0, NullLogger.Instance) { InnerHandler = sink });
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid") { Content = original };
        Task<HttpResponseMessage> pending = client.SendAsync(request, cancellation.Token);
        await original.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Empty(sink.Bodies);
        Assert.Same(original, request.Content);
    }

    [Fact(Explicit = true)]
    public async Task ReportKnownLengthReplayBuffering()
    {
        ProbeReport report = new("B9 已知长度请求的完整缓冲和三次重放");

        foreach (int length in new[] { 4096, 256 * 1024, 2 * 1024 * 1024 })
        {
            byte[] bytes = new byte[length];
            new Random(17).NextBytes(bytes);

            for (int round = 0; round <= report.Repeat; round++)
            {
                report.Warming = round == 0;
                using GeneratedContent content = new(bytes);
                using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid") { Content = content };
                string name = $"B9 {length}字节缓冲及重放";
                await report.MeasureAsync(name, async () =>
                {
                    Assert.True(await NetworkRetries.TryBufferAsync(request, Token));

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        HttpRequestMessage replay = NetworkRetries.Replay(request);
                        await replay.Content!.CopyToAsync(Stream.Null, Token);
                        replay.Content = null;
                        replay.Dispose();
                    }

                    return true;
                });
                report.Output(name, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(await request.Content!.ReadAsByteArrayAsync(Token))));
                report.Count(name + "序列化次数", content.Serialized);
            }
        }

        report.Write(output);
    }

    private sealed class GeneratedContent(byte[] bytes) : HttpContent
    {
        public int Serialized { get; private set; }

        public bool Disposed { get; private set; }

        public bool Fails { get; init; }

        public TaskCompletionSource? Wait { get; init; }

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override bool TryComputeLength(out long length)
        {
            length = bytes.Length;

            return true;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return SerializeToStreamAsync(stream, context, CancellationToken.None);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            Serialized++;
            Entered.TrySetResult();

            if (Wait is not null)
            {
                await Wait.Task.WaitAsync(token);
            }

            if (Fails)
            {
                throw new IOException("合成读取失败");
            }

            await stream.WriteAsync(bytes, token);
        }

        protected override void Dispose(bool disposing)
        {
            Disposed |= disposing;
            base.Dispose(disposing);
        }
    }

    private sealed class Capture : HttpMessageHandler
    {
        public List<byte[]> Bodies { get; } = [];

        public List<string> Headers { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsByteArrayAsync(token));
            Headers.Add(string.Join(",", request.Content.Headers.GetValues("X-Content-Probe")));

            return new HttpResponseMessage(Bodies.Count < 3 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {
                Content = new StringContent("完整响应")
            };
        }
    }
}
