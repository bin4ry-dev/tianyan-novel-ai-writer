using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRetrievalTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly WorkRecallQuota Wanted = new(1, 1, 1, 2);

    [Fact]
    public async Task WithEveryQuotaAtZeroNothingIsRetrievedAndNothingIsRead()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.False(WorkRecallQuota.Table.Idle);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Quota = new WorkRecallQuota(0, 0, 0, 0)
            },
            Token);

        Assert.Empty(reaped.Recall);
        Assert.Empty(reaped.Sightings);
        Assert.Equal(0, fixture.Embeddings.Calls);
    }

    [Fact]
    public async Task TheChapterThatDeclaredTheSameEntityComesBackWithAProseExcerpt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Quota = Wanted with { General = 0, Sightings = 0 }
            },
            Token);

        string line = Assert.Single(reaped.Recall);

        Assert.StartsWith(book.Chapters[0], line, StringComparison.Ordinal);
        Assert.Contains("剑光过后", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheChapterBeingWrittenAndTheOneBeforeItAreNeverRecalled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.Chapters[2], book.CharacterId);
        Declare(fixture, book, book.Chapters[3], book.CharacterId);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Quota = new WorkRecallQuota(0, 4, 0, 0)
            },
            Token);

        Assert.NotEmpty(reaped.Recall);
        Assert.DoesNotContain(reaped.Recall, line => line.StartsWith(book.Chapters[3], StringComparison.Ordinal));
        Assert.DoesNotContain(reaped.Recall, line => line.StartsWith(book.Chapters[2], StringComparison.Ordinal));
    }

    [Fact]
    public async Task RewritingAnEarlierChapterNeverRecallsWhatTheLaterOnesSaid()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.Chapters[3], book.CharacterId);

        WorkIndexEntry stranger = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            stranger.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "苏晚",
            null,
            Token);

        Declare(fixture, book, book.Chapters[3], stranger.Id);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[2],
                Characters = [book.CharacterId, stranger.Id],
                Quota = new WorkRecallQuota(0, 4, 0, 3)
            },
            Token);

        Assert.Contains(reaped.Recall, line => line.StartsWith(book.Chapters[0], StringComparison.Ordinal));
        Assert.DoesNotContain(reaped.Recall, line => line.StartsWith(book.Chapters[3], StringComparison.Ordinal));
        Assert.DoesNotContain(reaped.Sightings, line => line.Contains(book.Chapters[3], StringComparison.Ordinal));
        Assert.DoesNotContain(reaped.Sightings, line => line.StartsWith("苏晚", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EachBandSpendsItsOwnQuotaSoTheForeshadowingSeatIsNotEatenByCharacters()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.Chapters[1], book.CharacterId);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Foreshadowings = [book.PlotId],
                Quota = new WorkRecallQuota(1, 1, 0, 0)
            },
            Token);

        Assert.Equal(2, reaped.Recall.Count);
        Assert.Contains(reaped.Recall, line => line.StartsWith(book.Chapters[0], StringComparison.Ordinal));
        Assert.Contains(reaped.Recall, line => line.StartsWith(book.Chapters[1], StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheFirstSightingPointsAtTheChapterTheEntityShowedUpInFirst()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Declare(fixture, book, book.Chapters[2], book.CharacterId);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Quota = new WorkRecallQuota(0, 0, 0, 1)
            },
            Token);

        string sighted = Assert.Single(reaped.Sightings);

        Assert.Contains(book.Chapters[0], sighted, StringComparison.Ordinal);
        Assert.DoesNotContain(book.Chapters[2], sighted, StringComparison.Ordinal);
        Assert.StartsWith("林昭", sighted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithAModelTheVectorRouteAddsAChapterTheLedgerNeverPointedAt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        foreach (string chapterId in book.Chapters.Take(3))
        {
            string prose = fixture.Manuscript.Read(book.WorkId, chapterId);

            Assert.True(fixture.Vectors.Replace(
                book.WorkId,
                book.VolumeId,
                chapterId,
                [.. WorkVectors.Split(chapterId, prose).Select(chunk => fixture.Embeddings.Encode(chunk.Text))],
                fixture.Embeddings.Encode(prose)));
        }

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Plan = "客栈的灯芯",
                Quota = new WorkRecallQuota(0, 0, 1, 0)
            },
            Token);

        Assert.True(fixture.Embeddings.Calls > 0);
        Assert.StartsWith(book.Chapters[1], Assert.Single(reaped.Recall), StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAModelTheLedgerRouteStillAnswersAndNothingIsEncoded()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkVectors blind = new(fixture.Storage, new WorkEmbeddingsAbsent(), fixture.Manuscript, fixture.Store);
        WorkRetrieval offline = new(
            fixture.Storage,
            fixture.Ledger,
            blind,
            fixture.Manuscript,
            new WorkEmbeddingsAbsent());

        WorkRecallResult reaped = await offline.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Plan = "客栈的灯芯",
                Quota = Wanted
            },
            Token);

        Assert.NotEmpty(reaped.Recall);
        Assert.NotEmpty(reaped.Sightings);
        Assert.Equal(0, fixture.Embeddings.Calls);
    }

    [Fact]
    public async Task ARecalledLineIsNothingButAChapterIdAndProseFromThatChapter()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkRecallResult reaped = await fixture.Retrieval.ReapAsync(
            book.WorkId,
            new WorkRecallQuery
            {
                Chapter = book.Chapters[3],
                Characters = [book.CharacterId],
                Foreshadowings = [book.PlotId],
                Quota = Wanted
            },
            Token);

        Assert.NotEmpty(reaped.Recall);

        foreach (string line in reaped.Recall)
        {
            int gap = line.IndexOf(' ', StringComparison.Ordinal);

            Assert.True(gap > 0, line);

            string chapterId = line[..gap];

            Assert.Contains(chapterId, book.Chapters);
            Assert.Equal(fixture.Manuscript.Read(book.WorkId, chapterId), line[(gap + 1)..]);
        }
    }

    private static void Declare(WorksFixture fixture, Book book, string chapterId, string characterId)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields[WorkLedger.CharacterField] = WorkPlaceholders.Word(characterId);

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [entry]
            });
    }

    private static void Note(WorksFixture fixture, Book book, string chapterId, string plotId)
    {
        WorkLedgerEntry entry = new() { Chapter = chapterId };

        entry.Fields["Foreshadow"] = WorkPlaceholders.Word(plotId);
        entry.Fields[WorkLedger.ActionField] = WorkPlaceholders.Word(WorkLedger.Setup);

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.ForeshadowingsKey] = [entry]
            });
    }

    private sealed record Book(
        string WorkId,
        string VolumeId,
        IReadOnlyList<string> Chapters,
        string CharacterId,
        string PlotId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        string[] bodies =
        [
            "剑光过后，山门只剩雪。他在雪里站了很久，才想起该走了。",
            "客栈的灯芯爆了一下，桌上的茶已经凉透，窗外传来更鼓。",
            "码头的风裹着咸味，船工们喊着号子把箱子搬上跳板。",
            "这一章还没有写下去的内容，只有一个开头。"
        ];

        List<string> chapters = [];

        for (int index = 0; index < bodies.Length; index++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            chapters.Add(chapter.Id);

            Assert.True(fixture.Manuscript.TryWrite(work.Id, chapter.Id, bodies[index]));
        }

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "林昭",
            null,
            Token);

        WorkIndexEntry plot = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlotKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.PlotKey,
            plot.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "旧年的约定",
            null,
            Token);

        Book book = new(work.Id, volume.Id, chapters, character.Id, plot.Id);

        Declare(fixture, book, chapters[0], character.Id);
        Note(fixture, book, chapters[1], plot.Id);

        return book;
    }
}
