namespace TY.Services.Framework.Search;

public sealed record SearchEngine(
    string Id,
    string UrlTemplate,
    string Result,
    string Title,
    string Link,
    string Snippet);

internal static class SearchEngines
{
    public static IReadOnlyList<SearchEngine> All { get; } =
    [
        new SearchEngine(
            "bing",
            "https://www.bing.com/search?q={query}&count=10&setlang=zh-hans",
            "li.b_algo",
            "h2",
            "h2 a",
            ".b_caption p"),
        new SearchEngine(
            "duckduckgo",
            "https://html.duckduckgo.com/html/?q={query}",
            ".result",
            ".result__a",
            ".result__a",
            ".result__snippet"),
        new SearchEngine(
            "baidu",
            "https://www.baidu.com/s?wd={query}",
            "div.result, div.c-container",
            "h3",
            "h3 a",
            ".c-abstract, .content-right_8Zs40"),
        new SearchEngine(
            "sogou",
            "https://www.sogou.com/web?query={query}",
            ".vrwrap, .rb",
            "h3",
            "h3 a",
            ".str_info, .fz-mid"),
        new SearchEngine(
            "so360",
            "https://www.so.com/s?q={query}",
            ".res-list",
            "h3",
            "h3 a",
            ".res-desc"),
        new SearchEngine(
            "google",
            "https://www.google.com/search?q={query}&num=10",
            "div.MjjYud",
            "h3",
            "a",
            "div.VwiC3b"),
        new SearchEngine(
            "brave",
            "https://search.brave.com/search?q={query}&source=web",
            ".snippet",
            ".title",
            "a",
            ".snippet-description"),
        new SearchEngine(
            "startpage",
            "https://www.startpage.com/sp/search?query={query}",
            ".w-gl__result",
            ".w-gl__result-title",
            "a.w-gl__result-title",
            ".w-gl__description"),
        new SearchEngine(
            "mojeek",
            "https://www.mojeek.com/search?q={query}",
            "ul.results-standard > li",
            "h2",
            "h2 a",
            ".s"),
        new SearchEngine(
            "yahoo",
            "https://search.yahoo.com/search?p={query}",
            "div.dd.algo",
            "h3.title",
            "h3.title a",
            ".compText"),
        new SearchEngine(
            "ecosia",
            "https://www.ecosia.org/search?q={query}",
            "article",
            "h2",
            "a",
            "p")
    ];
}
