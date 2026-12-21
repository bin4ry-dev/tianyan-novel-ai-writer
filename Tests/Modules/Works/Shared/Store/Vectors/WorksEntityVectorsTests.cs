using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksEntityVectorsTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEntryEncodedAcrossAModelChangeIsNotPublished(bool many)
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");
        fixture.Embeddings.AfterEncode = _ => fixture.Embeddings.Reroute(new WorkEmbeddingStamp("另一个模型", 256));
        int written = many
            ? await fixture.EntityVectors.IndexManyAsync(work.Id, WorkDomains.CharacterKey, [id], Token)
            : await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token) ? 1 : 0;
        Assert.Equal(0, written);
        Assert.Equal(0, fixture.EntityVectors.Count(work.Id));
        Assert.False(File.Exists(fixture.Layout.EntityVectorFile(work.Id, WorkDomains.CharacterKey)));
    }

    [Fact]
    public async Task AnEntrySavedAcrossAModelChangeKeepsItsOriginalStampAndIsNotCachedAsCurrent()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");
        string path = fixture.Layout.EntityVectorFile(work.Id, WorkDomains.CharacterKey);
        string original = fixture.Embeddings.Stamp.Text;
        fixture.Store.AfterWrite = written =>
        {
            if (written == path)
            {
                fixture.Embeddings.Reroute(new WorkEmbeddingStamp("另一个模型", 256));
            }
        };
        Assert.False(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.Equal(0, fixture.EntityVectors.Count(work.Id));
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(original, file.RootElement.GetProperty("Stamp").GetString());
    }

    [Fact]
    public async Task ReadersRacingAnIndexRebuildNeverLoseAnEntryOrSeeAHalfEditedList()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        List<string> characters = [];

        for (int index = 0; index < 16; index++)
        {
            characters.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.CharacterKey,
                null,
                null,
                Token))!.Id);
        }

        foreach (string domainKey in WorkEntityProjection.Domains)
        {
            _ = fixture.Storage.Entries(work.Id, domainKey);
        }

        WorkEntityVectors vectors = new(fixture.Storage, fixture.Embeddings, fixture.Entries, new JsonStore());
        float[] query = fixture.Embeddings.Encode("剑宗弃徒");
        int wanted = characters.Count;

        using CancellationTokenSource stop = new();

        void Read()
        {
            while (!stop.IsCancellationRequested)
            {
                vectors.Forget();
                _ = vectors.Count(work.Id);
                _ = vectors.Search(work.Id, WorkDomains.CharacterKey, query, wanted);
                _ = vectors.Absent(work.Id);
            }
        }

        Task[] readers = [.. Enumerable.Range(0, 3).Select(_ => Task.Run(Read))];

        foreach (string characterId in characters)
        {
            Assert.True(vectors.Replace(
                work.Id,
                WorkDomains.CharacterKey,
                characterId,
                fixture.Embeddings.Encode("剑宗弃徒" + characterId)));
        }

        stop.Cancel();

        await Task.WhenAll(readers);

        vectors.Forget();

        Assert.Equal(wanted, vectors.Count(work.Id));
        Assert.DoesNotContain(vectors.Absent(work.Id), entry => entry.Domain == WorkDomains.CharacterKey);
    }

    [Fact]
    public void TheProjectionKeepsBodyFieldsAndLeavesReferenceIdsOut()
    {
        Dictionary<string, JsonElement> fields = Fields("""
            {
              "Identity": "剑宗弃徒",
              "Personality": "外冷内热，一心复仇",
              "Want": "夺回师门",
              "Relations": [{ "Target": "Character-0002", "Type": "师兄", "Emotion": "敌对" }]
            }
            """);

        string text = WorkEntityProjection.Text(WorkDomains.CharacterKey, "沈青山", fields);

        Assert.Contains("沈青山", text, StringComparison.Ordinal);
        Assert.Contains("剑宗弃徒", text, StringComparison.Ordinal);
        Assert.Contains("一心复仇", text, StringComparison.Ordinal);
        Assert.Contains("师兄", text, StringComparison.Ordinal);
        Assert.Contains("敌对", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Character-0002", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTheFiveDesignDomainsAreProjected()
    {
        Assert.True(WorkEntityProjection.Covers(WorkDomains.WorldKey));
        Assert.True(WorkEntityProjection.Covers(WorkDomains.CharacterKey));
        Assert.True(WorkEntityProjection.Covers(WorkDomains.FactionKey));
        Assert.True(WorkEntityProjection.Covers(WorkDomains.PlaceKey));
        Assert.True(WorkEntityProjection.Covers(WorkDomains.PlotKey));

        Assert.False(WorkEntityProjection.Covers(WorkDomains.OutlineKey));
        Assert.False(WorkEntityProjection.Covers(WorkDomains.ChapterKey));
        Assert.False(WorkEntityProjection.Covers(WorkDomains.MaterialKey));
    }

    [Fact]
    public async Task IndexingACharacterPutsOneVectorUnderTheCacheRoot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.Equal(1, fixture.EntityVectors.Count(work.Id));
        Assert.True(File.Exists(fixture.Layout.EntityVectorFile(work.Id, WorkDomains.CharacterKey)));
        Assert.StartsWith(
            fixture.Layout.CacheRoot,
            fixture.Layout.IndexDirectory(work.Id),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADomainOutsideTheFiveIsNeverIndexed()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        WorkIndexEntry outline = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.OutlineKey,
            null,
            null,
            Token))!;

        Assert.False(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.OutlineKey, outline.Id, Token));
        Assert.Equal(0, fixture.EntityVectors.Count(work.Id));
    }

    [Fact]
    public async Task TheSearchPutsTheCharacterWhoMatchesTheQueryOnTopAndCanExcludeSelf()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string swordsman = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热，一心复仇夺回师门");
        string merchant = await CharacterAsync(fixture, work.Id, "周半城", "行商富贾", "圆滑世故，逐利而行");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, swordsman, Token));
        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, merchant, Token));

        float[] query = fixture.Embeddings.Encode("剑宗弃徒一心复仇夺回师门");

        IReadOnlyList<WorkEntityHit> hits = fixture.EntityVectors.Search(work.Id, WorkDomains.CharacterKey, query, 2);

        Assert.Equal(swordsman, hits[0].Entry);
        Assert.All(hits, hit => Assert.Equal(WorkDomains.CharacterKey, hit.Domain));

        IReadOnlyList<WorkEntityHit> others = fixture.EntityVectors.Search(
            work.Id,
            WorkDomains.CharacterKey,
            query,
            5,
            swordsman);

        Assert.DoesNotContain(others, hit => string.Equals(hit.Entry, swordsman, StringComparison.Ordinal));
    }

    [Fact]
    public async Task NearestReadsOffTheTopSearchScoreAndIsZeroWhenEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        float[] query = fixture.Embeddings.Encode("任何查询");

        Assert.Equal(0f, fixture.EntityVectors.Nearest(work.Id, WorkDomains.CharacterKey, query));

        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));

        float viaSearch = fixture.EntityVectors.Search(work.Id, WorkDomains.CharacterKey, query, 1)[0].Score;
        float viaNearest = fixture.EntityVectors.Nearest(work.Id, WorkDomains.CharacterKey, query);

        Assert.Equal(viaSearch, viaNearest);
    }

    [Fact]
    public async Task ErasingTakesTheEntryOutOfTheIndex()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.True(fixture.EntityVectors.Erase(work.Id, WorkDomains.CharacterKey, id));
        Assert.Equal(0, fixture.EntityVectors.Count(work.Id));
        Assert.False(fixture.EntityVectors.Erase(work.Id, WorkDomains.CharacterKey, id));
    }

    [Fact]
    public async Task BuildingTheIndexFillsExactlyTheEntriesThatHadNoneAndReportsProgress()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string first = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");
        string second = await CharacterAsync(fixture, work.Id, "周半城", "行商富贾", "圆滑世故");

        Assert.Equal(
            [new WorkEntityRef(WorkDomains.CharacterKey, first), new WorkEntityRef(WorkDomains.CharacterKey, second)],
            fixture.EntityVectors.Absent(work.Id));

        List<WorkVectorProgress> beats = [];

        Assert.Equal(2, await fixture.EntityVectors.RefillAsync(work.Id, new Beats(beats.Add), Token));
        Assert.Equal(new WorkVectorProgress(0, 2), beats[0]);
        Assert.Equal(new WorkVectorProgress(2, 2), beats[^1]);
        Assert.Empty(fixture.EntityVectors.Absent(work.Id));
        Assert.Equal(2, fixture.EntityVectors.Count(work.Id));
        Assert.Equal(0, await fixture.EntityVectors.RefillAsync(work.Id, null, Token));
    }

    [Fact]
    public async Task WithoutAModelNothingIsWrittenAndNothingIsClaimedToBeMissing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        WorkEntityVectors blind = new(fixture.Storage, new WorkEmbeddingsAbsent(), fixture.Entries, fixture.Store);

        Assert.False(await blind.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.Empty(blind.Absent(work.Id));
        Assert.Equal(0, blind.Count(work.Id));
    }

    [Fact]
    public async Task AnIndexWrittenByAnotherModelIsTreatedAsEmpty()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.Equal(1, fixture.EntityVectors.Count(work.Id));

        WorkEntityVectors swapped = new(
            fixture.Storage,
            new FixedEmbeddings("另一个模型"),
            fixture.Entries,
            fixture.Store);

        Assert.Equal(0, swapped.Count(work.Id));
        Assert.Equal([new WorkEntityRef(WorkDomains.CharacterKey, id)], swapped.Absent(work.Id));
    }

    [Fact]
    public async Task RemovingACharacterTakesItsVectorAlong()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string id = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热");

        Assert.True(await fixture.EntityVectors.IndexAsync(work.Id, WorkDomains.CharacterKey, id, Token));
        Assert.Equal(1, fixture.EntityVectors.Count(work.Id));

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.CharacterKey, id, Token));

        Assert.Equal(0, fixture.EntityVectors.Count(work.Id));
    }

    [Fact]
    public async Task TheDomainAgentSearchReturnsTheRelevantEntryAndIsEmptyForUnsearchableDomains()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);
        string swordsman = await CharacterAsync(fixture, work.Id, "沈青山", "剑宗弃徒", "外冷内热，一心复仇夺回师门");
        await CharacterAsync(fixture, work.Id, "周半城", "行商富贾", "圆滑世故，逐利而行");

        await fixture.EntityVectors.RefillAsync(work.Id, null, Token);

        WorkDomainAgent character = fixture.Domain(WorkDomains.CharacterKey);

        Assert.True(character.Searchable);

        IReadOnlyList<AgentEntryRef> hits = await character.SearchAsync(
            work.Id,
            "剑宗弃徒一心复仇夺回师门",
            5,
            Token);

        Assert.Equal(swordsman, hits[0].EntryId);
        Assert.Equal(WorkDomains.CharacterKey, hits[0].DomainKey);

        WorkDomainAgent outline = fixture.Domain(WorkDomains.OutlineKey);

        Assert.False(outline.Searchable);
        Assert.Empty(await outline.SearchAsync(work.Id, "任意查询", 5, Token));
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

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal)
        {
            ["Identity"] = WorkPlaceholders.Word(identity),
            ["Personality"] = WorkPlaceholders.Word(personality)
        };

        await fixture.Entries.WriteAsync(workId, WorkDomains.CharacterKey, entry.Id, fields, title, category, Token);

        return entry.Id;
    }

    private static Dictionary<string, JsonElement> Fields(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach (JsonProperty property in document.RootElement.EnumerateObject())
        {
            fields[property.Name] = property.Value.Clone();
        }

        return fields;
    }

    private sealed class Beats : IProgress<WorkVectorProgress>
    {
        private readonly Action<WorkVectorProgress> _report;

        public Beats(Action<WorkVectorProgress> report)
        {
            _report = report;
        }

        public void Report(WorkVectorProgress value)
        {
            _report(value);
        }
    }
}
