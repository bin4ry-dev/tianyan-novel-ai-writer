using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRerunTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RerunningAChapterReplacesTheLedgerInsteadOfStackingASecondRecord()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        await BookAsync(fixture, agent, book, "第一版正文", "筑基");
        await BookAsync(fixture, agent, book, "第二版正文", "金丹");

        WorkLedgerEntry stored = Assert.Single(
            fixture.Ledger.State(book.WorkId, WorkLedger.CharacterStatesKey).History);

        Assert.Equal(book.ChapterId, stored.Chapter);
        Assert.Equal("金丹", WorkLedgerStore.Text(stored, "Level"));
    }

    [Fact]
    public async Task RerunningAChapterRecomputesEveryTraceWithTheNewContent()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);
        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        await BookAsync(fixture, agent, book, "第一版正文", "筑基");
        await BookAsync(fixture, agent, book, "第二版正文", "金丹");

        Assert.Equal("第二版正文", await fixture.Manuscript.ReadAsync(book.WorkId, book.ChapterId, Token));
        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(book.WorkId, book.ChapterId));

        WorkDigestRow digest = Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        Assert.Equal(book.ChapterId, digest.Chapter);
        Assert.Equal("第二版正文", digest.Opening);

        Assert.Equal(1, fixture.Vectors.Count(book.WorkId));
    }

    private static async Task BookAsync(WorksFixture fixture, WorkDomainAgent agent, Book book, string prose, string level)
    {
        AgentDomainCall call = new(book.WorkId, WorkDomains.ManuscriptKey)
        {
            ScopeId = book.ChapterId,
            Generated = Produced(prose, $"\"CharacterStates\":[{{\"Character\":\"{book.CharacterId}\",\"Level\":\"{level}\"}}]")
        };

        AgentReview review = await agent.ReviewAsync(call, Token);

        Assert.True(review.Passed, string.Join(" / ", review.Issues.Select(issue => issue.RuleKey)));

        await agent.WriteAsync(fixture.Stamped(call), Token);
    }

    private static JsonElement Produced(string prose, string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        using JsonDocument document = JsonDocument.Parse(
            "{\"text\":\"" + prose + "\",\"changes\":{" + body + "," + filled + "}}");

        return document.RootElement.Clone();
    }

    private sealed record Book(string WorkId, string VolumeId, string ChapterId, string CharacterId);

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

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        return new Book(work.Id, volume.Id, chapter.Id, character.Id);
    }
}
