using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksDispatchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheChangesLandInTheirPartitionsAndTheChapterStampComesFromTheCall()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkDispatchResult result = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [Row("Character", book.CharacterId, ("Level", "筑基"))]
            },
            Token);

        Assert.Equal(1, result.Records);

        WorkLedgerEntry stored = Assert.Single(
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History);

        Assert.Equal(book.ChapterId, stored.Chapter);
        Assert.Single(fixture.Ledger.Shard(book.WorkId, WorkLedger.CharacterStatesKey, book.VolumeId));
    }

    [Fact]
    public async Task TheIssuesOfTheChapterLandNextToTheSummariesAndAreReplacedOnReDeclare()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes =
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [Row("Character", book.CharacterId, ("Level", "筑基"))]
            };

        WorkDispatchResult first = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            changes,
            string.Empty,
            [
                WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭"),
                WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, "玄铁剑")
            ],
            Token);

        Assert.Equal(2, first.Issues);

        IReadOnlyList<WorkIssueRow> stored = fixture.Issues.Rows(book.WorkId, book.VolumeId);

        Assert.Equal(2, stored.Count);
        Assert.All(stored, row => Assert.Equal(book.ChapterId, row.Chapter));
        Assert.Contains(stored, row => row.RuleKey == WorkLedgerRules.EntityMissing);
        Assert.Contains(stored, row => row.Arguments.Contains("玄铁剑"));
        Assert.All(stored, row => Assert.Equal(nameof(AgentIssueState.Open), row.State));

        WorkDispatchResult again = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            changes,
            string.Empty,
            [WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, "林昭")],
            Token);

        Assert.Equal(1, again.Issues);
        Assert.Single(fixture.Issues.Rows(book.WorkId, book.VolumeId));
    }

    [Fact]
    public async Task AChapterWithoutAVolumeIsRefusedInsteadOfLandingInAGuessedOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Dispatch.RunAsync(
            work.Id,
            "Chapter-0404",
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal),
            Token));
    }

    [Fact]
    public async Task TheKeywordTableRaisesTheImportanceTheModelUnderstated()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] =
                [
                    Row(
                        "Character",
                        book.CharacterId,
                        (WorkLedger.KeyEventField, "在此陨落"),
                        (WorkLedger.ImportanceField, nameof(WorkLedgerImportance.Normal)))
                ]
            },
            Token);

        WorkLedgerEntry stored = Assert.Single(
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History);

        Assert.Equal(
            nameof(WorkLedgerImportance.Critical),
            WorkLedgerStore.Text(stored, WorkLedger.ImportanceField));
    }

    [Fact]
    public async Task NoMoreThanThreeRecordsPerChapterKeepTheTopImportance()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        List<WorkLedgerEntry> rows = [];

        foreach (int number in Enumerable.Range(1, 6))
        {
            rows.Add(Row(
                "Character",
                book.CharacterId,
                (WorkLedger.KeyEventField, "第" + WorkAllocation.Count(number) + "次陨落"),
                (WorkLedger.ImportanceField, nameof(WorkLedgerImportance.Critical))));
        }

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = rows
            },
            Token);

        IReadOnlyList<WorkLedgerEntry> stored =
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History;

        Assert.Equal(
            WorkLedgerThresholds.CriticalPerChapter,
            stored.Count(row => WorkLedgerStore.Text(row, WorkLedger.ImportanceField)
                == nameof(WorkLedgerImportance.Critical)));
    }

    [Fact]
    public async Task ADeadlineThatPassedItsDueChapterIsMarkedLateWithoutTheModelSayingSo()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkEntityRow deadline = fixture.Entities.Append(
            book.WorkId,
            WorkLedger.DeadlineKind,
            "三日内回城",
            book.ChapterId,
            WorkEntityOrigin.Declared);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.ChapterId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.DeadlinesKey] =
                [
                    Row(
                        "Deadline",
                        deadline.Id,
                        ("Status", "Active"),
                        (WorkLedger.OverdueField, WorkLedger.Clear))
                ]
            },
            Token);

        fixture.Ledger.State(book.WorkId, WorkLedger.DeadlinesKey).Current[deadline.Id]
            .Fields[WorkLedger.DueField] = WorkPlaceholders.Number(book.Number);

        WorkDispatchResult later = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.LaterId,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal),
            Token);

        Assert.Equal(1, later.Overdue);

        WorkLedgerEntry latest = fixture.Ledger.State(book.WorkId, WorkLedger.DeadlinesKey).Current[deadline.Id];

        Assert.Equal(WorkLedger.Late, WorkLedgerStore.Text(latest, WorkLedger.OverdueField));
        Assert.Equal(book.LaterId, latest.Chapter);
    }

    [Fact]
    public async Task ASettledForeshadowIsNeverLateAndAnUndatedOneIsTimedFromItsOwnFirstChapter()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        List<string> chapters = [book.ChapterId, book.LaterId];

        while (chapters.Count < 65)
        {
            chapters.Add((await fixture.Structure.CreateAsync(
                book.WorkId,
                WorkDomains.ChapterKey,
                book.VolumeId,
                null,
                Token))!.Id);
        }

        WorkLedgerEntry setup = Row("Foreshadow", "Plot-0001", (WorkLedger.ActionField, WorkLedger.Setup));

        setup.Fields[WorkLedger.DueField] = WorkPlaceholders.Number(2);

        WorkLedgerEntry reveal = Row("Foreshadow", "Plot-0001", (WorkLedger.ActionField, WorkLedger.Reveal));

        reveal.Fields[WorkLedger.DueField] = WorkPlaceholders.Number(2);

        fixture.Dispatch.Run(book.WorkId, chapters[0], Foreshadowed(setup));
        fixture.Dispatch.Run(book.WorkId, chapters[1], Foreshadowed(reveal));
        fixture.Dispatch.Run(
            book.WorkId,
            chapters[34],
            Foreshadowed(Row("Foreshadow", "Plot-0002", (WorkLedger.ActionField, WorkLedger.Setup))));

        Assert.Equal(
            0,
            fixture.Dispatch.Run(
                book.WorkId,
                chapters[35],
                new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)).Overdue);

        Assert.Equal(
            1,
            fixture.Dispatch.Run(
                book.WorkId,
                chapters[64],
                new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)).Overdue);

        WorkLedgerEntry flagged = fixture.Ledger.State(book.WorkId, WorkLedger.ForeshadowingsKey).Current["Plot-0002"];

        Assert.Equal(WorkLedger.Late, WorkLedgerStore.Text(flagged, WorkLedger.OverdueField));
        Assert.Equal(chapters[64], flagged.Chapter);
        Assert.Equal(
            WorkLedger.Reveal,
            WorkLedgerStore.Text(
                fixture.Ledger.State(book.WorkId, WorkLedger.ForeshadowingsKey).Current["Plot-0001"],
                WorkLedger.ActionField));
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Foreshadowed(WorkLedgerEntry row)
    {
        return new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
        {
            [WorkLedger.ForeshadowingsKey] = [row]
        };
    }

    [Fact]
    public async Task AReviewThatPassesBooksTheChangesWhenTheProseGoesToDisk()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced($"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\",\"Level\":\"筑基\"}}]")
        };

        AgentReview review = await agent.ReviewAsync(call, Token);

        Assert.True(review.Passed, string.Join(" / ", review.Issues.Select(issue => issue.RuleKey)));

        AgentDomainCall written = await agent.WriteAsync(fixture.Stamped(call), Token);

        Assert.Single(written.Entries);
        Assert.Equal(Prose, await fixture.Manuscript.ReadAsync(book.WorkId, book.ChapterId, Token));

        WorkLedgerEntry stored = Assert.Single(
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History);

        Assert.Equal(book.ChapterId, stored.Chapter);
        Assert.Equal(book.CharacterId, WorkLedgerStore.Text(stored, "Character"));
        Assert.Null(agent.Verdict(book.WorkId, book.ChapterId));
    }

    [Fact]
    public async Task AChapterThatHonestlyDeclaresNothingIsStillBookedInsteadOfBeingReDeclaredForever()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced("\"Timeline\":{}")
        };

        AgentReview review = await agent.ReviewAsync(call, Token);

        Assert.True(review.Passed, string.Join(" / ", review.Issues.Select(issue => issue.RuleKey)));

        await agent.WriteAsync(fixture.Stamped(call), Token);

        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));
        Assert.Empty(fixture.Manuscript.Unbooked(book.WorkId));
        Assert.All(
            WorkLedger.Keys,
            key => Assert.Empty(fixture.Ledger.State(book.WorkId, key).History));

        WorkDigestRow digest = Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        Assert.Equal(book.ChapterId, digest.Chapter);
        Assert.Equal(Prose, digest.Opening);
    }

    [Fact]
    public async Task AReviewThatFailsKeepsTheProseOffDiskAndLeavesTheLedgerUntouched()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced("\"FactionStates\":[{\"Faction\":\"Faction-0404\",\"Status\":\"覆灭\"}]")
        };

        AgentReview review = await agent.ReviewAsync(call, Token);

        Assert.False(review.Passed);
        Assert.Contains(review.Issues, issue => issue.RuleKey == WorkLedgerRules.ChangesUnknownEntity);

        AgentDomainCall written = await agent.WriteAsync(fixture.Stamped(call), Token);

        Assert.Empty(written.Entries);
        Assert.Equal(string.Empty, await fixture.Manuscript.ReadAsync(book.WorkId, book.ChapterId, Token));
        Assert.False(fixture.Manuscript.Has(book.WorkId, book.ChapterId));

        Assert.All(
            WorkLedger.Keys,
            key => Assert.Empty(fixture.Ledger.State(book.WorkId, key).History));

        Assert.NotNull(agent.Verdict(book.WorkId, book.ChapterId));
    }

    [Fact]
    public async Task WritingProseNobodyReviewedLeavesTheLedgerAlone()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentDomainCall written = await agent.WriteAsync(
            new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)
            {
                ScopeId = book.ChapterId,
                Arguments = fixture.Stamped(new AgentDomainCall(book.WorkId, WorkDomains.ManuscriptKey)).Arguments,
                Generated = Produced($"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\"}}]")
            },
            Token);

        Assert.Single(written.Entries);
        Assert.Equal(Prose, await fixture.Manuscript.ReadAsync(book.WorkId, book.ChapterId, Token));

        Assert.All(
            WorkLedger.Keys,
            key => Assert.Empty(fixture.Ledger.State(book.WorkId, key).History));
    }

    private const string Prose = "这一章的正文";

    private static JsonElement Produced(string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        using JsonDocument document = JsonDocument.Parse(
            "{\"text\":\"" + Prose + "\",\"changes\":{" + body + "," + filled + "}}");

        return document.RootElement.Clone();
    }

    private static WorkLedgerEntry Row(string anchor, string entityId, params (string Key, string Value)[] fields)
    {
        WorkLedgerEntry entry = new();

        entry.Fields[anchor] = WorkPlaceholders.Word(entityId);

        foreach ((string key, string value) in fields)
        {
            entry.Fields[key] = WorkPlaceholders.Word(value);
        }

        return entry;
    }

    private sealed record Book(
        string WorkId,
        string VolumeId,
        string ChapterId,
        string LaterId,
        string CharacterId,
        int Number);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry later = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token))!;

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        return new Book(
            work.Id,
            volume.Id,
            chapter.Id,
            later.Id,
            character.Id,
            WorkIdentity.TryParse(chapter.Id, WorkDomains.ChapterKey, out int number) ? number : 0);
    }
}
