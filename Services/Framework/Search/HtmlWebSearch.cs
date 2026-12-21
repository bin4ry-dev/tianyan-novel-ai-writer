using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Http;

namespace TY.Services.Framework.Search;

public sealed class HtmlWebSearch : IWebSearch
{
    public const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36";

    public const int EngineTimeoutSeconds = 12;

    public const int MaxResults = 15;

    public const int MaxBytes = 5 * 1024 * 1024;

    private const double RrfConstant = 60.0;

    private readonly IHttpAccess _http;

    private readonly ILogger<HtmlWebSearch> _logger;

    public HtmlWebSearch(IHttpAccess http, ILogger<HtmlWebSearch> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async ValueTask<IReadOnlyList<WebSearchHit>> TrySearchAsync(string query, CancellationToken token)
    {
        return (await TrySearchDetailedAsync(query, token)).Hits;
    }

    public async ValueTask<WebSearchResult> TrySearchDetailedAsync(string query, CancellationToken token)
    {
        string trimmed = query.Trim();

        if (trimmed.Length == 0)
        {
            return Failed(new(GenerationCause.InvalidArguments));
        }

        using HttpClient client = _http.Create();

        WebSearchResult[] harvested = await Task.WhenAll(
            SearchEngines.All.Select(engine => OneAsync(client, engine, trimmed, token)));

        Dictionary<string, Merged> merged = new(StringComparer.OrdinalIgnoreCase);

        foreach (WebSearchResult result in harvested)
        {
            for (int rank = 0; rank < result.Hits.Count; rank++)
            {
                Fuse(merged, result.Hits[rank], rank);
            }
        }

        if (merged.Count == 0)
        {
            _logger.LogWarning("联网检索这一次没有取得结果：{Query}", trimmed);
            GenerationDiagnostic[] failures = [.. harvested
                .Select(result => result.Diagnostic).OfType<GenerationDiagnostic>().Distinct()];

            return Failed(failures.Length switch
            {
                0 => new(GenerationCause.NoResult),
                1 => failures[0],
                _ => new(GenerationCause.SearchUnavailable)
            });
        }

        return new(
        [
            .. merged.Values
                .OrderByDescending(row => row.Score)
                .ThenBy(row => row.Hit.Url, StringComparer.Ordinal)
                .Take(MaxResults)
                .Select(row => row.Hit)
        ]);
    }

    private async Task<WebSearchResult> OneAsync(
        HttpClient client,
        SearchEngine engine,
        string query,
        CancellationToken token)
    {
        string url = engine.UrlTemplate.Replace("{query}", Uri.EscapeDataString(query), StringComparison.Ordinal);

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(token);

        timeout.CancelAfter(TimeSpan.FromSeconds(EngineTimeoutSeconds));

        try
        {
            using HttpRequestMessage request = new(HttpMethod.Get, url);

            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
            request.Headers.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9,en;q=0.8");

            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("检索引擎 {Engine} 回了状态码 {Status}", engine.Id, (int)response.StatusCode);

                return Failed(new(GenerationCause.ProviderFailure) { Count = (int)response.StatusCode });
            }

            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                _logger.LogWarning("检索引擎 {Engine} 的响应超过读取上限 {Limit} 字节", engine.Id, MaxBytes);

                return Failed(new(GenerationCause.SearchUnavailable) { Detail = SearchText.StatusResponseTooLarge(MaxBytes) });
            }

            byte[] bytes = await SafeHttp.ReadAsync(response.Content, MaxBytes + 1, timeout.Token);

            if (bytes.Length > MaxBytes)
            {
                _logger.LogWarning("检索引擎 {Engine} 的响应超过读取上限 {Limit} 字节", engine.Id, MaxBytes);

                return Failed(new(GenerationCause.SearchUnavailable) { Detail = SearchText.StatusResponseTooLarge(MaxBytes) });
            }

            string html = HttpText.Decode(bytes, response.Content.Headers.ContentType?.CharSet);

            return new(await Task.Run(() => SearchHtml.Parse(engine, html, url), timeout.Token));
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
                OperationCanceledException when timeout.IsCancellationRequested => new(GenerationCause.RequestTimeout) { Limit = EngineTimeoutSeconds },
                System.IO.IOException => new(GenerationCause.NetworkFailure),
                _ => GenerationDiagnostics.FromException(failure)
            };
            _logger.LogWarning("检索引擎 {Engine} 没答上来，类型 {Type}，原因 {Cause}",
                engine.Id, failure.GetType().Name, diagnostic.Cause);

            return Failed(diagnostic);
        }
    }

    private static WebSearchResult Failed(GenerationDiagnostic diagnostic)
    {
        return new([]) { Diagnostic = diagnostic with { Tool = WebTools.Search } };
    }

    private static void Fuse(Dictionary<string, Merged> merged, WebSearchHit hit, int rank)
    {
        double score = 1.0 / (RrfConstant + rank + 1);

        if (merged.TryGetValue(hit.Url, out Merged? existing))
        {
            existing.Score += score;

            if (hit.Snippet.Length > existing.Hit.Snippet.Length)
            {
                existing.Hit = existing.Hit with { Snippet = hit.Snippet };
            }

            return;
        }

        merged[hit.Url] = new Merged { Hit = hit, Score = score };
    }

    private sealed class Merged
    {
        public WebSearchHit Hit { get; set; } = null!;

        public double Score { get; set; }
    }
}
