using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksRemoveToolTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheDeleteToolTakesTheEntryAndItsContentFileWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlaceKey,
            token: Token))!;

        string path = fixture.Layout.EntryFile(work.Id, WorkDomains.PlaceKey, place.Id);

        WorkRemoveTool tool = Tool(fixture);

        Assert.False(tool.IsReadOnly);
        Assert.Equal(WorkRemoveTool.ToolName, tool.Name);

        string result = await tool.InvokeAsync(
            work.Id,
            Args(WorkDomains.PlaceKey, place.Id),
            Token);

        Assert.Contains(place.Title, result);
        Assert.False(File.Exists(path));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey));
    }

    [Fact]
    public async Task DeletingAVolumeReportsWhatWentWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Manuscript.TryWriteAsync(work.Id, chapter.Id, "一二三四五", Token);

        string result = await Tool(fixture).InvokeAsync(
            work.Id,
            Args(WorkDomains.VolumeKey, volume.Id),
            Token);

        Assert.Contains(volume.Title, result);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey));
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey));
        Assert.False(File.Exists(fixture.Layout.ManuscriptFile(work.Id, chapter.Id)));
    }

    [Fact]
    public async Task AnEntryThatIsNotThereLeavesTheIndexAlone()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlaceKey,
            token: Token))!;

        WorkRemoveTool tool = Tool(fixture);

        Assert.Equal(
            WorksText.StatusDeleteMissing(
                WorkDomains.Find(WorkDomains.PlaceKey)!.Name,
                "Place-9999"),
            await tool.InvokeAsync(work.Id, Args(WorkDomains.PlaceKey, "Place-9999"), Token));

        Assert.Equal(
            WorksText.StatusDeleteBadDomain,
            await tool.InvokeAsync(work.Id, Args(WorkDomains.ManuscriptKey, place.Id), Token));

        Assert.Equal(
            WorksText.StatusDeleteBadArguments,
            await tool.InvokeAsync(work.Id, Args(string.Empty, string.Empty), Token));

        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.PlaceKey));
    }

    [Fact]
    public void TheSchemaOnlyOffersDomainsThatHoldEntries()
    {
        using WorksFixture fixture = new();

        JsonElement schema = Tool(fixture).JsonSchema;

        JsonElement keys = schema
            .GetProperty("properties")
            .GetProperty(WorkArguments.Domain)
            .GetProperty("enum");

        Assert.Equal(WorkDomains.Indexed.Count, keys.GetArrayLength());

        foreach (JsonElement key in keys.EnumerateArray())
        {
            Assert.True(WorkDomains.Find(key.GetString())!.HasIndex);
        }

        Assert.NotEmpty(Tool(fixture).Preview(Args(WorkDomains.PlaceKey, "Place-0001")));
    }

    [Fact]
    public async Task DeletingAReferencedEntryReportsWhoWasPointingAtIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = Parse($"[\"{character.Id}\"]")
            },
            null,
            null,
            Token);

        IReadOnlyList<WorkReferrer> referrers = await fixture.Removals.ReferrersAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            Token);

        WorkReferrer only = Assert.Single(referrers);

        Assert.Equal(WorkDomains.ChapterKey, only.DomainKey);
        Assert.Equal(chapter.Id, only.EntryId);
        Assert.NotEmpty(only.Fields);

        string result = await Tool(fixture).InvokeAsync(
            work.Id,
            Args(WorkDomains.CharacterKey, character.Id),
            Token);

        Assert.Contains(character.Title, result);
        Assert.Contains(chapter.Title, result);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.CharacterKey));

        Assert.True(fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Single().Shaky);
        Assert.Contains(fixture.Revisions.Pending(work.Id), stale => stale.EntryId == chapter.Id);
    }

    [Fact]
    public async Task AReferenceBuriedInATableRowStillCounts()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["CharacterChanges"] = Parse(
                    $"[{{\"Character\":\"{character.Id}\",\"Change\":\"破境\"}}]")
            },
            null,
            null,
            Token);

        WorkReferrer only = Assert.Single(await fixture.Removals.ReferrersAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            Token));

        Assert.Equal(chapter.Id, only.EntryId);
    }

    [Fact]
    public async Task AnEntryNobodyPointsAtComesBackWithAnEmptyReferrerList()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        Assert.Empty(await fixture.Removals.ReferrersAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            Token));

        Assert.Equal(
            WorksText.SummaryDeleteEntry(
                WorkDomains.Find(WorkDomains.CharacterKey)!.Name,
                character.Title),
            await Tool(fixture).InvokeAsync(
                work.Id,
                Args(WorkDomains.CharacterKey, character.Id),
                Token));
    }

    [Fact]
    public async Task DeletingAnEntryMopsTheDanglingIdOutOfEveryFieldThatHeldIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry doomed = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry kept = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            token: Token))!;

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = Parse($"[\"{doomed.Id}\",\"{kept.Id}\"]"),
                ["CharacterChanges"] = Parse(
                    $"[{{\"Character\":\"{doomed.Id}\",\"Change\":\"破境\"}}]")
            },
            null,
            null,
            Token);

        string result = await Tool(fixture).InvokeAsync(
            work.Id,
            Args(WorkDomains.CharacterKey, doomed.Id),
            Token);

        Assert.Contains(chapter.Title, result);

        IReadOnlyDictionary<string, JsonElement> after = await fixture.Entries.ReadAsync(
            work.Id,
            WorkDomains.ChapterKey,
            chapter.Id,
            Token);

        Assert.DoesNotContain(doomed.Id, after["Characters"].GetRawText(), StringComparison.Ordinal);
        Assert.Contains(kept.Id, after["Characters"].GetRawText(), StringComparison.Ordinal);

        string changes = after["CharacterChanges"].GetRawText();

        Assert.DoesNotContain(doomed.Id, changes, StringComparison.Ordinal);
        Assert.Contains("破境", changes, StringComparison.Ordinal);

        Assert.Empty(await fixture.Removals.ReferrersAsync(
            work.Id,
            WorkDomains.CharacterKey,
            doomed.Id,
            Token));
    }

    [Fact]
    public async Task DeletingAVolumeAlsoMopsReferencesToTheChaptersItTookWithIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            token: Token))!;

        WorkIndexEntry other = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            token: Token))!;

        WorkIndexEntry blueprint = new() { Id = "Blueprint-9000", ParentId = other.Id, ChapterId = chapter.Id };
        fixture.Storage.Mutate(work.Id, WorkDomains.BlueprintKey, rows =>
        {
            rows.Add(blueprint);

            return true;
        });

        await Tool(fixture).InvokeAsync(work.Id, Args(WorkDomains.VolumeKey, volume.Id), Token);

        Assert.DoesNotContain(fixture.Storage.Entries(work.Id, WorkDomains.BlueprintKey), row => row.Id == blueprint.Id);
    }

    [Fact]
    public async Task ASuccessfulDeleteAsksTheTreeToRefreshAndAFailedOneDoesNot()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry place = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.PlaceKey,
            token: Token))!;

        List<string> touched = [];

        using IDisposable subscription = fixture.Scope.OnTouched(touched.Add);

        WorkRemoveTool tool = Tool(fixture);

        await tool.InvokeAsync(work.Id, Args(WorkDomains.PlaceKey, "Place-9999"), Token);

        Assert.Empty(touched);

        await tool.InvokeAsync(work.Id, Args(WorkDomains.PlaceKey, place.Id), Token);

        Assert.Equal([work.Id], touched);
    }

    private static WorkRemoveTool Tool(WorksFixture fixture)
    {
        return new WorkRemoveTool(
            fixture.Storage,
            fixture.Removals,
            fixture.Revisions,
            fixture.Scope,
            new RecordingLogger<WorkRemoveTool>());
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }

    private static JsonElement Args(string domainKey, string entryId)
    {
        using JsonDocument document = JsonDocument.Parse(
            $"{{\"{WorkArguments.Domain}\":\"{domainKey}\",\"{WorkArguments.Entry}\":\"{entryId}\"}}");

        return document.RootElement.Clone();
    }
}
