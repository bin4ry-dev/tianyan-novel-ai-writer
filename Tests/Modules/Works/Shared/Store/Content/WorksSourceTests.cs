using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSourceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static WorkSourceBook Book(string title = "神秘复苏")
    {
        return new WorkSourceBook(title, "季越人", "都市异闻", 31887342, 3200, "样本");
    }

    private static IReadOnlyList<WorkSourceChapter> Chapters()
    {
        return
        [
            new WorkSourceChapter(1, "第一章 苏醒", "开篇正文一。"),
            new WorkSourceChapter(2, "第二章 白纸人", "第二章正文。"),
            new WorkSourceChapter(3, "第三章 复苏", "第三章正文。")
        ];
    }

    [Fact]
    public async Task StoredSourceReadsBackWithMetadataAndBodies()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));
        Assert.True(fixture.Source.Has(work.Id));

        WorkSourceCatalog? catalog = fixture.Source.Read(work.Id);

        Assert.NotNull(catalog);
        Assert.Equal("神秘复苏", catalog.Title);
        Assert.Equal("季越人", catalog.Author);
        Assert.Equal("样本", catalog.Scope);
        Assert.Equal(3, catalog.Chapters.Count);

        IReadOnlyList<WorkSourceChapter> read = fixture.Source.Chapters(work.Id);

        Assert.Equal(["第一章 苏醒", "第二章 白纸人", "第三章 复苏"], read.Select(chapter => chapter.Title));
        Assert.Equal("开篇正文一。", read[0].Body);
    }

    [Fact]
    public async Task RestoringOverwritesTheEarlierPull()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        Assert.True(fixture.Source.TryStore(
            work.Id,
            Book("重生之门"),
            [new WorkSourceChapter(1, "第一章 新的开始", "新的正文。")]));

        WorkSourceCatalog? catalog = fixture.Source.Read(work.Id);

        Assert.NotNull(catalog);
        Assert.Equal("重生之门", catalog.Title);
        Assert.Single(catalog.Chapters);
        Assert.Single(fixture.Source.Chapters(work.Id));
    }

    [Fact]
    public async Task TheSourceLandsUnderTheWorksCacheDirectory()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        string directory = fixture.Layout.SourceDirectory(work.Id);

        Assert.StartsWith(fixture.Layout.CacheRoot, directory, StringComparison.Ordinal);
        Assert.Contains(
            CacheCleaner.ZoneFolderName,
            directory.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Assert.True(File.Exists(fixture.Layout.SourceCatalogFile(work.Id)));
        Assert.True(File.Exists(fixture.Layout.SourceChapterFile(work.Id, 1)));
    }

    [Fact]
    public async Task ClearingRemovesEverythingForThatBook()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));

        fixture.Source.Clear(work.Id);

        Assert.False(fixture.Source.Has(work.Id));
        Assert.False(Directory.Exists(fixture.Layout.SourceDirectory(work.Id)));
        Assert.Empty(fixture.Source.Chapters(work.Id));
    }

    [Fact]
    public async Task TheCacheCleanerSweepsTheStoredSource()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        Assert.True(fixture.Source.TryStore(work.Id, Book(), Chapters()));
        Assert.True(fixture.Source.Has(work.Id));

        CacheCleaner cleaner = new(fixture.Paths, new RecordingLogger<CacheCleaner>());

        await cleaner.CleanAsync(token: Token);

        Assert.False(fixture.Source.Has(work.Id));
        Assert.False(File.Exists(fixture.Layout.SourceChapterFile(work.Id, 1)));
        Assert.True(File.Exists(fixture.Layout.WorkFile(work.Id)));
    }
}
