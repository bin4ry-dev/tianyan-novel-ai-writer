using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using SmartReader;
using TY.Framework.Common.Contracts;

namespace TY.Services.Framework.Search;

public static class SearchHtml
{
    private const int MaxHits = 10;

    private static readonly HtmlParser Parser = new();

    private static readonly string[] TrackingKeys =
        ["gclid", "fbclid", "mc_cid", "mc_eid", "spm", "msclkid", "yclid"];

    private static readonly string[] ReadableJunk =
        ["script", "style", "noscript", "nav", "header", "footer", "aside", "form", "iframe"];

    private static readonly string[] ReadableContainers =
        ["article", "main", "#content", "#article", ".article", ".post", ".content", ".read-content"];

    private static readonly Regex Spaces = new(@"[ \t\f\v\u00A0\u3000]+", RegexOptions.Compiled);

    private static readonly Regex BlankLines = new(@"\n{3,}", RegexOptions.Compiled);

    public static IReadOnlyList<WebSearchHit> Parse(SearchEngine engine, string html, string baseUrl)
    {
        using IHtmlDocument document = Parser.ParseDocument(html ?? string.Empty);
        Uri? root = ToUri(baseUrl, null);

        List<WebSearchHit> hits = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (IElement item in Select(document, engine.Result))
        {
            if (hits.Count >= MaxHits)
            {
                break;
            }

            string title = First(item, engine.Title);

            if (title.Length == 0)
            {
                continue;
            }

            string href = Href(item, engine.Link);

            if (href.Length == 0 || ToUri(href, root) is not { } absolute || Canonicalize(absolute) is not { } url)
            {
                continue;
            }

            if (seen.Add(url))
            {
                hits.Add(new WebSearchHit(title, url, First(item, engine.Snippet)));
            }
        }

        return hits;
    }

    public static WebPage Readable(string html, string url)
    {
        string source = html ?? string.Empty;

        return Smart(source, url) ?? Heuristic(source, url);
    }

