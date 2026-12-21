using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;

namespace TY.Modules.Works;

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(WorkSourceCatalog))]
internal sealed partial class WorkSourceJson : JsonSerializerContext
{
}

public sealed record WorkSourceBook(
    string Title,
    string Author,
    string Genre,
    long Words,
    int TotalChapters,
    string Scope);

public sealed record WorkSourceChapter(int Ordinal, string Title, string Body);

public sealed class WorkSourceChapterRef
{
    public int Ordinal { get; set; }

    public string Title { get; set; } = string.Empty;

    public int Words { get; set; }
}

public sealed class WorkSourceCatalog
{
    public string Title { get; set; } = string.Empty;

    public string Author { get; set; } = string.Empty;

    public string Genre { get; set; } = string.Empty;

    public long Words { get; set; }

    public int TotalChapters { get; set; }

    public string Scope { get; set; } = string.Empty;

    public DateTimeOffset FetchedAt { get; set; }

    public List<WorkSourceChapterRef> Chapters { get; set; } = [];
}

public sealed class WorkSource
{
    public const string TempSuffix = ".tmp";

    private static readonly UTF8Encoding Encoding = new(false);

    private static readonly JsonTypeInfo<WorkSourceCatalog> CatalogTypeInfo =
        JsonTypeInfoFactory.Readable<WorkSourceCatalog>(WorkSourceJson.Default);

    private readonly WorkLayout _layout;

    private readonly IJsonStore _store;

    private readonly TimeProvider _clock;

    private readonly ILogger<WorkSource> _logger;

    public WorkSource(WorkLayout layout, IJsonStore store, TimeProvider clock, ILogger<WorkSource> logger)
    {
        _layout = layout;
        _store = store;
        _clock = clock;
        _logger = logger;
    }

    public bool Has(string workId)
    {
        return Read(workId) is not null;
    }

    public WorkSourceCatalog? Fresh(string workId, string title, TimeSpan window)
    {
        if (Read(workId) is not { } catalog || catalog.Chapters.Count == 0)
        {
            return null;
        }

        if (!string.Equals(catalog.Title, title, StringComparison.Ordinal))
        {
            return null;
        }

        return _clock.GetUtcNow() - catalog.FetchedAt <= window ? catalog : null;
    }

    public WorkSourceCatalog? Read(string workId)
    {
        return _store.Read(_layout.SourceCatalogFile(workId), CatalogTypeInfo);
    }

    public IReadOnlyList<WorkSourceChapter> Chapters(string workId)
    {
        WorkSourceCatalog? catalog = Read(workId);

        if (catalog is null)
        {
            return [];
        }

        List<WorkSourceChapter> chapters = new(catalog.Chapters.Count);

        foreach (WorkSourceChapterRef row in catalog.Chapters)
        {
            chapters.Add(new WorkSourceChapter(
                row.Ordinal,
                row.Title,
                LoadText(_layout.SourceChapterFile(workId, row.Ordinal))));
        }

        return chapters;
    }

    public bool TryStore(string workId, WorkSourceBook book, IReadOnlyList<WorkSourceChapter> chapters)
    {
        if (chapters.Count == 0)
        {
            _logger.LogWarning("没有可落盘的原文章节，这一次不写：{WorkId}", workId);

            return false;
        }

        try
        {
            Clear(workId);

            WorkSourceCatalog catalog = new()
            {
                Title = book.Title,
                Author = book.Author,
                Genre = book.Genre,
                Words = book.Words,
                TotalChapters = book.TotalChapters,
                Scope = book.Scope,
                FetchedAt = _clock.GetUtcNow()
            };

            foreach (WorkSourceChapter chapter in chapters)
            {
                WriteText(_layout.SourceChapterFile(workId, chapter.Ordinal), chapter.Body);

                catalog.Chapters.Add(new WorkSourceChapterRef
                {
                    Ordinal = chapter.Ordinal,
                    Title = chapter.Title,
                    Words = WorkManuscript.Words(chapter.Body)
                });
            }

            _store.Write(_layout.SourceCatalogFile(workId), catalog, CatalogTypeInfo);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "原文没能落盘：{WorkId}", workId);

            Clear(workId);

            return false;
        }
    }

    public void Clear(string workId)
    {
        string directory = _layout.SourceDirectory(workId);

        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(failure, "原文缓存没能清掉：{WorkId}", workId);
        }
    }

    private static string LoadText(string path)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        try
        {
            return File.ReadAllText(path, Encoding);
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    private static void WriteText(string path, string body)
    {
        string? directory = Path.GetDirectoryName(path);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporary = path + TempSuffix;

        using (FileStream stream = new(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            using StreamWriter writer = new(stream, Encoding);
            writer.Write(body);
            writer.Flush();
            stream.Flush(true);
        }

        if (File.Exists(path))
        {
            File.Delete(path);
        }

        File.Move(temporary, path);
    }
}
