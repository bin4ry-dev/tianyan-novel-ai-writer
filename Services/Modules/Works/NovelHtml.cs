using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using TY.Modules.Works;

namespace TY.Services.Modules.Works;

public static class NovelHtml
{
    private static readonly HtmlParser Parser = new();

    private static readonly string[] TitleSelectors =
    [
        "#info h1", ".book h1", "#bookinfo h1", ".booktitle", "h1.bookTitle", "#maininfo h1", "h1"
    ];

    private static readonly string[] BodySelectors =
    [
        "#content", "#htmlContent", "#chaptercontent", "#chapterContent", "#nr1",
        "#booktext", "#TextContent", "#readtext", ".read-content", ".readcontent",
        ".chaptercontent", ".article-content", "#BookText", ".content", "article"
    ];

    private static readonly string[] CatalogSelectors =
    [
        ".book_list ul li a", ".book_list a", "#list dd a", ".listmain dd a",
        "#chapterList a", ".chapter-list a", ".section-list li a", ".mulu a",
        "#catalog a", ".chapterlist a", "dl dd a"
    ];

    private static readonly string[] ChapterTitleSelectors =
    [
        ".bookname h1", "#nr_title", ".content h1", ".title h1", ".j_chapterName", "h1"
    ];

    private static readonly Regex LineBreak =
        new(@"<\s*br\s*/?\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ParagraphEnd =
        new(@"</\s*(p|div)\s*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    private static readonly Regex BookCatalog = new(@"/book/\d+/\d+/?$", RegexOptions.Compiled);

    public static NovelBook ParseBook(string html, string url)
    {
        using IHtmlDocument document = Parser.ParseDocument(html ?? string.Empty);

        string title = FirstText(document, TitleSelectors)
            ?? Meta(document, "og:novel:book_name")
            ?? Meta(document, "og:title")
            ?? string.Empty;

        return new NovelBook(
            Tidy(title),
            Author(document),
            Genre(document),
            Words(document),
            url,
            Chapters(document, url));
    }

    public static NovelChapter ParseChapter(string html, string url)
    {
        using IHtmlDocument document = Parser.ParseDocument(html ?? string.Empty);

        string title = FirstText(document, ChapterTitleSelectors) ?? HeadTitle(document) ?? string.Empty;
        IElement? body = BestBody(document);

        _ = url;

        return new NovelChapter(Tidy(title), body is null ? string.Empty : Scrub(Flatten(body)));
    }

    public static IReadOnlyList<NovelSearchHit> ParseSearch(string html, string url)
    {
        using IHtmlDocument document = Parser.ParseDocument(html ?? string.Empty);
        Uri? root = ToUri(url, null);

        List<NovelSearchHit> hits = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (IElement anchor in document.QuerySelectorAll("a"))
        {
            string title = Tidy(anchor.TextContent);
            string href = anchor.GetAttribute("href") ?? string.Empty;

            if (title.Length == 0 || href.Length == 0)
            {
                continue;
            }

            Uri? absolute = ToUri(href, root);

            if (absolute is null
                || (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps)
                || !BookCatalog.IsMatch(absolute.AbsolutePath))
            {
                continue;
            }

            if (seen.Add(absolute.AbsoluteUri))
            {
                hits.Add(new NovelSearchHit(title, string.Empty, absolute.AbsoluteUri));
            }
        }

        return hits;
    }

    private static string Author(IHtmlDocument document)
    {
        if (Meta(document, "og:novel:author") is { Length: > 0 } tagged)
        {
            return Tidy(tagged);
        }

        IElement? red = document.QuerySelector("#info .options .item.red")
            ?? document.QuerySelector("#info .item.red");

        if (red is not null)
        {
            return Tidy(After(red.TextContent, '：', ':'));
        }

        foreach (IElement item in document.QuerySelectorAll("#info .options .item, #info p, .book .info p"))
        {
            string text = item.TextContent.Trim();

            if (WorkParsing.AuthorLabels.Any(label => text.StartsWith(label, StringComparison.Ordinal)))
            {
                return Tidy(After(text, '：', ':'));
            }
        }

        return string.Empty;
    }

    private static string Genre(IHtmlDocument document)
    {
        if (Meta(document, "og:novel:category") is { Length: > 0 } tagged)
        {
            return Tidy(tagged);
        }

        IHtmlCollection<IElement> crumbs = document.QuerySelectorAll(
            "#main .box .title b a, .con_top a, .crumbs a, .breadcrumb a");

        for (int index = crumbs.Length - 1; index >= 0; index--)
        {
            string text = Tidy(crumbs[index].TextContent);

            if (text.Length is > 0 and <= 8 && !WorkParsing.HomeLabels.Contains(text))
            {
                return text;
            }
        }

        return string.Empty;
    }

    private static long Words(IHtmlDocument document)
    {
        foreach (IElement item in document.QuerySelectorAll("#info .options .item, #info p, .book .info"))
        {
            Match match = WorkParsing.WordMark.Match(item.TextContent);

            if (match.Success)
            {
                return ToWords(match);
            }
        }

        Match loose = WorkParsing.WordMark.Match(document.Body?.TextContent ?? string.Empty);

        return loose.Success ? ToWords(loose) : 0;
    }

    private static long ToWords(Match match)
    {
        string digits = match.Groups[1].Value.Replace(",", string.Empty).Replace(".", string.Empty);

        if (!long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value))
        {
            return 0;
        }

        return match.Groups[2].Success ? value * 10000 : value;
    }

    private static IReadOnlyList<NovelChapterLink> Chapters(IHtmlDocument document, string url)
    {
        Uri? root = ToUri(url, null);

        foreach (string selector in CatalogSelectors)
        {
            List<NovelChapterLink> picked = Gather(document.QuerySelectorAll(selector), root);

            if (picked.Count > 3)
            {
                return Ordered(picked);
            }
        }

        return Ordered(DominantPrefix(Gather(document.QuerySelectorAll("a"), root)));
    }

    private static List<NovelChapterLink> Gather(IHtmlCollection<IElement> anchors, Uri? root)
    {
        List<NovelChapterLink> links = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (IElement anchor in anchors)
        {
            string title = Tidy(anchor.TextContent);
            string href = anchor.GetAttribute("href") ?? string.Empty;

            if (title.Length == 0 || href.Length == 0)
            {
                continue;
            }

            Uri? absolute = ToUri(href, root);

            if (absolute is null
                || (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps))
            {
                continue;
            }

            if (seen.Add(absolute.AbsoluteUri))
            {
                links.Add(new NovelChapterLink(0, title, absolute.AbsoluteUri));
            }
        }

        return links;
    }

    private static List<NovelChapterLink> DominantPrefix(List<NovelChapterLink> links)
    {
        if (links.Count == 0)
        {
            return links;
        }

        Dictionary<string, int> tally = new(StringComparer.OrdinalIgnoreCase);

        foreach (NovelChapterLink link in links)
        {
            string prefix = Prefix(link.Url);
            tally[prefix] = tally.TryGetValue(prefix, out int count) ? count + 1 : 1;
        }

        string best = tally.OrderByDescending(pair => pair.Value).First().Key;

        return [.. links.Where(link => string.Equals(Prefix(link.Url), best, StringComparison.OrdinalIgnoreCase))];
    }

    private static string Prefix(string url)
    {
        int cut = url.LastIndexOf('/');

        return cut < 0 ? url : url[..(cut + 1)];
    }

    private static List<NovelChapterLink> Ordered(List<NovelChapterLink> links)
    {
        List<NovelChapterLink> ordered = new(links.Count);

        for (int index = 0; index < links.Count; index++)
        {
            ordered.Add(links[index] with { Ordinal = index + 1 });
        }

        return ordered;
    }

    private static IElement? BestBody(IHtmlDocument document)
    {
        foreach (string selector in BodySelectors)
        {
            IElement? node = document.QuerySelector(selector);

            if (node is not null && node.TextContent.Trim().Length >= 100)
            {
                return node;
            }
        }

        Dictionary<INode, (int Text, int Links)> sizes = [];
        Stack<(INode Node, bool Ready)> pending = [];
        pending.Push((document, false));

        while (pending.TryPop(out var walked))
        {
            if (!walked.Ready)
            {
                pending.Push((walked.Node, true));

                foreach (INode child in walked.Node.ChildNodes)
                {
                    pending.Push((child, false));
                }

                continue;
            }

            int text = walked.Node is IText leaf ? leaf.Data.Length : 0;
            int links = 0;

            foreach (INode child in walked.Node.ChildNodes)
            {
                var size = sizes[child];
                text += size.Text;
                links += size.Links + (child is IElement { LocalName: "a" } ? 1 : 0);
            }

            sizes[walked.Node] = (text, links);
        }

        IElement? best = null;
        int bestLength = 0;

        foreach (IElement node in document.QuerySelectorAll("div, article, section"))
        {
            var size = sizes[node];
            int text = size.Text;

            if (text <= bestLength || text < 200 || size.Links > 6)
            {
                continue;
            }

            bestLength = text;
            best = node;
        }

        return best;
    }

    private static string Flatten(IElement element)
    {
        foreach (IElement junk in element.QuerySelectorAll(
            "script, style, ins, #content_tip, #center_tip, .content_tip, .bottem, .bottom").ToArray())
        {
            junk.Remove();
        }

        if (!Simple(element) || element.QuerySelectorAll("*").Any(node => !Simple(node)))
        {
            string html = LineBreak.Replace(element.InnerHtml, "\n");
            html = ParagraphEnd.Replace(html, "\n");
            using IHtmlDocument reparsed = Parser.ParseDocument("<div>" + html + "</div>");

            return reparsed.Body?.TextContent ?? string.Empty;
        }

        StringBuilder text = new();
        Stack<(INode Node, bool Ending)> pending = [];

        for (int index = element.ChildNodes.Length - 1; index >= 0; index--)
        {
            pending.Push((element.ChildNodes[index], false));
        }

        while (pending.TryPop(out var walked))
        {
            if (walked.Ending)
            {
                text.Append('\n');
                continue;
            }

            if (walked.Node is IText leaf)
            {
                text.Append(leaf.Data);
                continue;
            }

            if (walked.Node is not IElement node)
            {
                continue;
            }

            if (node.LocalName == "br")
            {
                text.Append('\n');
            }
            else if (node.LocalName is "p" or "div")
            {
                pending.Push((node, true));
            }

            for (int index = node.ChildNodes.Length - 1; index >= 0; index--)
            {
                pending.Push((node.ChildNodes[index], false));
            }
        }

        return text.ToString();
    }

    private static bool Simple(IElement node)
    {
        return node is IHtmlElement && node.LocalName is
            "div" or "p" or "br" or "span" or "a" or "article" or "section"
            or "b" or "i" or "u" or "s" or "strong" or "em" or "small"
            or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
            or "ul" or "ol" or "li" or "dl" or "dt" or "dd"
            or "blockquote" or "code" or "font" or "img" or "hr";
    }

    private static string Scrub(string text)
    {
        string[] lines = text.Replace('\u00A0', ' ').Replace('\u3000', ' ').Split('\n');
        List<string> kept = [];

        foreach (string line in lines)
        {
            string trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                continue;
            }

            if (WorkParsing.AdMarkers.Any(marker => trimmed.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            kept.Add(trimmed);
        }

        return string.Join("\n", kept);
    }

    private static string? FirstText(IParentNode node, string[] selectors)
    {
        foreach (string selector in selectors)
        {
            IElement? found = node.QuerySelector(selector);

            if (found is not null && found.TextContent.Trim().Length > 0)
            {
                return found.TextContent;
            }
        }

        return null;
    }

    private static string? Meta(IHtmlDocument document, string property)
    {
        IElement? tag = document.QuerySelector("meta[property='" + property + "']")
            ?? document.QuerySelector("meta[name='" + property + "']");

        string? content = tag?.GetAttribute("content");

        return string.IsNullOrWhiteSpace(content) ? null : content;
    }

    private static string? HeadTitle(IHtmlDocument document)
    {
        string title = document.Title ?? string.Empty;

        if (title.Length == 0)
        {
            return null;
        }

        int cut = title.IndexOfAny(['-', '_', '|', '—']);

        return cut > 0 ? title[..cut] : title;
    }

    private static string After(string text, params char[] separators)
    {
        int cut = text.IndexOfAny(separators);

        return cut >= 0 && cut + 1 < text.Length ? text[(cut + 1)..] : text;
    }

    private static string Tidy(string text)
    {
        return Spaces.Replace(text ?? string.Empty, " ").Trim();
    }

    private static Uri? ToUri(string value, Uri? baseUri)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? absolute))
        {
            return absolute;
        }

        return baseUri is not null && Uri.TryCreate(baseUri, value, out Uri? combined) ? combined : null;
    }
}
