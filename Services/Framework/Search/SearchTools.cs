using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Framework.Search;

public sealed class WebSearchTool : AgentTool
{
    public const int MaxSnippet = 240;

    private readonly IWebSearch _search;

    private readonly ILogger<WebSearchTool> _logger;

    public WebSearchTool(IWebSearch search, ILogger<WebSearchTool> logger)
    {
        _search = search;
        _logger = logger;
    }

    public override string Name => WebTools.Search;

    public override string Description => SearchText.ToolSearchDescription;

    public override bool IsReadOnly => true;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema.Text(WebTools.Query, SearchText.ArgumentQuery));
    }

    public override string Preview(JsonElement arguments)
    {
        return Optional(arguments, WebTools.Query) is { } query
            ? SearchText.PreviewSearch(query)
            : string.Empty;
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        if (Optional(call.Arguments, WebTools.Query) is not { } query)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name };
        }

        WebSearchResult result = await _search.TrySearchDetailedAsync(query, token);
        IReadOnlyList<WebSearchHit> hits = result.Hits;

        if (hits.Count == 0)
        {
            _logger.LogWarning("联网搜索未返回可用结果");

            return result.Diagnostic ?? new GenerationDiagnostic(GenerationCause.NoResult) { Tool = Name };
        }

        StringBuilder body = new();

        for (int index = 0; index < hits.Count; index++)
        {
            WebSearchHit hit = hits[index];

            body.Append(index + 1);
            body.Append(". ");
            body.AppendLine(hit.Title);
            body.Append("   ");
            body.AppendLine(hit.Url);

            if (hit.Snippet.Length > 0)
            {
                body.Append("   ");
                body.AppendLine(SearchArgs.Cut(hit.Snippet, MaxSnippet));
            }
        }

        return body.ToString().TrimEnd();
    }
}

public sealed class WebFetchTool : AgentTool
{
    public const int MaxContent = 8000;

    private readonly IWebFetch _fetch;

    private readonly ILogger<WebFetchTool> _logger;

    public WebFetchTool(IWebFetch fetch, ILogger<WebFetchTool> logger)
    {
        _fetch = fetch;
        _logger = logger;
    }

    public override string Name => WebTools.Fetch;

    public override string Description => SearchText.ToolFetchDescription;

    public override bool IsReadOnly => true;

    protected override AgentToolSchema Describe()
    {
        return AgentToolSchema.Build(schema => schema.Text(WebTools.Url, SearchText.ArgumentUrl));
    }

    public override string Preview(JsonElement arguments)
    {
        return Optional(arguments, WebTools.Url) is { } url
            ? SearchText.PreviewFetch(url)
            : string.Empty;
    }

    public override async ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token)
    {
        if (Optional(call.Arguments, WebTools.Url) is not { } url)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name };
        }

        WebFetchResult result = await _fetch.TryFetchDetailedAsync(url, token);
        WebPage? page = result.Page;

        if (page is null)
        {
            _logger.LogWarning("网页抓取未返回可用结果");

            return result.Diagnostic ?? new GenerationDiagnostic(GenerationCause.NoResult) { Tool = Name };
        }

        string content = SearchArgs.Cut(page.Content, MaxContent);

        return page.Title.Length > 0 ? string.Concat("# ", page.Title, "\n\n", content) : content;
    }
}

internal static class SearchArgs
{
    public static string Cut(string text, int max)
    {
        return text.Length <= max ? text : text[..max];
    }
}
