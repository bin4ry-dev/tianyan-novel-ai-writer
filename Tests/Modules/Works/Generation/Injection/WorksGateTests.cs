using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksGateTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AGapIsNamedForEveryEarlierChapterWithoutProseAndABackupAloneStillCounts()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 6);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[0].Id, "第一章的正文"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[2].Id, "第三章的正文"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[3].Id, "第四章先写的一版"));
        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[3].Id, "第四章改过的一版"));

        string fourth = fixture.Layout.ManuscriptFile(book.WorkId, book.Chapters[3].Id);

        File.Delete(fourth);

        Directory.CreateDirectory(fixture.Layout.ManuscriptDirectory(book.WorkId));
        File.WriteAllText(fixture.Layout.ManuscriptFile(book.WorkId, book.Chapters[1].Id), string.Empty);

        WorkIndexEntry sixth = Row(fixture, book, 5);
        string soft = fixture.Gate.Soft(book.WorkId, sixth);

        Assert.Equal(
            WorkGate.Say(fixture.Schemas.Notices.ChapterGap, sixth.Id, "2、5"),
            soft);
        Assert.True(fixture.Manuscript.Has(book.WorkId, book.Chapters[3].Id));
        Assert.False(fixture.Manuscript.Has(book.WorkId, book.Chapters[1].Id));
    }

    [Fact]
    public async Task TheEarliestPendingChapterWithProseIsTheOneOwed()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 5);

        for (int index = 0; index < 4; index++)
        {
            Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[index].Id, $"第{index + 1}章的正文"));
        }

        fixture.Manuscript.Mark(book.WorkId, book.Chapters[0].Id, WorkLedgerStanding.Booked);
        fixture.Manuscript.Mark(book.WorkId, book.Chapters[1].Id, WorkLedgerStanding.Booked);
        fixture.Manuscript.Mark(book.WorkId, book.Chapters[2].Id, WorkLedgerStanding.Pending);
        fixture.Manuscript.Mark(book.WorkId, book.Chapters[3].Id, WorkLedgerStanding.Pending);

        Assert.Equal(book.Chapters[2].Id, fixture.Gate.Owed(book.WorkId, Row(fixture, book, 4)));

        fixture.Manuscript.Remove(book.WorkId, book.Chapters[2].Id);

        Assert.Equal(book.Chapters[3].Id, fixture.Gate.Owed(book.WorkId, Row(fixture, book, 4)));
    }

    [Fact]
    public async Task ProseAlreadyThereComesBeforeAMissingOrStalePackage()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);
        WorkIndexEntry first = Row(fixture, book, 0);

        Assert.Equal(
            WorkGate.Say(fixture.Schemas.Notices.PackageMissing, first.Id),
            fixture.Gate.Hard(book.WorkId, first, null));

        await fixture.PackAsync(book.WorkId, Token);

        WorkPackageSlice slice = fixture.Packages.Slice(book.WorkId, book.VolumeId, first.Id)!;

        Assert.Equal(string.Empty, fixture.Gate.Hard(book.WorkId, first, slice));

        await fixture.Structure.CreateAsync(book.WorkId, WorkDomains.CharacterKey, null, null, Token);

        Assert.Equal(
            WorkGate.Say(fixture.Schemas.Notices.PackageStale, first.Id),
            fixture.Gate.Hard(book.WorkId, first, slice));
        Assert.True(fixture.Packages.Stale(book.WorkId));
        Assert.Equal(WorkPackageState.Changed, fixture.Packages.Overall(book.WorkId));

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, first.Id, "已经写好的一章"));
        fixture.Manuscript.Mark(book.WorkId, first.Id, WorkLedgerStanding.Booked);

        Assert.Equal(
            WorkGate.Say(fixture.Schemas.Notices.ProseExists, first.Id),
            fixture.Gate.Hard(book.WorkId, Row(fixture, book, 0), slice));
    }

    [Fact]
    public async Task AnEntryFileTouchedAfterPackingMakesThePackageStaleEvenWithTheSameCount()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1);

        await fixture.PackAsync(book.WorkId, Token);

        Assert.False(fixture.Packages.Stale(book.WorkId));

        string file = fixture.Layout.EntryFile(book.WorkId, WorkDomains.ChapterKey, book.Chapters[0].Id);

        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(5));

        Assert.True(fixture.Packages.Stale(book.WorkId));
        Assert.Equal(WorkPackageState.Changed, fixture.Packages.Overall(book.WorkId));
    }

    [Fact]
    public async Task WithoutAManifestThePackageIsNeverBuiltNotStale()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1);

        Assert.False(fixture.Packages.Stale(book.WorkId));
        Assert.Equal(WorkPackageState.Never, fixture.Packages.Overall(book.WorkId));
    }

    private static WorkIndexEntry Row(WorksFixture fixture, Book book, int index)
    {
        return fixture.Storage
            .Entries(book.WorkId, WorkDomains.ChapterKey)
            .Single(entry => entry.Id == book.Chapters[index].Id);
    }

    private sealed record Book(string WorkId, string VolumeId, IReadOnlyList<WorkIndexEntry> Chapters);

    private static async Task<Book> SeedAsync(WorksFixture fixture, int count)
    {
        WorkItem work = await fixture.CreateAsync(Token);
        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!;
        List<WorkIndexEntry> chapters = [];

        for (int index = 0; index < count; index++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index + 1)
                },
                $"第{index + 1}章",
                null,
                Token);

            chapters.Add(chapter);
        }

        return new Book(work.Id, volume.Id, chapters);
    }
}
