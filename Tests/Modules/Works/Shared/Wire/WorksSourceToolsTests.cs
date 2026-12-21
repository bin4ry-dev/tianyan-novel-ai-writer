using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksSourceToolsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class FakeNovelSource : INovelSource
    {
        public NovelBook? Book { get; set; }

        public Func<string, NovelChapter?> OnChapter { get; set; } = _ => null;

        public List<NovelSearchHit> Hits { get; } = [];

        public List<string> Fetched { get; } = [];

        public List<string> Searched { get; } = [];

        public List<string> Resolved { get; } = [];

        public ValueTask<IReadOnlyList<NovelSearchHit>> TrySearchAsync(string keyword, CancellationToken token)
        {
            Searched.Add(keyword);

            return ValueTask.FromResult<IReadOnlyList<NovelSearchHit>>(Hits);
        }

        public ValueTask<NovelBook?> TryResolveBookAsync(string url, CancellationToken token)
        {
            Resolved.Add(url);

            return ValueTask.FromResult(Book);
        }

        public ValueTask<NovelChapter?> TryFetchChapterAsync(string url, CancellationToken token)
        {
            Fetched.Add(url);

            return ValueTask.FromResult(OnChapter(url));
        }
    }

    private static NovelBook Book(int chapters)
    {
        List<NovelChapterLink> links = new(chapters);

        for (int index = 1; index <= chapters; index++)
        {
            links.Add(new NovelChapterLink(index, $"第{index}章 标题{index}", $"http://x/{index}.html"));
        }

        return new NovelBook("神秘复苏", "季越人", "都市异闻", 31887342, "http://x/", links);
    }

    private static JsonElement Args(string query)
    {
        using JsonDocument document = JsonDocument.Parse("{\"query\":\"" + query + "\"}");

        return document.RootElement.Clone();
    }

    [Fact]
    public async Task LocateReportsTheBookAndStoresNothing()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new() { Book = Book(40) };
        WorkLocateTool locate = new(source, new RecordingLogger<WorkLocateTool>());

        Assert.True(locate.IsReadOnly);
        Assert.Equal(WorkLocateTool.ToolName, locate.Name);

        string result = await locate.InvokeAsync(work.Id, Args("http://x/"), Token);

        Assert.Contains("神秘复苏", result);
        Assert.Contains("季越人", result);
        Assert.False(fixture.Source.Has(work.Id));
        Assert.Empty(source.Fetched);
        Assert.Empty(source.Searched);
        Assert.Equal("http://x/", Assert.Single(source.Resolved));
    }

    [Fact]
    public async Task LocateByTitleSearchesTheDefaultSourceThenResolvesTheTopHit()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new() { Book = Book(40) };
        source.Hits.Add(new NovelSearchHit("神秘复苏", "季越人", "http://x/book/1/1/"));

        WorkLocateTool locate = new(source, new RecordingLogger<WorkLocateTool>());

        string result = await locate.InvokeAsync(work.Id, Args("神秘复苏"), Token);

        Assert.Contains("神秘复苏", result);
        Assert.Equal("神秘复苏", Assert.Single(source.Searched));
        Assert.Equal("http://x/book/1/1/", Assert.Single(source.Resolved));
    }

    [Fact]
    public async Task LocateByTitleWithNoSearchHitsFails()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new() { Book = Book(40) };

        WorkLocateTool locate = new(source, new RecordingLogger<WorkLocateTool>());

        GenerationDiagnostic result = Assert.IsType<GenerationDiagnostic>(await locate.InvokeAsync(
            new AgentToolCall(work.Id, Args("查无此书")),
            Token));

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WorksText.StatusSourceLocateFailed, result.Detail);
        Assert.Equal("查无此书", Assert.Single(source.Searched));
        Assert.Empty(source.Resolved);
    }

    [Fact]
    public async Task LocateWithoutABookSaysSo()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkLocateTool locate = new(new FakeNovelSource(), new RecordingLogger<WorkLocateTool>());

        GenerationDiagnostic result = Assert.IsType<GenerationDiagnostic>(await locate.InvokeAsync(
            new AgentToolCall(work.Id, Args("http://x/")),
            Token));

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WorksText.StatusSourceLocateFailed, result.Detail);
    }

    [Fact]
    public async Task FetchStoresTheSampledChapters()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new()
        {
            Book = Book(40),
            OnChapter = url => new NovelChapter("章标题", "正文-" + url)
        };
        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        Assert.False(fetch.IsReadOnly);

        string result = await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        Assert.Contains("神秘复苏", result);
        Assert.True(fixture.Source.Has(work.Id));
        Assert.Equal(12, fixture.Source.Chapters(work.Id).Count);
    }

    [Fact]
    public async Task FetchByTitleSearchesThenStores()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new()
        {
            Book = Book(40),
            OnChapter = url => new NovelChapter("章标题", "正文-" + url)
        };
        source.Hits.Add(new NovelSearchHit("神秘复苏", "季越人", "http://x/book/1/1/"));

        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        string result = await fetch.InvokeAsync(work.Id, Args("神秘复苏"), Token);

        Assert.Contains("神秘复苏", result);
        Assert.Equal("神秘复苏", Assert.Single(source.Searched));
        Assert.True(fixture.Source.Has(work.Id));
        Assert.Equal(12, fixture.Source.Chapters(work.Id).Count);
    }

    [Fact]
    public async Task FetchTruncatesLongChaptersToTheCap()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        string huge = new('文', WorkFetchTool.PerChapterCap + 500);
        FakeNovelSource source = new()
        {
            Book = Book(40),
            OnChapter = _ => new NovelChapter("标题", huge)
        };
        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        IReadOnlyList<WorkSourceChapter> stored = fixture.Source.Chapters(work.Id);

        Assert.NotEmpty(stored);
        Assert.All(stored, chapter => Assert.Equal(WorkFetchTool.PerChapterCap, chapter.Body.Length));
    }

    [Fact]
    public async Task FetchingTheSameBookAgainRightAwayReusesTheStoredTextInsteadOfRefetching()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new()
        {
            Book = Book(40),
            OnChapter = url => new NovelChapter("章标题", "正文-" + url)
        };
        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        int fetchedOnce = source.Fetched.Count;

        Assert.Equal(12, fetchedOnce);

        string again = await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        Assert.Equal(WorksText.StatusSourceReused("神秘复苏", 12), again);
        Assert.Equal(fetchedOnce, source.Fetched.Count);
        Assert.Equal(12, fixture.Source.Chapters(work.Id).Count);
    }

    [Fact]
    public async Task FetchingTheSameBookAfterTheReuseWindowFetchesItAgain()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new()
        {
            Book = Book(40),
            OnChapter = url => new NovelChapter("章标题", "正文-" + url)
        };
        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        int fetchedOnce = source.Fetched.Count;

        fixture.Clock.Advance(TimeSpan.FromMinutes(WorkFetchTool.ReuseWindowMinutes + 1));

        string again = await fetch.InvokeAsync(work.Id, Args("http://x/"), Token);

        Assert.Contains("神秘复苏", again);
        Assert.Equal(fetchedOnce * 2, source.Fetched.Count);
    }

    [Fact]
    public async Task FetchWithoutABookFails()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        WorkFetchTool fetch = new(new FakeNovelSource(), fixture.Source, new RecordingLogger<WorkFetchTool>());

        GenerationDiagnostic result = Assert.IsType<GenerationDiagnostic>(await fetch.InvokeAsync(
            new AgentToolCall(work.Id, Args("http://x/")),
            Token));

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WorksText.StatusSourceLocateFailed, result.Detail);
        Assert.False(fixture.Source.Has(work.Id));
    }

    [Fact]
    public async Task FetchWithNoReachableChaptersFails()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);

        FakeNovelSource source = new() { Book = Book(40), OnChapter = _ => null };
        WorkFetchTool fetch = new(source, fixture.Source, new RecordingLogger<WorkFetchTool>());

        GenerationDiagnostic result = Assert.IsType<GenerationDiagnostic>(await fetch.InvokeAsync(
            new AgentToolCall(work.Id, Args("http://x/")),
            Token));

        Assert.Equal(GenerationCause.NoResult, result.Cause);
        Assert.Equal(WorksText.StatusSourceFetchFailed, result.Detail);
        Assert.False(fixture.Source.Has(work.Id));
    }
}
