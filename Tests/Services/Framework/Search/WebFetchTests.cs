using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Framework.Search;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Framework.Search;

public class WebFetchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0, null)]
    [InlineData(7, null)]
    [InlineData(7, 2)]
    [InlineData(7, 100)]
    [InlineData(5242887, null)]
    [InlineData(7, 5242881)]
    public async Task PooledReadingKeepsTheExistingLimitEvenWhenLengthIsMissingOrWrong(int size, int? length)
    {
        byte[] bytes = Enumerable.Repeat((byte)'a', size).ToArray();
        Access access = new(bytes, length);
        WebFetch fetch = new(access, new RecordingLogger<WebFetch>());
        WebPage? result = await fetch.TryFetchAsync("https://example.invalid/page", Token);

        if (size == 0 || length > WebFetch.MaxBytes)
        {
            Assert.Null(result);
        }
        else
        {
            Assert.NotNull(result);
            Assert.Equal(new string('a', Math.Min(size, WebFetch.MaxBytes)), result.Content);
        }

        Assert.True(access.Stream.Disposed);
    }

    [Fact(Explicit = true)]
    public async Task ReportFetchBufferAllocation()
    {
        ProbeReport report = new("网页抓取缓冲");

        foreach (int size in new[] { 1024, 128 * 1024, WebFetch.MaxBytes })
        {
            byte[] bytes = Enumerable.Repeat((byte)'a', size).ToArray();

            for (int round = 0; round < report.Repeat + 3; round++)
            {
                report.Warming = round < 3;
                using HttpResponseMessage beforeResponse = Response(bytes, size);
                using HttpResponseMessage afterResponse = Response(bytes, size);
                byte[] before = await report.MeasureAsync("B7 原缓冲 " + size, async () =>
                {
                    await using Stream stream = await beforeResponse.Content.ReadAsStreamAsync(Token);
                    byte[] buffer = new byte[WebFetch.MaxBytes];
                    int filled = 0;

                    while (filled < buffer.Length)
                    {
                        int count = await stream.ReadAsync(buffer.AsMemory(filled), Token);

                        if (count == 0)
                        {
                            break;
                        }

                        filled += count;
                    }

                    return filled == buffer.Length ? buffer : buffer[..filled];
                });
                byte[] after = await report.MeasureAsync("B7 按需缓冲 " + size, () => global::TY.Framework.Common.Helpers.Http.SafeHttp.ReadAsync(afterResponse.Content, WebFetch.MaxBytes, Token));
                Assert.Equal(before, after);
                report.Output("B7 完整页面 " + size, Encoding.UTF8.GetString(after));
            }
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static HttpResponseMessage Response(byte[] bytes, long? length)
    {
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new DataContent(new ObservedStream(bytes), length) };
    }

    private sealed class ObservedStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class DataContent(ObservedStream stream, long? length) : HttpContent
    {
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(stream);

        protected override Task SerializeToStreamAsync(Stream target, TransportContext? context) => stream.CopyToAsync(target);

        protected override bool TryComputeLength(out long value)
        {
            value = length ?? 0;

            return length.HasValue;
        }

        protected override void Dispose(bool disposing)
        {
            stream.Dispose();
            base.Dispose(disposing);
        }
    }

    private sealed class Access(byte[] bytes, long? length) : IHttpAccess
    {
        public ObservedStream Stream { get; } = new(bytes);

        public HttpClient Create() => CreateNonRedirecting();

        public HttpClient CreateStreaming() => CreateNonRedirecting();

        public HttpClient CreateTrusted() => CreateNonRedirecting();

        public HttpClient CreateNonRedirecting() => new(new Handler(this, length));
    }

    private sealed class Handler(Access access, long? length) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            HttpResponseMessage response = new(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new DataContent(access.Stream, length)
            };
            response.Content.Headers.ContentType = new("text/plain") { CharSet = "utf-8" };

            return Task.FromResult(response);
        }
    }

    private sealed class ThrowingHttpAccess : IHttpAccess
    {
        public HttpClient Create()
        {
            throw new InvalidOperationException("抓取本不该走到发请求这一步");
        }

        public HttpClient CreateStreaming()
        {
            throw new InvalidOperationException("抓取本不该走到发请求这一步");
        }

        public HttpClient CreateNonRedirecting()
        {
            throw new InvalidOperationException("抓取本不该走到发请求这一步");
        }

        public HttpClient CreateTrusted()
        {
            throw new InvalidOperationException("抓取本不该走到发请求这一步");
        }
    }

    [Theory]
    [InlineData("http://127.0.0.1/admin")]
    [InlineData("http://localhost:8080/")]
    [InlineData("http://10.0.0.5/")]
    [InlineData("http://192.168.1.1/")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://[::1]/")]
    public async Task PrivateAndLoopbackAddressesAreRefusedBeforeAnyRequest(string url)
    {
        WebFetch fetch = new(new ThrowingHttpAccess(), new RecordingLogger<WebFetch>());

        Assert.Null(await fetch.TryFetchAsync(url, Token));
    }

    [Theory]
    [InlineData("ftp://example.com/file")]
    [InlineData("file:///etc/passwd")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("not-a-url")]
    public async Task UnsupportedSchemesAndCredentialsAreRefused(string url)
    {
        WebFetch fetch = new(new ThrowingHttpAccess(), new RecordingLogger<WebFetch>());

        Assert.Null(await fetch.TryFetchAsync(url, Token));
    }
}
