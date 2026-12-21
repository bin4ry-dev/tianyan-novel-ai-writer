using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Text;
using global::TY.Services.Framework.Search;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Framework.Search;

public class SearchToolsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeWebSearch : IWebSearch
    {
        public List<WebSearchHit> Hits { get; } = [];

        public List<string> Queries { get; } = [];

        public ValueTask<IReadOnlyList<WebSearchHit>> TrySearchAsync(string query, CancellationToken token)
        {
            Queries.Add(query);

            return ValueTask.FromResult<IReadOnlyList<WebSearchHit>>(Hits);
        }
    }

    private sealed class FakeWebFetch : IWebFetch
    {
        public WebPage? Page { get; set; }

        public List<string> Urls { get; } = [];

        public ValueTask<WebPage?> TryFetchAsync(string url, CancellationToken token)
        {
            Urls.Add(url);

            return ValueTask.FromResult(Page);
        }
    }

    private static JsonElement Args(string key, string value)
    {
        using JsonDocument document = JsonDocument.Parse($"{{\"{key}\":\"{value}\"}}");

        return document.RootElement.Clone();
    }

    private static async Task<string> Run(IAgentTool tool, string key, string value)
    {
        object? result = await tool.InvokeAsync(new AgentToolCall("Work-0001", Args(key, value)), Token);

        return Assert.IsType<string>(result);
    }

    private static async Task<GenerationDiagnostic> Failure(IAgentTool tool, string key, string value)
    {
        object? result = await tool.InvokeAsync(new AgentToolCall("Work-0001", Args(key, value)), Token);
        return Assert.IsType<GenerationDiagnostic>(result);
    }

    [Fact]
    public async Task SearchToolReportsHitsAndIsReadOnly()
    {
        FakeWebSearch search = new();
        search.Hits.Add(new WebSearchHit("神秘复苏", "https://x/book/1", "简介"));

        WebSearchTool tool = new(search, new RecordingLogger<WebSearchTool>());

        Assert.True(tool.IsReadOnly);
        Assert.Equal(WebTools.Search, tool.Name);

        string result = await Run(tool, WebTools.Query, "神秘复苏");

        Assert.Equal("神秘复苏", Assert.Single(search.Queries));
        Assert.Contains("神秘复苏", result);
        Assert.Contains("https://x/book/1", result);
    }

    [Fact]
    public async Task SearchToolWithNoHitsSaysSo()
    {
        WebSearchTool tool = new(new FakeWebSearch(), new RecordingLogger<WebSearchTool>());

        GenerationDiagnostic result = await Failure(tool, WebTools.Query, "查无此物");

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WebTools.Search, result.Tool);
    }

    [Fact]
    public async Task FetchToolReturnsTitleAndContentAndIsReadOnly()
    {
        FakeWebFetch fetch = new() { Page = new WebPage("https://x/p", "标题", "正文内容") };

        WebFetchTool tool = new(fetch, new RecordingLogger<WebFetchTool>());

        Assert.True(tool.IsReadOnly);
        Assert.Equal(WebTools.Fetch, tool.Name);

        string result = await Run(tool, WebTools.Url, "https://x/p");

        Assert.Contains("标题", result);
        Assert.Contains("正文内容", result);
    }

    [Fact]
    public async Task FetchToolWithNothingSaysSo()
    {
        WebFetchTool tool = new(new FakeWebFetch(), new RecordingLogger<WebFetchTool>());

        GenerationDiagnostic result = await Failure(tool, WebTools.Url, "https://x/p");

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WebTools.Fetch, result.Tool);
    }
}
