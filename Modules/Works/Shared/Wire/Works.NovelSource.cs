using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Modules.Works;

public sealed record NovelChapterLink(int Ordinal, string Title, string Url);

public sealed record NovelBook(
    string Title,
    string Author,
    string Genre,
    long Words,
    string Url,
    IReadOnlyList<NovelChapterLink> Chapters);

public sealed record NovelChapter(string Title, string Body);

public sealed record NovelSearchHit(string Title, string Author, string Url);

public interface INovelSource
{
    ValueTask<IReadOnlyList<NovelSearchHit>> TrySearchAsync(string keyword, CancellationToken token);

    ValueTask<NovelBook?> TryResolveBookAsync(string url, CancellationToken token);

    ValueTask<NovelChapter?> TryFetchChapterAsync(string url, CancellationToken token);
}
