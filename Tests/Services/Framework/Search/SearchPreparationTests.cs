using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Framework.Search;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Framework.Search;

public sealed class SearchPreparationTests(ITestOutputHelper output)
{
    private static readonly Func<IHtmlDocument, IElement> Select = (Func<IHtmlDocument, IElement>)typeof(SearchHtml)
        .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
        .Single(method => method.ReturnType == typeof(IElement)
            && method.GetParameters() is [{ ParameterType: var type }]
            && type == typeof(IHtmlDocument))
        .CreateDelegate(typeof(Func<IHtmlDocument, IElement>));

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(200)]
    public void BottomUpContainerSelectionMatchesTheOriginalIncludingCommentsLinksAndTies(int depth)
    {
        using IHtmlDocument document = new HtmlParser().ParseDocument(Html(depth));
        IElement expected = Original(document);
        IElement actual = Select(document);
        Assert.Same(expected, actual);
        Assert.Equal(expected.TextContent, actual.TextContent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryEngineStillRunsTogetherAndAnOversizedOneCannotDiscardTheSlowEngine(bool oversized)
    {
        SearchAccess access = new(oversized);
        RecordingLogger<HtmlWebSearch> logger = new();
        HtmlWebSearch search = new(access, logger);
        IReadOnlyList<WebSearchHit> hits = await search.TrySearchAsync("完整检索", TestContext.Current.CancellationToken);

        Assert.Equal(11, access.Requests.Count);
        Assert.Equal(11, access.Requests.Distinct().Count());
        Assert.Contains(hits, hit => hit.Url == "https://example.com/slow" && hit.Title == "慢引擎结果");
        Assert.Equal(oversized ? 1 : 2, hits.Count);

        if (!oversized)
        {
            Assert.Contains(hits, hit => hit.Url == "https://example.com/fast");
        }

        Assert.Equal(11, access.Disposed);
    }

    [Fact]
    public async Task AResponseStreamFailureIsReportedAsAnUnavailableEngineRatherThanEscaping()
    {
        BrokenAccess access = new();
        RecordingLogger<HtmlWebSearch> logger = new();
        HtmlWebSearch search = new(access, logger);

        Assert.Empty(await search.TrySearchAsync("完整检索", TestContext.Current.CancellationToken));
        Assert.Equal(11, access.Disposed);
        Assert.Equal(11, logger.Messages.Count(message => message.Contains(nameof(System.IO.IOException), StringComparison.Ordinal)));
        Assert.DoesNotContain(logger.Messages, message => message.Contains("测试响应中断", StringComparison.Ordinal));
        WebSearchResult detailed = await search.TrySearchDetailedAsync("完整检索", TestContext.Current.CancellationToken);
        Assert.Equal(GenerationCause.NetworkFailure, detailed.Diagnostic?.Cause);
        Assert.Empty(detailed.Hits);
    }

    private sealed class BrokenAccess : IHttpAccess
    {
        public int Disposed;

        public HttpClient Create() => new(new BrokenHandler(this));

        public HttpClient CreateStreaming() => Create();

        public HttpClient CreateNonRedirecting() => Create();

        public HttpClient CreateTrusted() => Create();
    }

    private sealed class BrokenHandler(BrokenAccess access) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new BrokenContent(access) });
        }
    }

    private sealed class BrokenContent(BrokenAccess access) : HttpContent
    {
        protected override Task<System.IO.Stream> CreateContentReadStreamAsync() => Task.FromResult<System.IO.Stream>(new BrokenStream());

        protected override Task SerializeToStreamAsync(System.IO.Stream stream, TransportContext? context) => Task.FromException(new System.IO.IOException("测试响应中断"));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;

            return false;
        }

        protected override void Dispose(bool disposing)
        {
            Interlocked.Increment(ref access.Disposed);
            base.Dispose(disposing);
        }
    }

    private sealed class BrokenStream : System.IO.MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            return ValueTask.FromException<int>(new System.IO.IOException("测试响应中断"));
        }
    }

    private sealed class SearchAccess(bool oversized) : IHttpAccess
    {
        public ConcurrentBag<string> Requests { get; } = [];

        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Disposed;

        public HttpClient Create() => new(new SearchHandler(this, oversized));

        public HttpClient CreateStreaming() => Create();

        public HttpClient CreateNonRedirecting() => Create();

        public HttpClient CreateTrusted() => Create();
    }

    private sealed class SearchHandler(SearchAccess access, bool oversized) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string host = request.RequestUri!.Host;
            access.Requests.Add(host);

            if (access.Requests.Count == 11)
            {
                access.Ready.TrySetResult();
            }

            await access.Ready.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
            string html = string.Empty;

            if (host == "www.bing.com")
            {
                await Task.Delay(30, token);
                html = "<li class='b_algo'><h2><a href='https://example.com/slow'>慢引擎结果</a></h2><div class='b_caption'><p>完整摘要</p></div></li>";
            }

            if (host == "www.so.com")
            {
                html = "<div class='res-list'><h3><a href='https://example.com/fast'>快结果</a></h3></div>";
            }

            TrackingContent content = new(html, access);

            if (host == "www.so.com" && oversized)
            {
                content.Headers.ContentLength = HtmlWebSearch.MaxBytes + 1;
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }
    }

    private sealed class TrackingContent(string body, SearchAccess access) : StringContent(body, Encoding.UTF8, "text/html")
    {
        private bool _disposed;

        protected override void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                _disposed = true;
                Interlocked.Increment(ref access.Disposed);
            }

            base.Dispose(disposing);
        }
    }

    [Fact(Explicit = true)]
    public void ReportNestedContainerSelection()
    {
        ProbeReport report = new("网页容器选择");
        using IHtmlDocument document = new HtmlParser().ParseDocument(Html(200));

        for (int round = 0; round < report.Repeat + 3; round++)
        {
            report.Warming = round < 3;
            IElement before = report.Measure("B7 原逐节点统计", () => Original(document));
            IElement after = report.Measure("B7 自底向上统计", () => Select(document));
            Assert.Same(before, after);
            report.Output("B7 选中完整文本", after.TextContent);
        }

        report.Write(output);
    }

    private static string Html(int depth)
    {
        return "<html><body><div><a href='/'>" + new string('链', 300) + "</a></div>"
            + "<!--" + new string('注', 500) + "-->"
            + string.Concat(Enumerable.Repeat("<section><div><span>正文&lt;&amp;&gt;</span>", depth))
            + "<p>" + new string('文', 300) + "</p><a href='/a'>链接文字</a>"
            + string.Concat(Enumerable.Repeat("</div></section>", depth))
            + "<div><p>" + new string('乙', 300) + "</p></div></body></html>";
    }

    private static IElement Original(IHtmlDocument document)
    {
        foreach (string selector in new[] { "article", "main", "#content", "#article", ".article", ".post", ".content", ".read-content" })
        {
            IElement? node = document.QuerySelector(selector);

            if (node is not null && Score(node) >= 200)
            {
                return node;
            }
        }

        IElement? best = null;
        int highest = 0;

        foreach (IElement node in document.QuerySelectorAll("div, section, article, main, td"))
        {
            int score = Score(node);

            if (score > highest)
            {
                highest = score;
                best = node;
            }
        }

        return highest >= 200 && best is not null ? best : document.Body ?? document.DocumentElement;
    }

    private static int Score(IElement node)
    {
        int total = node.TextContent.Length;

        if (total < 200)
        {
            return 0;
        }

        int linked = node.QuerySelectorAll("a").Sum(anchor => anchor.TextContent.Length);

        return linked * 2 >= total ? 0 : total - linked;
    }
}
