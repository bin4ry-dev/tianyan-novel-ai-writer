using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Works;

internal static class WorkBookSource
{
    public const string ScopeSample = "Sample";

    public const int MaxSearchProbe = 3;

    public static bool IsUrl(string value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static async ValueTask<NovelBook?> ResolveAsync(
        INovelSource source,
        string query,
        CancellationToken token)
    {
        if (IsUrl(query))
        {
            return await source.TryResolveBookAsync(query, token);
        }

        IReadOnlyList<NovelSearchHit> hits = await source.TrySearchAsync(query, token);
        int probed = 0;

        foreach (NovelSearchHit hit in hits)
        {
            if (probed++ >= MaxSearchProbe)
            {
                break;
            }

            if (await source.TryResolveBookAsync(hit.Url, token) is { } book)
            {
                return book;
            }
        }

        return null;
    }
}
