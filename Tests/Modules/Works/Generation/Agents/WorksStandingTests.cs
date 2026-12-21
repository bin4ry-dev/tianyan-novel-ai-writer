using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksStandingTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AChapterWithoutProseHasNoStandingAtAll()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.Equal(WorkLedgerStanding.None, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Empty(fixture.Manuscript.Unbooked(book.WorkId));
    }

    [Fact]
    public async Task ProseOnDiskWithoutABookingCountsAsNotInTheLedger()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, "剑光过后，山门只剩雪。", Token);

        Assert.Equal(WorkLedgerStanding.Pending, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Equal([book.ChapterId], fixture.Manuscript.Unbooked(book.WorkId));
    }

    [Fact]
    public async Task APassingReviewBooksTheChapterAndClearsItFromTheUnbookedList()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced($"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\",\"Level\":\"筑基\"}}]")
        };

        Assert.True((await agent.ReviewAsync(call, Token)).Passed);

        await agent.WriteAsync(fixture.Stamped(call), Token);

        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Empty(fixture.Manuscript.Unbooked(book.WorkId));
    }

    [Fact]
    public async Task ARewriteThatRanOutOfRoundsLeavesNothingOnDiskAtAll()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced("\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]")
        };

        Assert.False((await agent.ReviewAsync(call, Token)).Passed);

        Assert.Empty((await agent.WriteAsync(fixture.Stamped(call), Token)).Entries);

        Assert.False(fixture.Manuscript.Has(book.WorkId, book.ChapterId));
        Assert.Equal(string.Empty, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
        Assert.False(File.Exists(fixture.Layout.ManuscriptFile(book.WorkId, book.ChapterId)));
        Assert.Equal(WorkLedgerStanding.None, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Empty(fixture.Manuscript.Unbooked(book.WorkId));
        Assert.Empty(fixture.Entities.All(book.WorkId));
        Assert.False(File.Exists(fixture.Layout.EntitiesFile(book.WorkId)));
    }

    [Fact]
    public async Task AFailedReviewNeverOverwritesTheVersionAlreadyOnDisk()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        const string standing = "作者手里那一版正文";

        Assert.True(await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, standing, Token));

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced("\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]")
        };

        Assert.False((await agent.ReviewAsync(call, Token)).Passed);

        Assert.Empty((await agent.WriteAsync(fixture.Stamped(call), Token)).Entries);

        Assert.Equal(standing, fixture.Manuscript.Read(book.WorkId, book.ChapterId));
    }

    [Fact]
    public async Task EditingABookedChapterMarksTheLedgerAsPossiblyOutOfDate()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, "第一版", Token);

        fixture.Manuscript.Mark(book.WorkId, book.ChapterId, WorkLedgerStanding.Booked);

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, "作者改成了另一版", Token);

        Assert.Equal(WorkLedgerStanding.Stale, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Equal([book.ChapterId], fixture.Manuscript.Unbooked(book.WorkId));
    }

    [Fact]
    public async Task AnEarlierChapterWaitingToBeBookedIsPickedUpAutomaticallyButAFailedOneIsAskedAbout()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.Chapters[0], "第一章的正文", Token);

        Assert.Equal(WorkLedgerStanding.Pending, fixture.Manuscript.Standing(book.WorkId, book.Chapters[0]));

        AgentPreparation owed = await Prepared(fixture, book, book.Chapters[1]);

        Assert.Equal(string.Empty, Notice(owed.Call));

        AgentPreparation debt = Assert.Single(owed.Debts);

        Assert.Equal(book.Chapters[0], debt.Call.ScopeId);
        Assert.Empty(debt.Debts);

        fixture.Manuscript.Mark(book.WorkId, book.Chapters[0], WorkLedgerStanding.Failed);

        AgentPreparation asked = await Prepared(fixture, book, book.Chapters[1]);

        Assert.Contains(book.Chapters[1], Notice(asked.Call), StringComparison.Ordinal);
        Assert.Contains(book.Chapters[0], Notice(asked.Call), StringComparison.Ordinal);
        Assert.Empty(asked.Debts);

        fixture.Manuscript.Mark(book.WorkId, book.Chapters[0], WorkLedgerStanding.Booked);

        AgentPreparation clear = await Prepared(fixture, book, book.Chapters[1]);

        Assert.Equal(string.Empty, Notice(clear.Call));
        Assert.Empty(clear.Debts);
    }

    [Fact]
    public async Task SayingCarryOnStopsTheQuestionAndMarksTheChapterAsStandingOnAPartialBaseline()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.Chapters[0], "第一章的正文", Token);

        fixture.Manuscript.Mark(book.WorkId, book.Chapters[0], WorkLedgerStanding.Failed);

        Assert.Contains(
            book.Chapters[0],
            Notice((await Prepared(fixture, book, book.Chapters[1])).Call),
            StringComparison.Ordinal);
        Assert.Empty(fixture.Manuscript.Shaky(book.WorkId));

        AgentPreparation allowed = await fixture.Domain(WorkDomains.ManuscriptKey).PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = book.Chapters[1],
                Arguments = Proceeding(book.Chapters[1])
            },
            Token);

        Assert.Equal(string.Empty, Notice(allowed.Call));
        Assert.NotEqual(AgentInjection.None, allowed.Injection);
        Assert.Equal([book.Chapters[1]], fixture.Manuscript.Shaky(book.WorkId));
    }

    [Fact]
    public async Task AskingTheGateTakesTheChapterNumbersFromTheIndexWithoutReadingAnyChapterEntry()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 6);

        for (int index = 0; index < book.Chapters.Count - 1; index++)
        {
            await fixture.Manuscript.TryWriteAsync(book.WorkId, book.Chapters[index], "已经写下的一章", Token);

            fixture.Manuscript.Mark(book.WorkId, book.Chapters[index], WorkLedgerStanding.Booked);
        }

        WorkIndexEntry last = fixture.Storage
            .Entries(book.WorkId, WorkDomains.ChapterKey)
            .Single(entry => entry.Id == book.Chapters[^1]);

        WorkPackageSlice? slice = fixture.Packages.Slice(book.WorkId, book.VolumeId, last.Id);

        HashSet<string> entries = new(
            book.Chapters.Select(id => fixture.Layout.EntryFile(book.WorkId, WorkDomains.ChapterKey, id)),
            StringComparer.Ordinal);

        fixture.Store.Reads.Clear();

        Assert.Equal(string.Empty, fixture.Gate.Ahead(book.WorkId, last, slice, false));

        Assert.DoesNotContain(fixture.Store.Reads, read => entries.Contains(read));
    }

    private static JsonElement Proceeding(string chapterId)
    {
        using JsonDocument document = JsonDocument.Parse(
            "{\"" + WorkArguments.Query + "\":\"写这一章\",\""
            + WorkArguments.Scope + "\":" + JsonSerializer.Serialize(chapterId) + ",\""
            + WorkArguments.Proceed + "\":true}");

        return document.RootElement.Clone();
    }

    private static async Task<AgentPreparation> Prepared(WorksFixture fixture, Book book, string chapterId)
    {
        return await fixture.Domain(WorkDomains.ManuscriptKey).PrepareAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapterId,
                Arguments = Arguments(WorkArguments.Query, "写这一章")
            },
            Token);
    }

    [Fact]
    public async Task ProseDroppedStraightIntoTheFolderIsFoundAndCanTakeAnIndexRow()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string loose = WorkIdentity.Compose(WorkDomains.ChapterKey, 404);

        Directory.CreateDirectory(fixture.Layout.ManuscriptDirectory(book.WorkId));
        await File.WriteAllTextAsync(
            fixture.Layout.ManuscriptFile(book.WorkId, loose),
            "作者直接丢进来的一章",
            Token);

        Assert.Equal([loose], fixture.Manuscript.Loose(book.WorkId));

        Assert.True(fixture.Manuscript.Adopt(book.WorkId, loose, book.VolumeId));

        Assert.Empty(fixture.Manuscript.Loose(book.WorkId));
        Assert.Equal(WorkLedgerStanding.Pending, fixture.Manuscript.Standing(book.WorkId, loose));

        WorkIndexEntry row = Assert.Single(
            fixture.Storage.Entries(book.WorkId, WorkDomains.ChapterKey),
            entry => entry.Id == loose);

        Assert.Equal(book.VolumeId, row.ParentId);
        Assert.False(fixture.Manuscript.Adopt(book.WorkId, loose, book.VolumeId));
    }

    [Fact]
    public async Task AdoptingAnIdReservesItWhileManualCreationFillsEarlierGaps()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        string loose = WorkIdentity.Compose(WorkDomains.ChapterKey, 40);

        Directory.CreateDirectory(fixture.Layout.ManuscriptDirectory(book.WorkId));
        await File.WriteAllTextAsync(
            fixture.Layout.ManuscriptFile(book.WorkId, loose),
            "作者直接丢进来的一章",
            Token);

        Assert.True(fixture.Manuscript.Adopt(book.WorkId, loose, book.VolumeId));

        WorkIndexEntry next = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        Assert.Equal(WorkIdentity.Compose(WorkDomains.ChapterKey, 2), next.Id);
        Assert.Single(fixture.Storage.Entries(book.WorkId, WorkDomains.ChapterKey), row => row.Id == loose);
    }

    [Fact]
    public async Task TheLedgerPageListsTheChaptersOutsideTheLedgerAndTheProseOutsideTheIndex()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        await fixture.Manuscript.TryWriteAsync(book.WorkId, book.ChapterId, "第一章的正文", Token);

        string loose = WorkIdentity.Compose(WorkDomains.ChapterKey, 404);

        Directory.CreateDirectory(fixture.Layout.ManuscriptDirectory(book.WorkId));
        await File.WriteAllTextAsync(
            fixture.Layout.ManuscriptFile(book.WorkId, loose),
            "作者直接丢进来的一章",
            Token);

        LedgerViewModel viewModel = new(
            fixture.Scope,
            fixture.Ledger,
            fixture.Entities,
            fixture.Memory,
            fixture.Issues,
            fixture.Vectors,
            fixture.EntityVectors,
            fixture.Manuscript,
            fixture.Storage,
            fixture.Structure,
            fixture.Runs,
            fixture.Revisions,
            fixture.Input,
            fixture.Confirm);

        await viewModel.LoadCommand.ExecuteAsync(null);

        LedgerFaultRow unbooked = Assert.Single(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.UnbookedKind, StringComparison.Ordinal));

        Assert.Contains(book.ChapterId, unbooked.Detail, StringComparison.Ordinal);
        Assert.Contains(WorksLedgerText.SummaryLedgerPending, unbooked.Detail, StringComparison.Ordinal);

        LedgerFaultRow stray = Assert.Single(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.LooseKind, StringComparison.Ordinal));

        Assert.Equal(loose, stray.Detail);

        await viewModel.MendOneCommand.ExecuteAsync(LedgerViewModel.LooseKind);

        Assert.DoesNotContain(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.LooseKind, StringComparison.Ordinal));

        Assert.Contains(WorkAllocation.Count(1), viewModel.Status, StringComparison.Ordinal);
    }

    private static JsonElement Arguments(string key, string value)
    {
        using JsonDocument document = JsonDocument.Parse(
            "{\"" + key + "\":" + JsonSerializer.Serialize(value) + "}");

        return document.RootElement.Clone();
    }

    private static string Notice(AgentDomainCall call)
    {
        return call.Arguments.ValueKind == JsonValueKind.Object
            && call.Arguments.TryGetProperty(WorkArguments.Notice, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
    }

    private static JsonElement Produced(string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        using JsonDocument document = JsonDocument.Parse(
            "{\"text\":\"这一章的正文\",\"changes\":{" + body + "," + filled + "}}");

        return document.RootElement.Clone();
    }

    private sealed record Book(
        string WorkId,
        string VolumeId,
        IReadOnlyList<string> Chapters,
        string CharacterId)
    {
        public string ChapterId => Chapters[0];
    }

    private static async Task<Book> SeedAsync(WorksFixture fixture, int chapters = 1)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> ids = [];

        for (int step = 1; step <= chapters; step++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            ids.Add(chapter.Id);

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(step)
                },
                null,
                null,
                Token);
        }

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.PackAsync(work.Id, Token);

        return new Book(work.Id, volume.Id, ids, character.Id);
    }
}
