using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Framework.Search;
using Xunit;

namespace TY.Tests.Services.Framework.Search;

public class SearchDiagnosticsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 真实服务拒绝与正常空结果分别返回不同原因且旧接口仍返回空(bool refused)
    {
        Access access = new((_, _) => Task.FromResult(Response(refused ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK, string.Empty)));
        HtmlWebSearch search = new(access, NullLogger<HtmlWebSearch>.Instance);
        WebSearchResult result = await search.TrySearchDetailedAsync("检索", TestContext.Current.CancellationToken);
        Assert.Empty(result.Hits);
        Assert.Equal(refused ? GenerationCause.ProviderFailure : GenerationCause.NoResult, result.Diagnostic?.Cause);
        Assert.Equal(refused ? 503 : 0, result.Diagnostic?.Count);
        Assert.Empty(await search.TrySearchAsync("检索", TestContext.Current.CancellationToken));
        Assert.Equal(22, access.Calls);
        object? toolResult = await new WebSearchTool(search, NullLogger<WebSearchTool>.Instance).InvokeAsync(
            Call(WebTools.Query, "检索"),
            TestContext.Current.CancellationToken);
        Assert.Equal(result.Diagnostic, Assert.IsType<GenerationDiagnostic>(toolResult));
    }

    [Fact]
    public async Task 引擎失败原因不一致时只报告已确认的检索不可用()
    {
        int calls = 0;
        HtmlWebSearch search = new(new Access((_, _) => Task.FromResult(Response(
            Interlocked.Increment(ref calls) % 2 == 0 ? HttpStatusCode.BadGateway : HttpStatusCode.ServiceUnavailable,
            string.Empty))),
            NullLogger<HtmlWebSearch>.Instance);
        WebSearchResult result = await search.TrySearchDetailedAsync("检索", TestContext.Current.CancellationToken);
        Assert.Equal(GenerationCause.SearchUnavailable, result.Diagnostic?.Cause);
        Assert.Empty(result.Diagnostic!.Detail);
    }

    [Theory]
    [InlineData(0, GenerationCause.NetworkFailure)]
    [InlineData(1, GenerationCause.RequestTimeout)]
    [InlineData(2, GenerationCause.Unknown)]
    public async Task 网页读取分别报告传输失败明确超时及未知取消而不猜根因(int kind, GenerationCause cause)
    {
        Exception failure = kind switch
        {
            0 => new IOException("api_key=secret-value"),
            1 => new TimeoutException("api_key=secret-value"),
            _ => new OperationCanceledException("api_key=secret-value")
        };
        Access access = new((_, _) => Task.FromException<HttpResponseMessage>(failure));
        WebFetch fetch = new(access, NullLogger<WebFetch>.Instance);
        WebFetchResult result = await fetch.TryFetchDetailedAsync("https://example.com/page", TestContext.Current.CancellationToken);
        Assert.Null(result.Page);
        Assert.Equal(cause, result.Diagnostic?.Cause);
        Assert.Equal(0, result.Diagnostic?.Limit);
        Assert.DoesNotContain("secret-value", GenerationDiagnostics.Pack(result.Diagnostic!), StringComparison.Ordinal);
        Assert.Null(await fetch.TryFetchAsync("https://example.com/page", TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("invalid-url", GenerationCause.InvalidArguments)]
    [InlineData("https://127.0.0.1/page", GenerationCause.SearchUnavailable)]
    public async Task 地址失败有准确类别且不会发送请求(string url, GenerationCause cause)
    {
        Access access = new((_, _) => throw new InvalidOperationException("不应访问网络"));
        WebFetchResult result = await new WebFetch(access, NullLogger<WebFetch>.Instance)
            .TryFetchDetailedAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(cause, result.Diagnostic?.Cause);
        Assert.Equal(0, access.Calls);
    }

    [Theory]
    [InlineData(403, 0, GenerationCause.ProviderFailure)]
    [InlineData(200, 0, GenerationCause.NoResult)]
    [InlineData(200, WebFetch.MaxBytes + 1, GenerationCause.SearchUnavailable)]
    public async Task 抓取拒绝空正文与读取上限不会混成一种猜测提示(int status, long length, GenerationCause cause)
    {
        Access access = new((_, _) =>
        {
            HttpResponseMessage response = Response((HttpStatusCode)status, string.Empty);
            response.Content.Headers.ContentLength = length;

            return Task.FromResult(response);
        });
        WebFetch fetch = new(access, NullLogger<WebFetch>.Instance);
        WebFetchResult result = await fetch.TryFetchDetailedAsync("https://example.com/page", TestContext.Current.CancellationToken);
        Assert.Equal(cause, result.Diagnostic?.Cause);
        object? toolResult = await new WebFetchTool(fetch, NullLogger<WebFetchTool>.Instance)
            .InvokeAsync(Call(WebTools.Url, "https://example.com/page"), TestContext.Current.CancellationToken);
        Assert.Equal(result.Diagnostic, Assert.IsType<GenerationDiagnostic>(toolResult));
    }

    [Fact]
    public async Task 取消由调用方继续控制而不是降成空结果()
    {
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Access access = new((_, _) =>
        {
            stop.Cancel();

            return Task.FromCanceled<HttpResponseMessage>(stop.Token);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new WebFetch(access, NullLogger<WebFetch>.Instance)
            .TryFetchDetailedAsync("https://example.com/page", stop.Token).AsTask());
    }

    [Fact]
    public async Task 参数缺失不调用搜索或抓取服务()
    {
        Access access = new((_, _) => throw new InvalidOperationException("不应访问网络"));
        WebSearchTool search = new(new HtmlWebSearch(access, NullLogger<HtmlWebSearch>.Instance), NullLogger<WebSearchTool>.Instance);
        WebFetchTool fetch = new(new WebFetch(access, NullLogger<WebFetch>.Instance), NullLogger<WebFetchTool>.Instance);

        foreach (IAgentTool tool in new IAgentTool[] { search, fetch })
        {
            GenerationDiagnostic diagnostic = Assert.IsType<GenerationDiagnostic>(await tool.InvokeAsync(
                new AgentToolCall("Work-0001", JsonSerializer.SerializeToElement(new { })),
                TestContext.Current.CancellationToken));
            Assert.Equal(GenerationCause.InvalidArguments, diagnostic.Cause);
            Assert.Equal(tool.Name, diagnostic.Tool);
        }

        Assert.Equal(0, access.Calls);
    }

    private static AgentToolCall Call(string key, string value) => new("Work-0001",
        JsonSerializer.SerializeToElement(new System.Collections.Generic.Dictionary<string, string> { [key] = value }));

    private static HttpResponseMessage Response(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/html")
    };

    private sealed class Access(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : IHttpAccess
    {
        public int Calls;

        public HttpClient Create() => new(new Handler(this, send));

        public HttpClient CreateStreaming() => Create();

        public HttpClient CreateNonRedirecting() => Create();

        public HttpClient CreateTrusted() => Create();
    }

    private sealed class Handler(Access access, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref access.Calls);

            return send(request, token);
        }
    }
}
