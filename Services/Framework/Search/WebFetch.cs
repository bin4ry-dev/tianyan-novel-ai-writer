using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Http;

namespace TY.Services.Framework.Search;

public sealed class WebFetch : IWebFetch
{
    public const int TimeoutSeconds = 30;

    public const int MaxBytes = 5 * 1024 * 1024;

    private readonly IHttpAccess _http;

    private readonly ILogger<WebFetch> _logger;

    public WebFetch(IHttpAccess http, ILogger<WebFetch> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async ValueTask<WebPage?> TryFetchAsync(string url, CancellationToken token)
    {
        return (await TryFetchDetailedAsync(url, token)).Page;
    }

    public async ValueTask<WebFetchResult> TryFetchDetailedAsync(string url, CancellationToken token)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? target)
            || (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(target.UserInfo))
        {
            _logger.LogWarning("抓取地址不合法");

            return Failed(new(GenerationCause.InvalidArguments));
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);

        timeout.CancelAfter(TimeSpan.FromSeconds(TimeoutSeconds));

        try
        {
            using HttpClient client = _http.CreateNonRedirecting();
            using HttpResponseMessage? response = await SafeHttp.GetAsync(client, target, Decorate, timeout.Token);

            if (response is null)
            {
                _logger.LogWarning("抓取地址或跳转未通过安全检查");

                return Failed(new(GenerationCause.SearchUnavailable) { Detail = SearchText.StatusAddressRejected });
            }

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("抓取被拒，状态码 {Status}", (int)response.StatusCode);

                return Failed(new(GenerationCause.ProviderFailure) { Count = (int)response.StatusCode });
            }

            Uri landed = response.RequestMessage?.RequestUri ?? target;

            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                return Failed(new(GenerationCause.SearchUnavailable) { Detail = SearchText.StatusResponseTooLarge(MaxBytes) });
            }

            byte[] body = await SafeHttp.ReadAsync(response.Content, MaxBytes, timeout.Token);

            if (body.Length == 0)
            {
                return Failed(new(GenerationCause.NoResult) { Detail = SearchText.StatusResponseEmpty });
            }

            string media = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? string.Empty;
            string text = HttpText.Decode(body, response.Content.Headers.ContentType?.CharSet);

            WebPage? page = await Task.Run(() => Render(landed.ToString(), media, text), timeout.Token);
            return page is null
                ? Failed(new(GenerationCause.NoResult) { Detail = SearchText.StatusContentUnavailable })
                : new(page);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception failure)
            when (failure is HttpRequestException or System.IO.IOException or OperationCanceledException or TimeoutException or InvalidOperationException)
        {
            GenerationDiagnostic diagnostic = failure switch
            {
                OperationCanceledException when timeout.IsCancellationRequested => new(GenerationCause.RequestTimeout) { Limit = TimeoutSeconds },
                System.IO.IOException => new(GenerationCause.NetworkFailure),
                _ => GenerationDiagnostics.FromException(failure)
            };
            _logger.LogWarning("抓取没成功，类型 {Type}，原因 {Cause}", failure.GetType().Name, diagnostic.Cause);

            return Failed(diagnostic);
        }
    }

    private static WebFetchResult Failed(GenerationDiagnostic diagnostic)
    {
        return new(null) { Diagnostic = diagnostic with { Tool = WebTools.Fetch } };
    }

    private static void Decorate(HttpRequestMessage request)
    {
        request.Headers.TryAddWithoutValidation("User-Agent", HtmlWebSearch.UserAgent);
        request.Headers.TryAddWithoutValidation(
            "Accept",
            "text/html,application/xhtml+xml,text/plain;q=0.9,application/json;q=0.7,*/*;q=0.1");
    }

    private static WebPage? Render(string url, string media, string body)
    {
        if (media is "text/html" or "application/xhtml+xml")
        {
            WebPage page = SearchHtml.Readable(body, url);

            return page.Content.Trim().Length == 0 ? null : page;
        }

        if (media is "application/json" or "text/json")
        {
            return new WebPage(url, string.Empty, string.Concat("```json\n", body, "\n```"));
        }

        if (media.StartsWith("text/", StringComparison.Ordinal) || media.Length == 0)
        {
            return body.Trim().Length == 0 ? null : new WebPage(url, string.Empty, body);
        }

        return null;
    }
}
