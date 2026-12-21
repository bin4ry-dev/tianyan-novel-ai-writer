using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksTrimTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void TheParametersAreRealNumbersNotPlaceholders()
    {
        Assert.InRange(WorkLedgerThresholds.TrimEntityHistory, 1, 200);
        Assert.InRange(WorkLedgerThresholds.TrimPartitionRows, 100, 100_000);
    }

    [Fact]
    public void PartitionsThatOnlyKeepTheirCurrentValueAreNeverTrimmed()
    {
        Assert.All(
            WorkLedger.All.Where(row => row.Merge == WorkLedgerMerge.Replace),
            row => Assert.False(WorkLedgerTrim.Trims(row)));

        Assert.Contains(WorkLedger.All.Where(WorkLedgerTrim.Trims), row => row.Key == WorkLedger.CharacterStatesKey);
    }

    [Fact]
    public void TheTopImportanceRowsSurviveAndTheOrdinaryOldOnesGo()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        List<WorkLedgerEntry> rows = [];

        for (int number = 1; number <= WorkLedgerThresholds.TrimEntityHistory + 5; number++)
        {
            rows.Add(Row(number, "Character-0001", WorkLedgerImportance.Normal));
        }

        WorkLedgerEntry critical = Row(1, "Character-0001", WorkLedgerImportance.Critical);

        rows.Insert(0, critical);

        IReadOnlyList<WorkLedgerEntry> kept = WorkLedgerTrim.Keep(partition, rows);

        Assert.Equal(WorkLedgerThresholds.TrimEntityHistory, kept.Count);
        Assert.Contains(critical, kept);
        Assert.DoesNotContain(rows[1], kept);
        Assert.Equal(rows.Where(kept.Contains), kept);
    }

    [Fact]
    public void EachEntityKeepsItsOwnQuotaSoOneCrowdedEntityCannotStarveTheOthers()
    {
        WorkLedgerRow partition = WorkLedger.Find(WorkLedger.CharacterStatesKey)!;

        List<WorkLedgerEntry> rows = [];

        for (int number = 1; number <= WorkLedgerThresholds.TrimEntityHistory + 20; number++)
        {
            rows.Add(Row(number, "Character-0001", WorkLedgerImportance.Normal));
        }

        rows.Add(Row(1, "Character-0002", WorkLedgerImportance.Normal));

        IReadOnlyList<WorkLedgerEntry> kept = WorkLedgerTrim.Keep(partition, rows);

        Assert.Equal(WorkLedgerThresholds.TrimEntityHistory + 1, kept.Count);
        Assert.Contains(kept, row => WorkLedgerStore.Text(row, "Character") == "Character-0002");
    }

    [Fact]
    public async Task PackagingTrimsTheLedgerAndSaysHowManyRowsWent()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        List<WorkLedgerEntry> rows = [];

        for (int number = 1; number <= WorkLedgerThresholds.TrimEntityHistory + 4; number++)
        {
            WorkLedgerEntry entry = new() { Chapter = WorkIdentity.Compose(WorkDomains.ChapterKey, number) };

            entry.Fields["Character"] = WorkPlaceholders.Word(book.CharacterId);
            entry.Fields["Level"] = WorkPlaceholders.Word("筑基");

            rows.Add(entry);
        }

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = rows
            });

        Assert.Equal(rows.Count, fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History.Count);

        int dropped = fixture.Ledger.Trim(book.WorkId);

        Assert.Equal(4, dropped);
        Assert.Equal(
            WorkLedgerThresholds.TrimEntityHistory,
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History.Count);

        Assert.Equal(0, fixture.Ledger.Trim(book.WorkId));
    }

    private static WorkLedgerEntry Row(int chapter, string entityId, WorkLedgerImportance said)
    {
        WorkLedgerEntry entry = new() { Chapter = WorkIdentity.Compose(WorkDomains.ChapterKey, chapter) };

        entry.Fields["Character"] = WorkPlaceholders.Word(entityId);
        entry.Fields[WorkLedger.ImportanceField] = WorkPlaceholders.Word(said.ToString());

        return entry;
    }

    private sealed record Book(string WorkId, string VolumeId, string CharacterId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        return new Book(work.Id, volume.Id, character.Id);
    }
}
