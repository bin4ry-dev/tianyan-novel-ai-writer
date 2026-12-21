using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.Common.Contracts;

public sealed record WebSearchHit(string Title, string Url, string Snippet);

public sealed record WebPage(string Url, string Title, string Content);

public sealed record WebSearchResult(IReadOnlyList<WebSearchHit> Hits)
{
    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed record WebFetchResult(WebPage? Page)
{
    public GenerationDiagnostic? Diagnostic { get; init; }
}

public static class WebTools
{
    public const string Search = "web_search";

    public const string Fetch = "web_fetch";

    public const string Query = "query";

    public const string Url = "url";
}

public interface IWebSearch
{
    ValueTask<IReadOnlyList<WebSearchHit>> TrySearchAsync(string query, CancellationToken token);

    async ValueTask<WebSearchResult> TrySearchDetailedAsync(string query, CancellationToken token)
    {
        IReadOnlyList<WebSearchHit> hits = await TrySearchAsync(query, token);
        return new(hits)
        {
            Diagnostic = hits.Count == 0 ? new(GenerationCause.NoResult) { Tool = WebTools.Search } : null
        };
    }
}

public interface IWebFetch
{
    ValueTask<WebPage?> TryFetchAsync(string url, CancellationToken token);

    async ValueTask<WebFetchResult> TryFetchDetailedAsync(string url, CancellationToken token)
    {
        WebPage? page = await TryFetchAsync(url, token);
        return new(page)
        {
            Diagnostic = page is null ? new(GenerationCause.NoResult) { Tool = WebTools.Fetch } : null
        };
    }
}
