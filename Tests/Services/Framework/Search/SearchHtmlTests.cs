using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Framework.Search;
using Xunit;

namespace TY.Tests.Services.Framework.Search;

public class SearchHtmlTests
{
    private static readonly SearchEngine Bing = new(
        "bing",
        "https://www.bing.com/search?q={query}",
        "li.b_algo",
        "h2",
        "h2 a",
        ".b_caption p");

    private static readonly SearchEngine Duck = new(
        "duckduckgo",
        "https://html.duckduckgo.com/html/?q={query}",
        ".result",
        ".result__a",
        ".result__a",
        ".result__snippet");

    [Fact]
    public void BingResultsParseTitleUrlAndSnippet()
    {
        const string html = """
            <html><body>
            <li class="b_algo"><h2><a href="https://example.com/a?utm_source=bing&id=7">甲标题</a></h2>
              <div class="b_caption"><p>甲摘要</p></div></li>
            <li class="b_algo"><h2><a href="https://example.com/b">乙标题</a></h2>
              <div class="b_caption"><p>乙摘要</p></div></li>
            </body></html>
            """;

        IReadOnlyList<WebSearchHit> hits = SearchHtml.Parse(Bing, html, "https://www.bing.com/search?q=x");

        Assert.Equal(2, hits.Count);
        Assert.Equal("甲标题", hits[0].Title);
        Assert.Equal("https://example.com/a?id=7", hits[0].Url);
        Assert.Equal("甲摘要", hits[0].Snippet);
    }

    [Fact]
    public void DuckDuckGoRedirectLinksAreUnwrapped()
    {
        const string html = """
            <html><body>
            <div class="result">
              <a class="result__a" href="//duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fc&rut=z">丙标题</a>
              <div class="result__snippet">丙摘要</div>
            </div>
            </body></html>
            """;

        IReadOnlyList<WebSearchHit> hits = SearchHtml.Parse(Duck, html, "https://html.duckduckgo.com/html/?q=x");

        WebSearchHit hit = Assert.Single(hits);
        Assert.Equal("https://example.com/c", hit.Url);
        Assert.DoesNotContain("duckduckgo", hit.Url);
    }

    [Fact]
    public void BingCkRedirectLinksAreUnwrapped()
    {
        const string target = "https://example.com/real-page";
        string packed = "a1" + Convert.ToBase64String(Encoding.UTF8.GetBytes(target))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        string html = $$"""
            <html><body>
            <li class="b_algo"><h2><a href="https://www.bing.com/ck/a?ver=2&u={{packed}}">目标标题</a></h2>
              <div class="b_caption"><p>摘要</p></div></li>
            </body></html>
            """;

        IReadOnlyList<WebSearchHit> hits = SearchHtml.Parse(Bing, html, "https://www.bing.com/search?q=x");

        WebSearchHit hit = Assert.Single(hits);
        Assert.Equal(target, hit.Url);
        Assert.DoesNotContain("bing.com", hit.Url);
    }

    [Fact]
    public void DuplicateUrlsCollapseToOne()
    {
        const string html = """
            <html><body>
            <li class="b_algo"><h2><a href="https://example.com/same">一</a></h2></li>
            <li class="b_algo"><h2><a href="https://example.com/same">二</a></h2></li>
            </body></html>
            """;

        Assert.Single(SearchHtml.Parse(Bing, html, "https://www.bing.com/search?q=x"));
    }

    [Fact]
    public void ReadableDropsScriptsAndNavigationAndKeepsBody()
    {
        string filler = new('文', 260);
        string html = $$"""
            <html><head><title>页面标题 - 站点</title></head><body>
            <script>var x = 1;</script>
            <nav><a href="/">首页</a><a href="/about">关于</a></nav>
            <article><h1>正文标题</h1><p>{{filler}}</p></article>
            <footer>版权所有</footer>
            </body></html>
            """;

        WebPage page = SearchHtml.Readable(html, "https://example.com/post");

        Assert.Contains("页面标题", page.Title);
        Assert.Contains("文文文", page.Content);
        Assert.DoesNotContain("var x", page.Content);
        Assert.DoesNotContain("首页", page.Content);
        Assert.DoesNotContain("版权所有", page.Content);
    }
}
