using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksReferencesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task UnderTheCeilingEveryUpstreamEntryIsGivenAndNothingRemains()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        for (int index = 0; index < 3; index++)
        {
            fixture.Structure.Declare(work.Id, WorkDomains.MaterialKey, $"素材{index}");
        }

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup material = references
            .Upstream(work.Id, WorkDomains.WorldKey, string.Empty, [])
            .Single(group => group.DomainKey == WorkDomains.MaterialKey);

        Assert.Equal(3, material.Items.Count);
        Assert.Equal(0, material.Remaining);
    }

    [Fact]
    public async Task TheProseWindowListsOnlyTheChaptersUpToThisOneInReadingOrderAndTheirBlueprints()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        List<string> chapters = [];
        List<string> volumes = [];

        for (int volume = 0; volume < 2; volume++)
        {
            volumes.Add((await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token))!.Id);

            for (int index = 0; index < 30; index++)
            {
                chapters.Add((await fixture.Structure.CreateAsync(
                    work.Id,
                    WorkDomains.ChapterKey,
                    volumes[volume],
                    null,
                    Token))!.Id);
            }
        }

        string early = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.BlueprintKey, volumes[0], null, Token))!.Id;
        string late = (await fixture.Structure.CreateAsync(work.Id, WorkDomains.BlueprintKey, volumes[0], null, Token))!.Id;

        List<WorkPackageRow> blueprints =
        [
            Planned(early, chapters[2]),
            Planned(late, chapters[9])
        ];

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        IReadOnlyList<WorkReferenceGroup> fifth = references.Upto(
            work.Id,
            WorkDomains.ManuscriptKey,
            chapters[4],
            blueprints,
            string.Empty,
            []);

        Assert.Equal(chapters.Take(5), Ids(fifth, WorkDomains.ChapterKey));
        Assert.Equal([early], Ids(fifth, WorkDomains.BlueprintKey));
        Assert.Single(fifth, group => group.DomainKey == WorkDomains.OutlineKey);

        IReadOnlyList<WorkReferenceGroup> fiftieth = references.Upto(
            work.Id,
            WorkDomains.ManuscriptKey,
            chapters[49],
            blueprints,
            string.Empty,
            []);

        WorkReferenceGroup listed = Assert.Single(fiftieth, group => group.DomainKey == WorkDomains.ChapterKey);

        Assert.Equal(chapters.Skip(50 - WorkLedgerThresholds.ReferenceCeiling).Take(WorkLedgerThresholds.ReferenceCeiling), Ids(fiftieth, WorkDomains.ChapterKey));
        Assert.Equal(50 - WorkLedgerThresholds.ReferenceCeiling, listed.Remaining);
        Assert.Equal([early, late], Ids(fiftieth, WorkDomains.BlueprintKey));
    }

    private static WorkPackageRow Planned(string blueprintId, string chapterId)
    {
        WorkPackageRow row = new() { Id = blueprintId, Name = blueprintId };

        row.Fields[WorkEntries.BlueprintChapterField] = chapterId;

        return row;
    }

    private static IReadOnlyList<string> Ids(IReadOnlyList<WorkReferenceGroup> groups, string domainKey)
    {
        return [.. groups.Single(group => group.DomainKey == domainKey).Items.Select(item => item.Id)];
    }

    [Fact]
    public async Task OverTheCeilingItIsCappedAndTheRemainderIsReported()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        int seeded = WorkLedgerThresholds.ReferenceCeiling + 5;

        for (int index = 0; index < seeded; index++)
        {
            fixture.Structure.Declare(work.Id, WorkDomains.MaterialKey, $"素材{index}");
        }

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup material = references
            .Upstream(work.Id, WorkDomains.WorldKey, string.Empty, [])
            .Single(group => group.DomainKey == WorkDomains.MaterialKey);

        Assert.Equal(WorkLedgerThresholds.ReferenceCeiling, material.Items.Count);
        Assert.Equal(5, material.Remaining);
    }

    [Fact]
    public async Task OverTheCeilingTheQueryRelevantEntryIsKept()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        for (int index = 0; index < WorkLedgerThresholds.ReferenceCeiling + 10; index++)
        {
            fixture.Structure.Declare(work.Id, WorkDomains.MaterialKey, $"条目{index}");
        }

        fixture.Structure.Declare(work.Id, WorkDomains.MaterialKey, "寒冰剑诀秘典");

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup material = references
            .Upstream(work.Id, WorkDomains.WorldKey, "寒冰剑诀", [])
            .Single(group => group.DomainKey == WorkDomains.MaterialKey);

        Assert.Equal(WorkLedgerThresholds.ReferenceCeiling, material.Items.Count);
        Assert.Contains(material.Items, item => item.Title == "寒冰剑诀秘典");
    }

    [Fact]
    public async Task SiblingsExcludeTheEntryBeingEdited()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry first = fixture.Structure.Declare(work.Id, WorkDomains.WorldKey, "体系甲")!;
        fixture.Structure.Declare(work.Id, WorkDomains.WorldKey, "体系乙");

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup siblings = references.Siblings(work.Id, WorkDomains.WorldKey, string.Empty, [], first.Id);

        Assert.Equal(WorkDomains.WorldKey, siblings.DomainKey);
        Assert.DoesNotContain(siblings.Items, item => item.Id == first.Id);
        Assert.Single(siblings.Items);
    }

    [Fact]
    public async Task OverTheCeilingTheVectorRelevantSiblingIsKept()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        for (int index = 0; index < WorkLedgerThresholds.ReferenceCeiling + 10; index++)
        {
            await CharacterAsync(fixture, work.Id, $"路人{index}", "市井杂役", "随波逐流");
        }

        string target = await CharacterAsync(fixture, work.Id, "寒霜剑客", "御剑宗首席", "心志如寒冰，一剑断情");

        await fixture.EntityVectors.RefillAsync(work.Id, null, Token);

        float[] query = fixture.Embeddings.Encode("心志如寒冰一剑断情的御剑宗首席");

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup siblings = references.Siblings(
            work.Id,
            WorkDomains.CharacterKey,
            "寒霜剑客",
            query,
            null);

        Assert.Equal(WorkLedgerThresholds.ReferenceCeiling, siblings.Items.Count);
        Assert.Contains(siblings.Items, item => item.Id == target);
    }

    [Fact]
    public async Task WithoutAVectorTheSiblingRankingFallsBackToLexical()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        for (int index = 0; index < WorkLedgerThresholds.ReferenceCeiling + 3; index++)
        {
            fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, $"路人{index}");
        }

        fixture.Structure.Declare(work.Id, WorkDomains.CharacterKey, "寒冰剑客甲");

        WorkReferences references = new(fixture.Storage, fixture.EntityVectors, fixture.Entries);

        WorkReferenceGroup siblings = references.Siblings(
            work.Id,
            WorkDomains.CharacterKey,
            "寒冰剑客",
            [],
            null);

        Assert.Equal(WorkLedgerThresholds.ReferenceCeiling, siblings.Items.Count);
        Assert.Contains(siblings.Items, item => item.Title == "寒冰剑客甲");
    }

    private static async Task<string> CharacterAsync(
        WorksFixture fixture,
        string workId,
        string title,
        string identity,
        string personality)
    {
        string category = WorkCategories.Fixed(WorkDomains.CharacterKey)[0].Key;

        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            category,
            Token))!;

        Dictionary<string, JsonElement> fields = new(System.StringComparer.Ordinal)
        {
            ["Identity"] = WorkPlaceholders.Word(identity),
            ["Personality"] = WorkPlaceholders.Word(personality)
        };

        await fixture.Entries.WriteAsync(workId, WorkDomains.CharacterKey, entry.Id, fields, title, category, Token);

        return entry.Id;
    }
}
