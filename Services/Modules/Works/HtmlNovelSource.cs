using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Http;
using TY.Modules.Works;

namespace TY.Services.Modules.Works;

public sealed class HtmlNovelSource : INovelSource
{
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

    public const string SearchUrl = "http://www.shuquta.com/modules/article/search.php?searchkey=";

    public const int MinDelayMilliseconds = 400;

    public const int MaxDelayMilliseconds = 1200;

    public const int RequestTimeoutSeconds = 30;

    public const int MaxBytes = 5 * 1024 * 1024;

    private readonly IHttpAccess _http;

    private readonly ILogger<HtmlNovelSource> _logger;

    public HtmlNovelSource(IHttpAccess http, ILogger<HtmlNovelSource> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async ValueTask<IReadOnlyList<NovelSearchHit>> TrySearchAsync(string keyword, CancellationToken token)
    {
        string trimmed = keyword.Trim();

        if (trimmed.Length == 0)
        {
            return [];
        }

        string url = SearchUrl + Uri.EscapeDataString(trimmed);
        string? html = await FetchAsync(url, token);

        if (html is null)
        {
            return [];
        }

        IReadOnlyList<NovelSearchHit> hits = NovelHtml.ParseSearch(html, url);

        if (hits.Count == 0)
        {
            _logger.LogWarning("默认书源搜索没有命中：{Keyword}", trimmed);
        }

        return hits;
    }

    public async ValueTask<NovelBook?> TryResolveBookAsync(string url, CancellationToken token)
    {
        string? html = await FetchAsync(url, token);

        if (html is null)
        {
            return null;
        }

        NovelBook book = NovelHtml.ParseBook(html, url);

        if (book.Title.Length == 0 && book.Chapters.Count == 0)
        {
            _logger.LogWarning("目录页里既没解析出书名也没解析出章节：{Url}", url);

            return null;
        }

        return book;
    }

    public async ValueTask<NovelChapter?> TryFetchChapterAsync(string url, CancellationToken token)
    {
        await Task.Delay(Random.Shared.Next(MinDelayMilliseconds, MaxDelayMilliseconds), token);

        string? html = await FetchAsync(url, token);

        if (html is null)
        {
            return null;
        }

        NovelChapter chapter = NovelHtml.ParseChapter(html, url);

        if (chapter.Body.Trim().Length == 0)
        {
            _logger.LogWarning("章节页解析出来的正文是空的：{Url}", url);

            return null;
        }

        return chapter;
    }

    private async Task<string?> FetchAsync(string url, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? target)
            || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(target.UserInfo))
        {
            _logger.LogWarning("抓取地址不是合法的网址：{Url}", url);

            return null;
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);

        timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

        try
        {
            using HttpClient client = _http.CreateNonRedirecting();
            using HttpResponseMessage? response = await SafeHttp.GetAsync(client, target, Decorate, timeout.Token);

            if (response is null)
            {
                _logger.LogWarning("抓取地址解析到非公网地址或跳转异常，拒绝：{Url}", url);

                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("抓取被拒，状态码 {Status}：{Url}", (int)response.StatusCode, url);

                return null;
            }

            if (response.Content.Headers.ContentLength > MaxBytes)
            {
                _logger.LogWarning("抓取页面超过读取上限：{Url}", url);

                return null;
            }

            byte[] bytes = await SafeHttp.ReadAsync(response.Content, MaxBytes + 1, timeout.Token);

            if (bytes.Length > MaxBytes)
            {
                _logger.LogWarning("抓取页面超过读取上限：{Url}", url);

                return null;
            }

            return HttpText.Decode(bytes, response.Content.Headers.ContentType?.CharSet);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
            when (failure is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException)
        {
            _logger.LogWarning(failure, "抓取没成功：{Url}", url);

            return null;
        }
    }

    private static void Decorate(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
    }
}
