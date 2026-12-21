using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Works;
using Xunit;

namespace TY.Tests.Services.Modules.Works;

public class NovelHtmlTests
{
    private const string ShuqutaBaseUrl = "http://www.shuquta.com/book/402/402776/";

    private const string ShuqutaCatalog = """
        <html><head>
        <meta property="og:title" content="神秘复苏" />
        </head><body>
        <div id="main"><div class="box"><div class="title"><b>
          <a href="/">首页</a><a href="/sort/402/">武侠修真</a></b></div></div></div>
        <div id="info">
          <h1>神秘复苏</h1>
          <div class="options">
            <span class="item red">作者：季越人</span>
            <span class="item">共31887342字</span>
          </div>
        </div>
        <div class="book_list"><ul>
          <li><a href="101807361.html">第一章 苏醒</a></li>
          <li><a href="101807362.html">第二章 白纸人</a></li>
          <li><a href="101807363.html">请假一天</a></li>
          <li><a href="101807364.html">第四章 复苏物</a></li>
          <li><a href="101807365.html">第五章 净化</a></li>
        </ul></div>
        </body></html>
        """;

    private const string ShuqutaChapter = """
        <html><head><title>第一章 苏醒 - 神秘复苏 - 说说520</title></head><body>
        <div class="content"><h1>第一章 苏醒</h1></div>
        <div id="htmlContent">
        &nbsp;&nbsp;夜色像潮水一样漫过整座城市，路灯在雨雾里晕开一圈圈昏黄的光，他睁开眼睛的那一刻，听见自己心跳的声音。<br/>
        他记不起自己是谁，只记得一个模糊的名字，和一段被反复念诵的口诀，像刻在骨头上一样清晰。<br>
        <div id="content_tip">本站广告位招租，联系QQ</div>
        最新网址：www.shuquta.com<br/>
        </div>
        </body></html>
        """;

    private const string GenericCatalog = """
        <html><head>
        <meta property="og:novel:book_name" content="剑来" />
        <meta property="og:novel:author" content="烽火戏诸侯" />
        <meta property="og:novel:category" content="玄幻" />
        </head><body>
        <div id="info"><h1></h1></div>
        <div id="list"><dl>
          <dd><a href="/book/1/1.html">第一章 惊蛰</a></dd>
          <dd><a href="/book/1/2.html">第二章 立夏</a></dd>
          <dd><a href="/book/1/3.html">第三章 谷雨</a></dd>
          <dd><a href="/book/1/4.html">第四章 小满</a></dd>
        </dl></div>
        </body></html>
        """;

    private const string ArticleChapter = """
        <html><head><title>第五章 论道_剑来_顶点小说</title></head><body>
        <article>
        <p>论道台上剑气纵横，少年负手而立，衣袂在罡风里猎猎作响，他抬眼看向那座横亘天际的白玉高台，心里默念着师父临行前反复叮嘱的那句话，眼神一点点沉静下来。</p>
        <p>他一步踏出，脚下的青石应声碎裂，整座论道台在这一刻陷入死一般的寂静，所有人都屏住了呼吸，连远处观礼的老修士都不自觉地站直了身子，目光牢牢锁在他身上。</p>
        </article>
        </body></html>
        """;

    private const string ShuqutaSearch = """
        <html><body>
        <table class="grid">
          <tr><th>文章名称</th><th>最新章节</th><th>作者</th></tr>
          <tr>
            <td><a href="/book/402/402776/">玄鉴仙族</a></td>
            <td><a href="/book/402/402776/109447988.html">最新章节</a></td>
            <td>季越人</td>
          </tr>
          <tr>
            <td><a href="/book/7/7719/">鉴玄录</a></td>
            <td><a href="/book/7/7719/36082574.html">新书发表</a></td>
            <td>重虞</td>
          </tr>
        </table>
        </body></html>
        """;

    private static readonly Func<IElement, string> Flatten = (Func<IElement, string>)typeof(NovelHtml)
        .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
        .Single(method => method.ReturnType == typeof(string)
            && method.GetParameters() is [{ ParameterType: var type }]
            && type == typeof(IElement))
        .CreateDelegate(typeof(Func<IElement, string>));

