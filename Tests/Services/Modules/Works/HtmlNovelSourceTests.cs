using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public sealed class HtmlNovelSourceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OversizedPagesAreRejectedRatherThanParsedAsTruncatedBooks(bool known)
    {
        byte[] bytes = Encoding.UTF8.GetBytes("<h1>完整书名</h1>" + new string('x', 5 * 1024 * 1024));
        Content content = new(bytes, known ? bytes.Length : null);
        RecordingLogger<HtmlNovelSource> logger = new();
        HtmlNovelSource source = new(new Access(content), logger);

        Assert.Null(await source.TryResolveBookAsync("https://example.com/book/", Token));
        Assert.True(content.Disposed);
        Assert.Single(logger.Messages);
    }

    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-16")]
    [InlineData("gb18030")]
    public async Task StreamReadingPreservesDeclaredEncodingAndReleasesTheContent(string charset)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Content content = new(Encoding.GetEncoding(charset).GetBytes("<h1>完整书名</h1>"), null);
        content.Headers.ContentType = new("text/html") { CharSet = charset };
        HtmlNovelSource source = new(new Access(content), new RecordingLogger<HtmlNovelSource>());

        Assert.Equal("完整书名", (await source.TryResolveBookAsync("https://example.com/book/", Token))!.Title);
        Assert.True(content.Disposed);
    }

    [Fact]
    public async Task StreamFailuresReturnTheLoggedUnavailableResultAndDisposeTheContent()
    {
        Content content = new([], null) { Fail = true };
        RecordingLogger<HtmlNovelSource> logger = new();
        HtmlNovelSource source = new(new Access(content), logger);

        Assert.Null(await source.TryResolveBookAsync("https://example.com/book/", Token));
        Assert.True(content.Disposed);
        Assert.Contains(logger.Messages, message => message.Contains("抓取没成功", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CallerCancellationRemainsCancellationAndReleasesTheResponse()
    {
        using CancellationTokenSource stop = new();
        Content content = new([], null) { Cancel = stop };
        HtmlNovelSource source = new(new Access(content), new RecordingLogger<HtmlNovelSource>());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await source.TryResolveBookAsync("https://example.com/book/", stop.Token));
        Assert.True(content.Disposed);
    }

    private sealed class Access(Content content) : IHttpAccess
    {
        public HttpClient Create() => new(new Handler(content));

        public HttpClient CreateStreaming() => Create();

        public HttpClient CreateNonRedirecting() => Create();

        public HttpClient CreateTrusted() => Create();
    }

    private sealed class Handler(Content content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    private sealed class Content(byte[] bytes, long? length) : HttpContent
    {
        public bool Disposed { get; private set; }

        public bool Fail { get; init; }

        public CancellationTokenSource? Cancel { get; init; }

        protected override bool TryComputeLength(out long value)
        {
            value = length ?? 0;

            return length.HasValue;
        }

        protected override Task<Stream> CreateContentReadStreamAsync()
        {
            if (Cancel is not null)
            {
                Cancel.Cancel();

                return Task.FromCanceled<Stream>(Cancel.Token);
            }

            return Fail
                ? Task.FromException<Stream>(new IOException("测试响应中断"))
                : Task.FromResult<Stream>(new MemoryStream(bytes, writable: false));
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return stream.WriteAsync(bytes).AsTask();
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
