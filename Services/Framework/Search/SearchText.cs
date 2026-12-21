using System.Globalization;
using System.Resources;
using System.Runtime.CompilerServices;

namespace TY.Services.Framework.Search;

internal static class SearchText
{
    private static readonly ResourceManager Manager = new(
        "TY.Services.Framework.Search.Resources.SearchText",
        typeof(SearchText).Assembly);

    public static string ToolSearchDescription => Read();

    public static string ToolFetchDescription => Read();

    public static string ArgumentQuery => Read();

    public static string ArgumentUrl => Read();

    public static string PreviewSearch(string query)
    {
        return string.Format(CultureInfo.CurrentUICulture, Read(), query);
    }

    public static string PreviewFetch(string url)
    {
        return string.Format(CultureInfo.CurrentUICulture, Read(), url);
    }

    public static string StatusResponseTooLarge(int limit)
    {
        return string.Format(CultureInfo.CurrentUICulture, Read(), limit);
    }

    public static string StatusAddressRejected => Read();

    public static string StatusResponseEmpty => Read();

    public static string StatusContentUnavailable => Read();

    public static string StatusSearchEmpty => Read();

    public static string StatusFetchFailed => Read();

    private static string Read([CallerMemberName] string key = "")
    {
        return Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;
    }
}