    private static readonly Func<IHtmlDocument, IElement?> Select = (Func<IHtmlDocument, IElement?>)typeof(NovelHtml)
        .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
        .Single(method => method.ReturnType == typeof(IElement)
            && method.GetParameters() is [{ ParameterType: var type }]
            && type == typeof(IHtmlDocument))
        .CreateDelegate(typeof(Func<IHtmlDocument, IElement?>));

    [Theory]
    [InlineData("正文&amp;符号&lt;br&gt;<br>第二行<p>段落<span>行内</span></p><div>末行</div>")]
    [InlineData("<!-- <br>注释</p> -->第一行<div><p>嵌套</p>第二行</div><script>广告</script><style>样式</style>")]
    [InlineData("<textarea>\n&lt;br&gt;原文</textarea><pre>\n预格式</pre><p>末行</p>")]
    [InlineData("<svg><text>图内文本</text></svg><math><mi>甲</mi></math><p>末行</p>")]
    [InlineData("<template><div>模板</div></template>正文<table><tr><td>表格</td></tr></table>")]
    [InlineData("<div id='content_tip'>广告</div><ins>广告</ins><span title='<br>'>正文</span>&#x1F600;\r\n末行")]
    public void FlatteningMatchesTheOriginalSerializationAndReparseExactly(string body)
    {
        HtmlParser parser = new();
        using IHtmlDocument before = parser.ParseDocument("<div id='content'>" + body + "</div>");
        using IHtmlDocument after = parser.ParseDocument("<div id='content'>" + body + "</div>");
        Assert.Equal(OriginalFlatten(before.QuerySelector("#content")!), Flatten(after.QuerySelector("#content")!));
    }

    [Theory]
    [InlineData("<pre id='content'>\n保留预格式</pre>")]
    [InlineData("<textarea id='content'>\n&lt;br&gt;原始文本</textarea>")]
    [InlineData("<div id='content'><xmp>原文<br>不换行</xmp><p>末尾</p></div>")]
    [InlineData("<div id='content'><select><option>甲</option><option>乙</option></select><p>末尾</p></div>")]
    [InlineData("<div id='content'><nobr>甲<nobr>乙</nobr>丙</nobr><p>末尾</p></div>")]
    public void UnprovenElementsKeepTheOriginalReparseBehavior(string html)
    {
        HtmlParser parser = new();
        using IHtmlDocument before = parser.ParseDocument(html);
        using IHtmlDocument after = parser.ParseDocument(html);
        Assert.Equal(OriginalFlatten(before.QuerySelector("#content")!), Flatten(after.QuerySelector("#content")!));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(40)]
    [InlineData(160)]
    public void FallbackSelectionRetainsTheOriginalLengthLinksAndTieOrder(int depth)
    {
        using IHtmlDocument document = new HtmlParser().ParseDocument(Nested(depth));
        IElement? expected = null;
        int length = 0;

        foreach (IElement node in document.QuerySelectorAll("div, article, section"))
        {
            int text = node.TextContent.Length;

            if (text <= length || text < 200 || node.QuerySelectorAll("a").Length > 6)
            {
                continue;
            }

            expected = node;
            length = text;
        }

        Assert.Same(expected, Select(document));
    }

    [Fact(Explicit = true)]
    public void ReportChapterExtractionWithoutNetwork()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("小说正文提取");
        string nested = Nested(160);
        string preferred = "<h1>章节</h1><div id='content'>" + string.Concat(Enumerable.Repeat("<p>" + new string('文', 200) + "<br>下一行&amp;符号</p>", 300)) + "</div>";

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            report.Output("嵌套全文", report.Measure("B17 嵌套兜底提取", () => NovelHtml.ParseChapter(nested, ShuqutaBaseUrl)).Body);
            report.Output("选定全文", report.Measure("B17 指定节点提取", () => NovelHtml.ParseChapter(preferred, ShuqutaBaseUrl)).Body);
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static string Nested(int depth)
    {
        return "<h1>章节</h1><div>" + string.Concat(Enumerable.Repeat("<a>导航</a>", 7)) + "</div>"
            + string.Concat(Enumerable.Repeat("<section>", depth))
            + "<div>" + new string('文', 10000) + "<!--注释--><a>正文链接</a><p>末行</p></div>"
            + string.Concat(Enumerable.Repeat("</section>", depth));
    }

