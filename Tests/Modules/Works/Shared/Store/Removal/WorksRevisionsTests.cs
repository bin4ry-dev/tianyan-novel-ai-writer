using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRevisionsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ChangingAnUpstreamMarksTheDirectAndIndirectDownstreamButNotItself()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string character = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "林昭", new());
        string faction = await EntryAsync(
            fixture,
            work.Id,
            WorkDomains.FactionKey,
            "黑风寨",
            new() { ["Leader"] = WorkPlaceholders.Word(character) });
        string plot = await EntryAsync(
            fixture,
            work.Id,
            WorkDomains.PlotKey,
            "山门之变",
            new() { ["Factions"] = WorkPlaceholders.Words([faction]) });

        int marked = fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token);

        Assert.Equal(2, marked);
        Assert.True(Shaky(fixture, work.Id, WorkDomains.FactionKey, faction));
        Assert.True(Shaky(fixture, work.Id, WorkDomains.PlotKey, plot));
        Assert.False(Shaky(fixture, work.Id, WorkDomains.CharacterKey, character));
    }

    [Fact]
    public async Task PendingListsTheMarkedEntriesAndSettleClearsThem()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string character = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "林昭", new());
        string faction = await EntryAsync(
            fixture,
            work.Id,
            WorkDomains.FactionKey,
            "黑风寨",
            new() { ["Leader"] = WorkPlaceholders.Word(character) });

        fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token);

        WorkStaleRef pending = Assert.Single(fixture.Revisions.Pending(work.Id));

        Assert.Equal(WorkDomains.FactionKey, pending.DomainKey);
        Assert.Equal(faction, pending.EntryId);
        Assert.Equal("黑风寨", pending.Title);

        Assert.True(fixture.Revisions.Settle(work.Id, WorkDomains.FactionKey, faction));
        Assert.Empty(fixture.Revisions.Pending(work.Id));
    }

    [Fact]
    public async Task ASymmetricRelationMarksTheOtherSideWithoutSpreadingThroughIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string a = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "杨间", new());
        string b = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "周正", new());
        string c = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "方镜", new());

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            a,
            new Dictionary<string, JsonElement> { ["Relations"] = Related(b) },
            token: Token);
        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            b,
            new Dictionary<string, JsonElement> { ["Relations"] = Related(a, c) },
            token: Token);

        string faction = await EntryAsync(
            fixture,
            work.Id,
            WorkDomains.FactionKey,
            "静默处",
            new() { ["Leader"] = WorkPlaceholders.Word(a) });
        string plot = await EntryAsync(
            fixture,
            work.Id,
            WorkDomains.PlotKey,
            "旧案",
            new() { ["Characters"] = WorkPlaceholders.Words([c]) });

        int marked = fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, a, Token);

        Assert.Equal(2, marked);
        Assert.True(Shaky(fixture, work.Id, WorkDomains.CharacterKey, b));
        Assert.True(Shaky(fixture, work.Id, WorkDomains.FactionKey, faction));
        Assert.False(Shaky(fixture, work.Id, WorkDomains.CharacterKey, c));
        Assert.False(Shaky(fixture, work.Id, WorkDomains.PlotKey, plot));
    }

    [Fact]
    public async Task AnUpstreamNothingReferencesMarksNothing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        string character = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "林昭", new());

        Assert.Equal(0, fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token));
        Assert.Empty(fixture.Revisions.Pending(work.Id));
    }

    [Fact]
    public async Task OneTraversalReadsEachReferrerOnceAndWritesEachChangedIndexOnce()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string character = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "林昭", new());
        string faction = await EntryAsync(fixture, work.Id, WorkDomains.FactionKey, "山门", new()
        {
            ["Leader"] = WorkPlaceholders.Word(character)
        });

        for (int index = 0; index < 12; index++)
        {
            await EntryAsync(fixture, work.Id, WorkDomains.PlotKey, "剧情" + index, new()
            {
                ["Characters"] = WorkPlaceholders.Words([character]),
                ["Factions"] = WorkPlaceholders.Words([faction])
            });
        }

        fixture.Store.Reads.Clear();
        fixture.Store.Writes.Clear();

        Assert.Equal(13, fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token));
        Assert.All(fixture.Store.Reads.GroupBy(path => path), group => Assert.Single(group));
        Assert.Equal(2, fixture.Store.Writes.Count);

        fixture.Store.Writes.Clear();

        Assert.Equal(0, fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token));
        Assert.Empty(fixture.Store.Writes);
    }

    [Fact]
    public async Task AnExplicitUnchangedUpdateKeepsThePublishedIndexButAnOrdinaryFalseResultStillCommits()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string place = await EntryAsync(fixture, work.Id, WorkDomains.PlaceKey, "山门", new());
        IReadOnlyList<WorkIndexEntry> before = fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey);

        fixture.Store.Writes.Clear();

        Assert.False(fixture.Storage.Update(work.Id, WorkDomains.PlaceKey, entries =>
        {
            entries[0].Title = "不应发布";

            return false;
        }));

        Assert.Same(before, fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey));
        Assert.Equal("山门", before.Single().Title);
        Assert.Empty(fixture.Store.Writes);

        Assert.False(fixture.Storage.Mutate(work.Id, WorkDomains.PlaceKey, entries =>
        {
            entries.Single(entry => entry.Id == place).Title = "仍应提交";

            return false;
        }));

        Assert.Single(fixture.Store.Writes);
        Assert.Equal("仍应提交", fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey).Single().Title);
    }

    [Fact]
    public async Task AFailedMarkDoesNotPublishTheChangedIndexAndCanBeRetried()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        string character = await EntryAsync(fixture, work.Id, WorkDomains.CharacterKey, "林昭", new());
        string plot = await EntryAsync(fixture, work.Id, WorkDomains.PlotKey, "约定", new()
        {
            ["Characters"] = WorkPlaceholders.Words([character])
        });
        IReadOnlyList<WorkIndexEntry> before = fixture.Storage.Entries(work.Id, WorkDomains.PlotKey);

        fixture.Store.FailWrites = true;

        Assert.Throws<System.IO.IOException>(() => fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token));
        Assert.Same(before, fixture.Storage.Entries(work.Id, WorkDomains.PlotKey));
        Assert.False(Shaky(fixture, work.Id, WorkDomains.PlotKey, plot));

        fixture.Store.FailWrites = false;

        Assert.Equal(1, fixture.Revisions.MarkDownstream(work.Id, WorkDomains.CharacterKey, character, Token));
        Assert.True(Shaky(fixture, work.Id, WorkDomains.PlotKey, plot));
    }

    private static JsonElement Related(params string[] targets)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (string target in targets)
            {
                writer.WriteStartObject();
                writer.WriteString("Target", target);
                writer.WriteString("Type", "认识");
                writer.WriteString("Emotion", string.Empty);
                writer.WriteString("Note", string.Empty);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static bool Shaky(WorksFixture fixture, string workId, string domainKey, string entryId)
    {
        return fixture.Storage
            .Entries(workId, domainKey)
            .First(entry => entry.Id == entryId)
            .Shaky;
    }

    private static async Task<string> EntryAsync(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string title,
        Dictionary<string, JsonElement> fields)
    {
        string category = WorkCategories.Fixed(domainKey)[0].Key;

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(workId, domainKey, null, category, Token))!;

        await fixture.Entries.WriteAsync(workId, domainKey, entry.Id, fields, title, category, Token);

        return entry.Id;
    }
}