    private static WebPage? Smart(string html, string url)
    {
        try
        {
            using Reader reader = new(url, html);
            Article article = reader.GetArticle();

            if (!article.IsReadable)
            {
                return null;
            }

            string text = Compact(article.TextContent ?? string.Empty);

            return text.Length == 0 ? null : new WebPage(url, Tidy(article.Title ?? string.Empty), text);
        }
        catch (Exception failure) when (failure is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static WebPage Heuristic(string html, string url)
    {
        using IHtmlDocument document = Parser.ParseDocument(html);

        foreach (IElement junk in document.QuerySelectorAll(string.Join(",", ReadableJunk)).ToArray())
        {
            junk.Remove();
        }

        IElement body = Container(document);
        string title = Tidy(document.QuerySelector("h1")?.TextContent ?? string.Empty);

        if (title.Length == 0)
        {
            title = HeadTitle(document);
        }

        return new WebPage(url, title, Flatten(body));
    }

    private static string Compact(string text)
    {
        string collapsed = Spaces.Replace(text, " ");

        collapsed = string.Join("\n", collapsed.Split('\n').Select(line => line.Trim()));

        return BlankLines.Replace(collapsed, "\n\n").Trim();
    }

    private static IEnumerable<IElement> Select(IParentNode node, string selector)
    {
        try
        {
            return node.QuerySelectorAll(selector);
        }
        catch (DomException)
        {
            return [];
        }
    }

    private static string First(IElement item, string selector)
    {
        foreach (IElement found in Select(item, selector))
        {
            string text = Tidy(found.TextContent);

            if (text.Length > 0)
            {
                return text;
            }
        }

        return string.Empty;
    }

    private static string Href(IElement item, string selector)
    {
        foreach (IElement found in Select(item, selector))
        {
            string? href = found.GetAttribute("href");

            if (!string.IsNullOrWhiteSpace(href))
            {
                return href;
            }
        }

        return item.GetAttribute("href") ?? string.Empty;
    }

    private static IElement Container(IHtmlDocument document)
    {
        foreach (string selector in ReadableContainers)
        {
            IElement? node = document.QuerySelector(selector);

            if (node is not null && Effective(node) >= 200)
            {
                return node;
            }
        }

        Dictionary<INode, (int Text, int Links)> lengths = new();
        Measure(document.DocumentElement, lengths);
        IElement? best = null;
        int bestScore = 0;

        foreach (IElement node in document.QuerySelectorAll("div, section, article, main, td"))
        {
            int score = Effective(node, lengths);

            if (score > bestScore)
            {
                bestScore = score;
                best = node;
            }
        }

        return bestScore >= 200 && best is not null ? best : document.Body ?? document.DocumentElement;
    }

    private static int Effective(IElement node)
    {
        int total = node.TextContent.Length;

        if (total < 200)
        {
            return 0;
        }

        int linked = node.QuerySelectorAll("a").Sum(anchor => anchor.TextContent.Length);

        return linked * 2 >= total ? 0 : total - linked;
    }

    private static void Measure(INode root, Dictionary<INode, (int Text, int Links)> lengths)
    {
        Stack<(INode Node, bool Closing)> pending = new();
        pending.Push((root, false));

        while (pending.TryPop(out var visit))
        {
            if (!visit.Closing)
            {
                pending.Push((visit.Node, true));

                foreach (INode child in visit.Node.ChildNodes)
                {
                    pending.Push((child, false));
                }

                continue;
            }

            int text = visit.Node.NodeType is NodeType.Text or NodeType.CharacterData ? visit.Node.TextContent.Length : 0;
            int links = 0;

            foreach (INode child in visit.Node.ChildNodes)
            {
                (int childText, int childLinks) = lengths[child];
                text += childText;
                links += childLinks;

                if (child is IElement { LocalName: "a" })
                {
                    links += childText;
                }
            }

            lengths[visit.Node] = (text, links);
        }
    }

    private static int Effective(IElement node, Dictionary<INode, (int Text, int Links)> lengths)
    {
        (int total, int linked) = lengths[node];

        return total < 200 || linked * 2 >= total ? 0 : total - linked;
    }

    private static string Flatten(IElement element)
    {
        StringBuilder body = new();

        foreach (INode node in element.ChildNodes)
        {
            Walk(node, body);
        }

        string text = Spaces.Replace(body.ToString(), " ");

        text = string.Join(
            "\n",
            text.Split('\n').Select(line => line.Trim()));

        return BlankLines.Replace(text, "\n\n").Trim();
    }

    private static void Walk(INode node, StringBuilder body)
    {
        if (node.NodeType == NodeType.Text)
        {
            body.Append(node.TextContent);

            return;
        }

        if (node is not IElement element)
        {
            return;
        }

        bool block = Block(element.LocalName);

        if (block && body.Length > 0 && body[^1] != '\n')
        {
            body.Append('\n');
        }

        if (string.Equals(element.LocalName, "br", StringComparison.OrdinalIgnoreCase))
        {
            body.Append('\n');
        }

        foreach (INode child in element.ChildNodes)
        {
            Walk(child, body);
        }

        if (block)
        {
            body.Append('\n');
        }
    }

    private static bool Block(string name)
    {
        return name is "p" or "div" or "section" or "article" or "li" or "tr"
            or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "blockquote" or "pre";
    }

    private static string? Canonicalize(Uri url)
    {
        if (Unwrap(url) is { } target)
        {
            url = target;
        }

        if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        UriBuilder builder = new(url) { Fragment = string.Empty };

        List<string> kept = [];

        foreach (string pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string key = pair.Split('=', 2)[0];

            if (!key.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)
                && !TrackingKeys.Contains(key, StringComparer.OrdinalIgnoreCase))
            {
                kept.Add(pair);
            }
        }

        builder.Query = string.Join("&", kept);

        return builder.Uri.ToString().TrimEnd('/');
    }

    private static Uri? Unwrap(Uri url)
    {
        string host = url.Host;
        string? wrapped = null;

        if (host.Contains("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
        {
            wrapped = Query(url, "uddg");
        }
        else if (host.Contains("google.", StringComparison.OrdinalIgnoreCase) && url.AbsolutePath == "/url")
        {
            wrapped = Query(url, "q") ?? Query(url, "url");
        }
        else if (host.Contains("bing.com", StringComparison.OrdinalIgnoreCase) && url.AbsolutePath == "/ck/a")
        {
            wrapped = Query(url, "u") is { } packed && packed.StartsWith("a1", StringComparison.Ordinal)
                ? FromBase64Url(packed[2..])
                : null;
        }

        return wrapped is not null && Uri.TryCreate(wrapped, UriKind.Absolute, out Uri? target) ? target : null;
    }

    private static string? FromBase64Url(string value)
    {
        string padded = value.Replace('-', '+').Replace('_', '/');

        padded += (padded.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => string.Empty
        };

        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(padded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string? Query(Uri url, string key)
    {
        foreach (string pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);

            if (parts.Length == 2 && string.Equals(parts[0], key, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(parts[1]);
            }
        }

        return null;
    }

    private static string HeadTitle(IHtmlDocument document)
    {
        string title = document.Title ?? string.Empty;
        int cut = title.IndexOfAny(['-', '_', '|', '\u2014']);

        return Tidy(cut > 0 ? title[..cut] : title);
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

        if (baseUri is not null && Uri.TryCreate(baseUri, value, out Uri? combined))
        {
            return combined;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out Uri? absolute) ? absolute : null;
    }
}