    private static string OriginalFlatten(IElement element)
    {
        foreach (IElement junk in element.QuerySelectorAll("script, style, ins, #content_tip, #center_tip, .content_tip, .bottem, .bottom").ToArray())
        {
            junk.Remove();
        }

        string html = Regex.Replace(element.InnerHtml, @"<\s*br\s*/?\s*>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"</\s*(p|div)\s*>", "\n", RegexOptions.IgnoreCase);
        using IHtmlDocument document = new HtmlParser().ParseDocument("<div>" + html + "</div>");

        return document.Body?.TextContent ?? string.Empty;
    }

    [Fact]
    public void ShuqutaCatalogYieldsMetadataAndOrderedChapters()
    {
        NovelBook book = NovelHtml.ParseBook(ShuqutaCatalog, ShuqutaBaseUrl);

        Assert.Equal("神秘复苏", book.Title);
        Assert.Equal("季越人", book.Author);
        Assert.Equal("武侠修真", book.Genre);
        Assert.Equal(31887342L, book.Words);
        Assert.Equal(5, book.Chapters.Count);
        Assert.Equal([1, 2, 3, 4, 5], book.Chapters.Select(chapter => chapter.Ordinal));
        Assert.Equal("第一章 苏醒", book.Chapters[0].Title);
        Assert.Equal("http://www.shuquta.com/book/402/402776/101807361.html", book.Chapters[0].Url);
        Assert.All(
            book.Chapters,
            chapter => Assert.StartsWith("http://www.shuquta.com/book/402/402776/", chapter.Url));
    }

    [Fact]
    public void ShuqutaChapterKeepsProseAndDropsAds()
    {
        NovelChapter chapter = NovelHtml.ParseChapter(ShuqutaChapter, ShuqutaBaseUrl + "101807361.html");

        Assert.Equal("第一章 苏醒", chapter.Title);
        Assert.Contains("听见自己心跳的声音", chapter.Body);
        Assert.Contains("像刻在骨头上一样清晰", chapter.Body);
        Assert.DoesNotContain("shuquta.com", chapter.Body);
        Assert.DoesNotContain("最新网址", chapter.Body);
        Assert.DoesNotContain("广告位", chapter.Body);
        Assert.DoesNotContain('\u00A0', chapter.Body);
        Assert.Equal(2, chapter.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void GenericCatalogParsesThroughMetaAndListSelector()
    {
        NovelBook book = NovelHtml.ParseBook(GenericCatalog, "http://ex.com/book/1/");

        Assert.Equal("剑来", book.Title);
        Assert.Equal("烽火戏诸侯", book.Author);
        Assert.Equal("玄幻", book.Genre);
        Assert.Equal(4, book.Chapters.Count);
        Assert.Equal("第一章 惊蛰", book.Chapters[0].Title);
        Assert.All(book.Chapters, chapter => Assert.StartsWith("http://ex.com/book/1/", chapter.Url));
    }

    [Fact]
    public void ArticleChapterFallsBackToArticleBody()
    {
        NovelChapter chapter = NovelHtml.ParseChapter(ArticleChapter, "http://ex.com/book/1/5.html");

        Assert.Equal("第五章 论道", chapter.Title);
        Assert.Contains("剑气纵横", chapter.Body);
        Assert.Contains("青石应声碎裂", chapter.Body);
        Assert.Equal(2, chapter.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void SearchYieldsCatalogHitsAndSkipsChapterLinks()
    {
        IReadOnlyList<NovelSearchHit> hits = NovelHtml.ParseSearch(
            ShuqutaSearch,
            "http://www.shuquta.com/modules/article/search.php?searchkey=%E7%8E%84%E9%89%B4");

        Assert.Equal(2, hits.Count);
        Assert.Equal("玄鉴仙族", hits[0].Title);
        Assert.Equal("http://www.shuquta.com/book/402/402776/", hits[0].Url);
        Assert.Equal("http://www.shuquta.com/book/7/7719/", hits[1].Url);
        Assert.All(hits, hit => Assert.DoesNotContain(".html", hit.Url));
    }
}
