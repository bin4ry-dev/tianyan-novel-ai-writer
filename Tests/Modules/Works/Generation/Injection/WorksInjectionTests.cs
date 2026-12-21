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

public class WorksInjectionTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheUpstreamAccumulationReachesTheSubAgentAsIdsAndTitles()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.MaterialKey, "本书素材");
        await Entry(fixture, work.Id, WorkDomains.WorldKey, "灵脉体系");

        AgentPreparation prepared = await PrepareFull(fixture, work.Id, WorkDomains.CharacterKey);

        JsonElement upstream = Roster(prepared);

        Assert.Equal(
            [WorkDomains.MaterialKey, WorkDomains.WorldKey],
            upstream.EnumerateObject().Select(property => property.Name));

        Assert.Equal(
            "本书素材",
            upstream.GetProperty(WorkDomains.MaterialKey)[0].GetProperty("title").GetString());

        Assert.StartsWith(
            WorkDomains.WorldKey,
            upstream.GetProperty(WorkDomains.WorldKey)[0].GetProperty("id").GetString(),
            StringComparison.Ordinal);

        Assert.False(upstream.TryGetProperty(WorkDomains.AnalysisKey, out _));
    }

    [Fact]
    public async Task TheUpstreamRosterIsCappedOnceItGrowsPastTheCeiling()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        for (int index = 0; index < WorkLedgerThresholds.ReferenceCeiling + 6; index++)
        {
            await Entry(fixture, work.Id, WorkDomains.WorldKey, $"体系{index}");
        }

        AgentPreparation prepared = await PrepareFull(fixture, work.Id, WorkDomains.CharacterKey);

        JsonElement upstream = Roster(prepared);

        Assert.Equal(
            WorkLedgerThresholds.ReferenceCeiling,
            upstream.GetProperty(WorkDomains.WorldKey).GetArrayLength());
    }

    [Fact]
    public async Task TheOwnDomainSiblingsAreInjectedUnderTheDomainsOwnKey()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "林昭");
        await Entry(fixture, work.Id, WorkDomains.CharacterKey, "沈砚");

        AgentPreparation prepared = await PrepareFull(fixture, work.Id, WorkDomains.CharacterKey);

        JsonElement upstream = Roster(prepared);

        Assert.Equal(2, upstream.GetProperty(WorkDomains.CharacterKey).GetArrayLength());
    }

    [Fact]
    public async Task TheStructuredRequestKeepsScalarsAsJsonAndLiftsReferencesIntoTheInjection()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.MaterialKey, "本书素材");

        AgentPreparation prepared = await PrepareFull(fixture, work.Id, WorkDomains.CharacterKey);

        string request = fixture.Domain(WorkDomains.CharacterKey).ComposeRequest(prepared.Call.Arguments);

        Assert.DoesNotContain("<references>", request, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "\"" + WorkArguments.Upstream + "\"",
            request,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"" + WorkArguments.Query + "\"",
            request,
            StringComparison.Ordinal);

        Assert.Contains("<references>", prepared.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains(WorkDomains.MaterialKey, prepared.Injection.Baseline, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheStructuredRequestLiftsStructureAndSlotsIntoThePlanTag()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.ChapterKey, volume.Id);

        string request = fixture.Domain(WorkDomains.ChapterKey).ComposeRequest(prepared.Arguments);

        Assert.Contains("<plan>", request, StringComparison.Ordinal);
        Assert.Contains(WorkArguments.Structure, request, StringComparison.Ordinal);
        Assert.Contains(WorkArguments.Slots, request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheManuscriptRequestCarriesNoPlanTagSoItNeverCollidesWithTheBaselinePlan()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        AgentPreparation prepared = await Prepared(fixture, work.Id, chapter.Id);

        string request = fixture.Domain(WorkDomains.ManuscriptKey).ComposeRequest(prepared.Call.Arguments);

        Assert.DoesNotContain("<plan>", request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheManuscriptRosterRidesTheInjectionSoTheRequestThatEntersHistoryCarriesNone()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        AgentPreparation prepared = await Prepared(fixture, work.Id, chapter.Id);

        string request = fixture.Domain(WorkDomains.ManuscriptKey).ComposeRequest(prepared.Call.Arguments);

        Assert.DoesNotContain("<references>", request, StringComparison.Ordinal);
        Assert.False(prepared.Call.Arguments.TryGetProperty(WorkArguments.Upstream, out _));

        string baseline = prepared.Injection.Baseline;

        Assert.StartsWith("<constraints>", baseline, StringComparison.Ordinal);

        const string Open = "<references>\n";
        const string Close = "\n</references>";

        int start = baseline.IndexOf(Open, StringComparison.Ordinal);
        int end = baseline.IndexOf(Close, StringComparison.Ordinal);

        Assert.True(start >= 0 && end > start, "正文域的注入里没有 references 段");
        Assert.Equal(start, baseline.LastIndexOf(Open, StringComparison.Ordinal));

        using JsonDocument roster = JsonDocument.Parse(baseline[(start + Open.Length)..end]);

        Assert.Equal(
            chapter.Id,
            Assert.Single(roster.RootElement.GetProperty(WorkDomains.ChapterKey).EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task TheOutlineCallCarriesTheAllocationTheCodeWorkedOutFromThePlots()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Plots(fixture, work.Id, 12);

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.OutlineKey);

        JsonElement structure = prepared.Arguments.GetProperty(WorkArguments.Structure);

        Assert.True(structure.GetProperty("totalVolumes").GetInt32() > 0);
        Assert.True(structure.GetProperty("totalChapters").GetInt32() > 0);
        Assert.NotEmpty(structure.GetProperty("volumes").EnumerateArray());
        Assert.Equal(1, prepared.Batch);
    }

    [Fact]
    public async Task WithoutAnyPlotTheOutlineGetsNoStructureAndSaysSo()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.OutlineKey);

        Assert.False(prepared.Arguments.TryGetProperty(WorkArguments.Structure, out _));
    }

    [Fact]
    public async Task TheVolumeBatchIsExactlyHowManyVolumesTheCodeWorkedOut()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.VolumeKey);

        Assert.Equal(plan.TotalVolumes, prepared.Batch);
        Assert.Equal(
            plan.TotalVolumes,
            prepared.Arguments.GetProperty(WorkArguments.Batch).GetInt32());
    }

    [Fact]
    public async Task TheChapterSlotsAreTheNumbersThatVolumeStillNeeds()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        AgentDomainCall prepared = await Prepare(
            fixture,
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id);

        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(prepared.Arguments);

        Assert.Equal(WorkAgentDomains.Many, slots.Count);
        Assert.Equal(WorkAgentDomains.Many, prepared.Batch);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], slots.Select(slot => slot.Index));
        Assert.Equal(plan.Volumes[0].StartChapter, slots[0].ChapterNumber);
        Assert.Equal(plan.Volumes[0].StartChapter + 7, slots[7].ChapterNumber);

        JsonElement row = prepared.Arguments.GetProperty(WorkArguments.VolumeRow);

        Assert.Equal(1, row.GetProperty("number").GetInt32());
        Assert.Equal(plan.Volumes[0].EndChapter, row.GetProperty("endChapter").GetInt32());
    }

    [Fact]
    public async Task TheBlueprintSlotsPointAtTheChaptersThatHaveNoBlueprintYet()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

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

        AgentDomainCall prepared = await Prepare(
            fixture,
            work.Id,
            WorkDomains.BlueprintKey,
            volume.Id);

        WorkSlot slot = Assert.Single(WorkInjection.Slots(prepared.Arguments));

        Assert.Equal(chapter.Id, slot.EntryId);
        Assert.Equal(1, prepared.Batch);
    }

    [Fact]
    public async Task AWritingDomainWithoutItsPrerequisitesIsStoppedAndSaysWhichOnesAreMissing()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomainCall outline = await Prepare(fixture, work.Id, WorkDomains.OutlineKey);
        string notice = AgentNoticeText(outline);

        Assert.Contains(fixture.Schemas.Describe(WorkDomains.PlotKey), notice, StringComparison.Ordinal);
        Assert.Contains(fixture.Schemas.Describe(WorkDomains.OutlineKey), notice, StringComparison.Ordinal);
        Assert.False(outline.Arguments.TryGetProperty(WorkArguments.Structure, out _));

        AgentDomainCall volume = await Prepare(fixture, work.Id, WorkDomains.VolumeKey);

        Assert.Contains(
            fixture.Schemas.Describe(WorkDomains.OutlineKey),
            AgentNoticeText(volume),
            StringComparison.Ordinal);

        WorkIndexEntry row = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        Assert.Contains(
            fixture.Schemas.Describe(WorkDomains.ChapterKey),
            AgentNoticeText(await Prepare(fixture, work.Id, WorkDomains.BlueprintKey, row.Id)),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASettingDomainWithNoUpstreamAtAllStillRunsOnWhatTheAuthorJustSaid()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        foreach (string key in new[]
        {
            WorkDomains.MaterialKey,
            WorkDomains.WorldKey,
            WorkDomains.CharacterKey,
            WorkDomains.FactionKey,
            WorkDomains.PlaceKey,
            WorkDomains.PlotKey
        })
        {
            Assert.Equal(string.Empty, AgentNoticeText(await Prepare(fixture, work.Id, key)));
        }
    }

    [Fact]
    public async Task AWritingDomainRunsOnceItsPrerequisitesAreOnDisk()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Plots(fixture, work.Id, 12);

        Assert.Equal(
            string.Empty,
            AgentNoticeText(await Prepare(fixture, work.Id, WorkDomains.OutlineKey)));
    }

    [Fact]
    public async Task ABatchDomainWithNoCountIsStoppedInsteadOfQuietlyProducingOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments((WorkArguments.Query, (object)"铺一批角色")),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Contains(
            fixture.Schemas.Describe(WorkDomains.CharacterKey),
            AgentNoticeText(asked),
            StringComparison.Ordinal);

        Assert.False(asked.Arguments.TryGetProperty(WorkArguments.Batch, out _));
    }

    [Fact]
    public async Task TheOutlineWithNoAskedLengthIsStoppedSoTheAgentGoesAndAsksTheAuthor()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.Library.CreateAsync(Token);

        await Plots(fixture, work.Id, 12);

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.OutlineKey)!,
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Arguments((WorkArguments.Query, (object)"写全书大纲"))
            },
            Token)).Call;

        Assert.Equal(fixture.Schemas.Notices.ScaleRequired, AgentNoticeText(asked));

        Assert.False(asked.Arguments.TryGetProperty(WorkArguments.Structure, out _));
    }

    [Fact]
    public async Task AnOutlineArgumentCannotOverrideTheConfirmedBookScale()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Plots(fixture, work.Id, 12);

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.OutlineKey)!,
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"写全书大纲，全书 90 章"),
                    (WorkArguments.TotalChapters, 90))
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(asked));

        JsonElement structure = asked.Arguments.GetProperty(WorkArguments.Structure);

        Assert.Equal(3000, structure.GetProperty("totalChapters").GetInt32());
        Assert.Equal(6, structure.GetProperty("totalVolumes").GetInt32());
    }

    [Fact]
    public async Task ProceedingWithoutALengthFallsBackToWhatThePlotsAddUpTo()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Plots(fixture, work.Id, 12);

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.OutlineKey)!,
            new AgentDomainCall(work.Id, WorkDomains.OutlineKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"写全书大纲，长度你定"),
                    (WorkArguments.Proceed, true))
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(asked));

        JsonElement structure = asked.Arguments.GetProperty(WorkArguments.Structure);

        Assert.True(structure.GetProperty("totalChapters").GetInt32() > 0);
        Assert.True(structure.GetProperty("totalVolumes").GetInt32() > 0);
    }

    [Fact]
    public async Task ACountOfOneGoesThroughAndSoDoesAnEditThatNamesTheEntryWithoutACount()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomainCall one = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"加一个角色"),
                    (WorkArguments.Count, 1)),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(one));
        Assert.Equal(1, one.Batch);

        AgentDomainCall edited = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"改这一条"),
                    (WorkArguments.Entry, "Character-0001")),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(edited));
        Assert.Equal(1, edited.Batch);
    }

    [Fact]
    public async Task TheAllottedDomainsAskWhenNoCountThenFillOnProceed()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.VolumeKey)!,
            new AgentDomainCall(work.Id, WorkDomains.VolumeKey)
            {
                Arguments = Arguments((WorkArguments.Query, (object)"把全书划分到各卷")),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(asked));

        AgentDomainCall filled = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.VolumeKey)!,
            new AgentDomainCall(work.Id, WorkDomains.VolumeKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"把全书划分到各卷"),
                    (WorkArguments.Proceed, true)),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(filled));
        Assert.Equal(plan.TotalVolumes, filled.Batch);
    }

    [Fact]
    public async Task AVolumeCallWithoutACountAsksOnlyForTheVolumesStillMissingAndStopsWhenNoneAre()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(
            fixture,
            work.Id,
            20,
            new WorkAllocationOptions { AskedChapters = 220, AskedVolumes = 2 });

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);

        AgentDomainCall rest = await Prepare(fixture, work.Id, WorkDomains.VolumeKey);

        Assert.Equal(string.Empty, AgentNoticeText(rest));
        Assert.Equal(plan.TotalVolumes - 1, rest.Batch);

        for (int built = 1; built < plan.TotalVolumes; built++)
        {
            await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);
        }

        AgentDomainCall full = await Prepare(fixture, work.Id, WorkDomains.VolumeKey);

        Assert.Equal(0, full.Batch);
        Assert.Equal(
            WorkGate.Say(fixture.Schemas.Notices.VolumesFull, plan.TotalVolumes, plan.TotalVolumes, 0),
            AgentNoticeText(full));
    }

    [Fact]
    public async Task AVolumeWhoseChapterBriefsAreAllThereIsStoppedWithoutCallingTheModel()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        for (int index = 0; index < plan.Volumes[0].Chapters; index++)
        {
            await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token);
        }

        AgentDomainCall full = await Prepare(fixture, work.Id, WorkDomains.ChapterKey, volume.Id);

        Assert.Equal(0, full.Batch);
        Assert.Empty(WorkInjection.Slots(full.Arguments));
        Assert.Equal(
            WorkGate.Say(
                fixture.Schemas.Notices.ScopeFull,
                fixture.Schemas.Describe(WorkDomains.ChapterKey),
                volume.Title),
            AgentNoticeText(full));
    }

    [Fact]
    public async Task EachChapterSlotCarriesThePlotThatOwnsItAndTheWriterKeepsIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        AgentPreparation prepared = await PrepareFull(fixture, work.Id, WorkDomains.ChapterKey, volume.Id);
        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(prepared.Call.Arguments);
        Dictionary<int, string> owners = WorkInjectionPlan.Owners(plan.Volumes[0]);

        Assert.All(slots, slot => Assert.Equal(
            owners.TryGetValue(slot.ChapterNumber, out string? plot) ? plot : string.Empty,
            slot.PlotId));
        Assert.NotEqual(string.Empty, slots[0].PlotId);

        using JsonDocument generated = JsonDocument.Parse("{\"entries\":[{\"index\":1,\"title\":\"开局\"}]}");

        AgentDomainCall written = await fixture.Domain(WorkDomains.ChapterKey).WriteAsync(
            prepared.Call with { Generated = generated.RootElement.Clone() },
            Token);

        string chapterId = Assert.Single(written.Entries).EntryId;

        Assert.Equal(
            slots[0].PlotId,
            fixture.Entries.Read(work.Id, WorkDomains.ChapterKey, chapterId)[WorkChapterFields.OwningPlotField]
                .GetString());
    }

    [Fact]
    public async Task ReplanningTheOutlineEditsTheOneTheVolumesReadInsteadOfAddingASecond()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        string standing = fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey)[0].Id;

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.OutlineKey);

        Assert.Equal(standing, prepared.Arguments.GetProperty(WorkArguments.Entry).GetString());

        AgentDomainCall written = await fixture.Domain(WorkDomains.OutlineKey).WriteAsync(
            prepared with { Generated = Arguments((WorkArguments.Title, (object)"重排后的大纲")) },
            Token);

        Assert.Equal(standing, Assert.Single(written.Entries).EntryId);
        Assert.Single(fixture.Storage.Entries(work.Id, WorkDomains.OutlineKey));
    }

    [Fact]
    public async Task AChapterCallWithConfirmedScaleUsesOnlyItsAvailablePositions()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        AgentDomainCall asked = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ChapterKey)
            {
                ScopeId = volume.Id,
                Arguments = Arguments((WorkArguments.Query, (object)"写几章")),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(string.Empty, AgentNoticeText(asked));
        Assert.Equal(WorkAgentDomains.Many, WorkInjection.Slots(asked.Arguments).Count);
    }

    [Fact]
    public async Task ABlueprintCallHonorsAnExplicitCountEvenWhenMoreChaptersLackOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        for (int number = 1; number <= 5; number++)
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
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(number)
                },
                token: Token);
        }

        AgentDomainCall prepared = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.BlueprintKey)!,
            new AgentDomainCall(work.Id, WorkDomains.BlueprintKey)
            {
                ScopeId = volume.Id,
                Arguments = Arguments(
                    (WorkArguments.Query, (object)"拆两章"),
                    (WorkArguments.Count, 2)),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(2, WorkInjection.Slots(prepared.Arguments).Count);
        Assert.Equal(2, prepared.Batch);
    }

    [Fact]
    public async Task AskingForOneEntryTurnsTheBatchBackIntoASingleWrite()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        AgentDomainCall prepared = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments((WorkArguments.Entry, "Character-0001")),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(1, prepared.Batch);
        Assert.Equal(1, prepared.Arguments.GetProperty(WorkArguments.Batch).GetInt32());
    }

    [Fact]
    public async Task AskingForOneChapterKeepsTheVolumeRowAndSkipsTheWholeVolumeSweep()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> chapters = [];

        for (int number = 1; number <= 12; number++)
        {
            WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!;

            chapters.Add(chapter.Id);

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapter.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(number)
                },
                token: Token);
        }

        fixture.Store.Reads.Clear();

        AgentDomainCall prepared = (await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ChapterKey)
            {
                ScopeId = volume.Id,
                Arguments = Arguments(
                    (WorkArguments.Query, "重写这一章"),
                    (WorkArguments.Entry, chapters[0])),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.Equal(1, prepared.Batch);
        Assert.Empty(WorkInjection.Slots(prepared.Arguments));
        Assert.True(prepared.Arguments.TryGetProperty(WorkArguments.VolumeRow, out _));
        Assert.True(prepared.Arguments.TryGetProperty(WorkArguments.Structure, out _));

        Assert.All(
            chapters,
            id => Assert.DoesNotContain(
                fixture.Layout.EntryFile(work.Id, WorkDomains.ChapterKey, id),
                fixture.Store.Reads));
    }

    [Fact]
    public void PreparingReadsTheEntryFilesOffTheCallingThread()
    {
        using WorksFixture fixture = new();

        WorkItem work = Blocking.Result(fixture.CreateAsync(Token));

        Blocking.Result(fixture.AllocateAsync(work.Id, 20, Token));

        WorkIndexEntry volume = Blocking.Result(fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        Blocking.Result(fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.ChapterKey,
            volume.Id,
            null,
            Token));

        foreach (string key in WorkAgentDomains.Requires(WorkDomains.ChapterKey))
        {
            _ = fixture.Storage.Entries(work.Id, key);
        }

        int caller = Environment.CurrentManagedThreadId;

        fixture.Store.ReadThreads.Clear();

        AgentDomainCall prepared = Blocking.Result(fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ChapterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ChapterKey)
            {
                ScopeId = volume.Id,
                Arguments = Arguments(
                    (WorkArguments.Query, "跑一轮"),
                    (WorkArguments.Proceed, true)),
                Batch = WorkAgentDomains.Many
            },
            Token)).Call;

        Assert.NotEmpty(WorkInjection.Slots(prepared.Arguments));
        Assert.NotEmpty(fixture.Store.ReadThreads);
        Assert.All(fixture.Store.ReadThreads, thread => Assert.NotEqual(caller, thread));
    }

    [Fact]
    public async Task AChapterAlreadyInTheLedgerIsStoppedButAnUnbookedOneGoesToReDeclare()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        await fixture.Manuscript.TryWriteAsync(work.Id, chapter.Id, "已经写过的正文", Token);

        fixture.Manuscript.Mark(work.Id, chapter.Id, WorkLedgerStanding.Booked);
        AgentPreparation booked = await Prepared(fixture, work.Id, chapter.Id);

        Assert.Contains(chapter.Id, AgentNoticeText(booked.Call), StringComparison.Ordinal);
        Assert.Equal(AgentInjection.None, booked.Injection);

        fixture.Manuscript.Mark(work.Id, chapter.Id, WorkLedgerStanding.Stale);

        AgentPreparation stale = await Prepared(fixture, work.Id, chapter.Id);

        Assert.Equal(string.Empty, AgentNoticeText(stale.Call));
        Assert.Contains("已经写过的正文", stale.Injection.Task, StringComparison.Ordinal);
        Assert.Contains(
            fixture.Schemas.Labels.TaskDeclare!,
            stale.Injection.Task,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutAnyPackageTheChapterIsRefusedAndAStalePackageSaysSomethingElse()
    {
        using WorksFixture fixture = new();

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

        string missing = AgentNoticeText((await Prepared(fixture, work.Id, chapter.Id)).Call);

        Assert.Contains(chapter.Id, missing, StringComparison.Ordinal);

        await fixture.PackAsync(work.Id, Token);

        Assert.Equal(string.Empty, AgentNoticeText((await Prepared(fixture, work.Id, chapter.Id)).Call));

        await fixture.Entries.WriteAsync(
            work.Id,
            WorkDomains.CharacterKey,
            character.Id,
            new Dictionary<string, System.Text.Json.JsonElement>(StringComparer.Ordinal)
            {
                ["HairColor"] = WorkPlaceholders.Word("黑")
            },
            null,
            null,
            Token);

        AgentPreparation asked = await Prepared(fixture, work.Id, chapter.Id);
        string stale = AgentNoticeText(asked.Call);

        Assert.Contains(chapter.Id, stale, StringComparison.Ordinal);
        Assert.NotEqual(missing, stale);
        Assert.Equal(AgentInjection.None, asked.Injection);
    }

    private static async Task<AgentPreparation> Prepared(WorksFixture fixture, string workId, string chapterId)
    {
        return await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(workId, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapterId,
                Arguments = Arguments((WorkArguments.Query, "再写一遍"))
            },
            Token);
    }

    [Fact]
    public async Task TheManuscriptInjectionCarriesTheLedgerAndTheTaskWhenNothingBlocksIt()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        WorkEntityRow prop = fixture.Entities.Append(
            work.Id,
            WorkLedger.PropKind,
            "玄铁剑",
            chapter.Id,
            WorkEntityOrigin.Declared);
        WorkLedgerEntry record = new() { Chapter = chapter.Id };

        record.Fields["Prop"] = WorkPlaceholders.Word(prop.Id);
        record.Fields["Status"] = WorkPlaceholders.Word("在鞘中");

        fixture.Ledger.Commit(
            work.Id,
            volume.Id,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.PropsKey] = [record]
            });

        AgentPreparation prepared = await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapter.Id,
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            },
            Token);

        Assert.Equal(string.Empty, AgentNoticeText(prepared.Call));
        Assert.Contains("玄铁剑", prepared.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("在鞘中", prepared.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains(chapter.Id, prepared.Injection.Task, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.PropsKey, prepared.Injection.Baseline, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheRecallOfAnEarlierChapterRidesIntoTheMemoryLayerOfTheNextOne()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        List<string> chapters = [];

        for (int index = 0; index < 3; index++)
        {
            chapters.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.ChapterKey,
                volume.Id,
                null,
                Token))!.Id);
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

        for (int index = 0; index < chapters.Count; index++)
        {
            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapters[index],
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index + 1),
                    ["Characters"] = WorkPlaceholders.Words([character.Id])
                },
                null,
                null,
                Token);
        }

        await fixture.PackAsync(work.Id, Token);

        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        string[] bodies =
        [
            "剑光过后，山门只剩雪。林昭在雪里站了很久，才想起该走了。",
            "客栈的灯芯爆了一下，桌上的茶已经凉透，窗外传来更鼓。"
        ];

        for (int index = 0; index < bodies.Length; index++)
        {
            AgentDomainCall asked = new(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapters[index],
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            };

            AgentPreparation opened = await agent.PrepareAsync(asked, Token);

            Assert.Equal(string.Empty, AgentNoticeText(opened.Call));
            Assert.NotEqual(AgentInjection.None, opened.Injection);

            AgentDomainCall answered = opened.Call with
            {
                Generated = Produced(
                    bodies[index],
                    $"\"CharacterStates\":[{{\"Character\":\"{character.Id}\",\"Level\":\"筑基\"}}]")
            };

            AgentReview reviewed = await agent.ReviewAsync(answered, Token);

            Assert.True(reviewed.Passed, string.Join(" / ", reviewed.Issues.Select(issue => issue.RuleKey)));

            Assert.Single((await agent.WriteAsync(answered, Token)).Entries);

            Assert.Equal(bodies[index], fixture.Manuscript.Read(work.Id, chapters[index]));
            Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(work.Id, chapters[index]));
        }

        Assert.Equal(2, fixture.Vectors.Count(work.Id));
        Assert.Equal([chapters[2]], fixture.Vectors.Absent(work.Id));
        Assert.Empty(fixture.Memory.Absent(work.Id));

        AgentPreparation prepared = await agent.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapters[2],
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            },
            Token);

        Assert.Equal(string.Empty, AgentNoticeText(prepared.Call));
        Assert.Empty(prepared.Debts);
        Assert.Contains(chapters[0], prepared.Injection.Memory, StringComparison.Ordinal);
        Assert.Contains("剑光过后", prepared.Injection.Memory, StringComparison.Ordinal);
        Assert.Contains("林昭", prepared.Injection.Memory, StringComparison.Ordinal);
        Assert.DoesNotContain(chapters[1], prepared.Injection.Memory, StringComparison.Ordinal);
        Assert.DoesNotContain(chapters[2], prepared.Injection.Memory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AContextTooSmallForTheBaselineStopsBeforeTheModelIsCalled()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        fixture.Budgets.Domains = new AgentBudget(WorkBudgetPlan.SafetyTokens + 40, 20, 0.8);

        AgentPreparation prepared = await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapter.Id,
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            },
            Token);

        string notice = AgentNoticeText(prepared.Call);

        Assert.Contains(chapter.Id, notice, StringComparison.Ordinal);
        Assert.Contains("上下文", notice, StringComparison.Ordinal);
        Assert.Equal(AgentInjection.None, prepared.Injection);
    }

    [Fact]
    public async Task TheRequestIsEncodedOnlyForADomainWhoseReferencesAreRankedByIt()
    {
        using WorksFixture fixture = new();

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

        await fixture.PackAsync(work.Id, Token);

        const string written = "写这一章，林昭和师兄当面翻脸";
        const string asked = "加一个跟林昭是师兄弟的角色";

        await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.ManuscriptKey)!,
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapter.Id,
                Arguments = Arguments((WorkArguments.Query, written))
            },
            Token);

        Assert.DoesNotContain(fixture.Embeddings.Encoded, row => row.Text == written);

        await fixture.Injection.PrepareAsync(
            WorkDomains.Find(WorkDomains.CharacterKey)!,
            new AgentDomainCall(work.Id, WorkDomains.CharacterKey)
            {
                Arguments = Arguments(
                    (WorkArguments.Query, (object)asked),
                    (WorkArguments.Count, 1)),
                Batch = WorkAgentDomains.Many
            },
            Token);

        Assert.Contains(
            fixture.Embeddings.Encoded,
            row => row.Text == asked && row.Kind == WorkEmbeddingKind.Query);
    }

    [Fact]
    public void TheInjectionBudgetIsWhatIsLeftAfterTheHistoryWindowTakesItsShare()
    {
        using WorksFixture fixture = new();

        int shortChapters = fixture.Recall.History(4_000);
        int longChapters = fixture.Recall.History(20_000);

        Assert.True(shortChapters > 0, "历史占用没算出来");
        Assert.True(shortChapters > longChapters, "章短则保留窗口长，扣掉的历史应该更多");

        int tight = WorkBudgetPlan.For(fixture.Budgets.Domains, shortChapters, 0).Tokens;
        int loose = WorkBudgetPlan.For(fixture.Budgets.Domains, longChapters, 0).Tokens;

        Assert.Equal(fixture.Budgets.Domains.InputTokens - shortChapters - WorkBudgetPlan.SafetyTokens, tight);
        Assert.True(tight < loose);
        Assert.True(loose < fixture.Budgets.Domains.InputTokens);
    }

    private static string AgentNoticeText(AgentDomainCall call)
    {
        return call.Arguments.ValueKind == System.Text.Json.JsonValueKind.Object
            && call.Arguments.TryGetProperty(WorkArguments.Notice, out System.Text.Json.JsonElement value)
            && value.ValueKind == System.Text.Json.JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
    }

    [Fact]
    public async Task AVolumeWhoseCountIsFullButANumberIsMissingStillOffersThatNumber()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);
        WorkAllocationPlan plan = await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        int start = plan.Volumes[0].StartChapter;
        IReadOnlyDictionary<int, WorkIndexEntry> created = await fixture.Structure.CreateChaptersAsync(
            work.Id,
            volume.Id,
            [.. Enumerable.Range(start, plan.Volumes[0].Chapters)],
            Token);

        string hole = created[start + 1].Id;

        Assert.True(await fixture.Removals.RemoveAsync(work.Id, WorkDomains.ChapterKey, hole, Token));

        fixture.Storage.Mutate(work.Id, WorkDomains.ChapterKey, rows =>
        {
            rows.Add(new WorkIndexEntry { Id = "Chapter-9000", Number = start, ParentId = volume.Id });

            return true;
        });

        Assert.Equal(
            plan.Volumes[0].Chapters,
            fixture.Storage.Entries(work.Id, WorkDomains.ChapterKey).Count(entry => entry.ParentId == volume.Id));

        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.ChapterKey, volume.Id);
        WorkSlot slot = Assert.Single(WorkInjection.Slots(prepared.Arguments));

        Assert.Equal(start + 1, slot.ChapterNumber);
        Assert.Equal(1, prepared.Batch);
    }

    [Fact]
    public async Task TwoBlueprintsOnOneChapterLeaveTheOtherChapterOpenForABlueprint()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        IReadOnlyDictionary<int, WorkIndexEntry> chapters = await fixture.Structure.CreateChaptersAsync(
            work.Id,
            volume.Id,
            [1, 2],
            Token);

        for (int copy = 0; copy < 2; copy++)
        {
            WorkIndexEntry blueprint = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.BlueprintKey,
                volume.Id,
                null,
                Token))!;

            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.BlueprintKey,
                blueprint.Id,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(chapters[1].Id)
                },
                token: Token);
        }

        fixture.Storage.Mutate(work.Id, WorkDomains.BlueprintKey, rows =>
        {
            rows[1].ChapterId = chapters[1].Id;

            return true;
        });
        AgentDomainCall prepared = await Prepare(fixture, work.Id, WorkDomains.BlueprintKey, volume.Id);
        WorkSlot slot = Assert.Single(WorkInjection.Slots(prepared.Arguments));

        Assert.Equal(chapters[2].Id, slot.EntryId);
    }

    [Fact]
    public async Task AChapterRebuiltUnderItsOldNumberIsNoLongerCalledOutAsDeleted()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Allocate(fixture, work.Id, 20);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        IReadOnlyDictionary<int, WorkIndexEntry> chapters = await fixture.Structure.CreateChaptersAsync(
            work.Id,
            volume.Id,
            [1, 2, 3],
            Token);

        Assert.True(
            (await fixture.Removals.RemoveAndDetachAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapters[2].Id,
                Token)).Removed);

        Assert.Contains(
            ErasedIds(await Prepare(fixture, work.Id, WorkDomains.BlueprintKey, volume.Id)),
            id => id == chapters[2].Id);

        await fixture.Structure.CreateChaptersAsync(work.Id, volume.Id, [2], Token);

        Assert.Single(fixture.Erasures.Recent(work.Id));
        Assert.DoesNotContain(
            ErasedIds(await Prepare(fixture, work.Id, WorkDomains.BlueprintKey, volume.Id)),
            id => id == chapters[2].Id);
    }

    private static IReadOnlyList<string> ErasedIds(AgentDomainCall prepared)
    {
        return prepared.Arguments.TryGetProperty(WorkArguments.Erased, out JsonElement erased)
            ? [.. erased.EnumerateArray().Select(row => row.GetProperty("id").GetString() ?? string.Empty)]
            : [];
    }

    private static async Task<AgentPreparation> PrepareFull(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string? scopeId = null)
    {
        return await fixture.Injection.PrepareAsync(
            WorkDomains.Find(domainKey)!,
            new AgentDomainCall(workId, domainKey)
            {
                ScopeId = scopeId,
                Arguments = Counted(domainKey),
                Batch = WorkAgentDomains.Batch(domainKey)
            },
            Token);
    }

    private static async Task<AgentDomainCall> Prepare(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string? scopeId = null)
    {
        return (await PrepareFull(fixture, workId, domainKey, scopeId)).Call;
    }

    private static JsonElement Roster(AgentPreparation prepared)
    {
        const string Open = "<references>\n";
        const string Close = "\n</references>";

        string baseline = prepared.Injection.Baseline;

        Assert.StartsWith(Open, baseline, StringComparison.Ordinal);
        Assert.EndsWith(Close, baseline, StringComparison.Ordinal);

        using JsonDocument document = JsonDocument.Parse(baseline[Open.Length..^Close.Length]);

        return document.RootElement.Clone();
    }

    private static JsonElement Counted(string domainKey)
    {
        if (WorkSchemas.Counted(domainKey))
        {
            return Arguments(
                (WorkArguments.Query, (object)"跑一轮"),
                (WorkArguments.Count, WorkAgentDomains.Batch(domainKey)));
        }

        if (WorkSchemas.Allotted(domainKey) || WorkSchemas.Allocating(domainKey))
        {
            return Arguments(
                (WorkArguments.Query, (object)"跑一轮"),
                (WorkArguments.Proceed, true));
        }

        return Arguments((WorkArguments.Query, (object)"跑一轮"));
    }

    private static async Task<WorkAllocationPlan> Allocate(
        WorksFixture fixture,
        string workId,
        int plots,
        WorkAllocationOptions? options = null)
    {
        return await fixture.AllocateAsync(workId, plots, Token, options);
    }

    private static async Task Plots(WorksFixture fixture, string workId, int count)
    {
        await fixture.SeedAsync(workId, count, Token);
    }

    private static async Task Entry(WorksFixture fixture, string workId, string domainKey, string title)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(workId, domainKey, null, null, Token))!;

        await fixture.Structure.RenameAsync(workId, domainKey, entry.Id, title, Token);
    }

    [Fact]
    public async Task TheChapterAfterOneThatGotBookedSeesThatChapterSChangeInItsFactLedger()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry volume = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.VolumeKey,
            null,
            null,
            Token))!;

        string[] chapters =
        [
            (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!.Id,
            (await fixture.Structure.CreateAsync(work.Id, WorkDomains.ChapterKey, volume.Id, null, Token))!.Id
        ];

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

        for (int index = 0; index < chapters.Length; index++)
        {
            await fixture.Entries.WriteAsync(
                work.Id,
                WorkDomains.ChapterKey,
                chapters[index],
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index + 1),
                    ["Characters"] = WorkPlaceholders.Words([character.Id])
                },
                null,
                null,
                Token);
        }

        await fixture.PackAsync(work.Id, Token);

        WorkDomainAgent agent = fixture.Domain(WorkDomains.ManuscriptKey);

        AgentPreparation first = await agent.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapters[0],
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            },
            Token);

        Assert.Equal(string.Empty, AgentNoticeText(first.Call));
        Assert.DoesNotContain("筑基", first.Injection.Baseline, StringComparison.Ordinal);

        AgentDomainCall answered = first.Call with
        {
            Generated = Produced(
                "剑光过后，山门只剩雪。林昭在雪里站了很久。",
                $"\"CharacterStates\":[{{\"Character\":\"{character.Id}\",\"Level\":\"筑基\"}}]")
        };

        AgentReview reviewed = await agent.ReviewAsync(answered, Token);

        Assert.True(reviewed.Passed, string.Join(" / ", reviewed.Issues.Select(issue => issue.RuleKey)));

        await agent.WriteAsync(answered, Token);

        Assert.Equal(WorkLedgerStanding.Booked, fixture.Manuscript.Standing(work.Id, chapters[0]));

        AgentPreparation next = await agent.PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.ManuscriptKey)
            {
                ScopeId = chapters[1],
                Arguments = Arguments((WorkArguments.Query, "写这一章"))
            },
            Token);

        Assert.Equal(string.Empty, AgentNoticeText(next.Call));
        Assert.Empty(next.Debts);

        Assert.Contains("筑基", next.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains("林昭", next.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains(character.Id, next.Injection.Baseline, StringComparison.Ordinal);
        Assert.Contains(WorkLedger.CharacterStatesKey, next.Injection.Baseline, StringComparison.Ordinal);

        Assert.DoesNotContain("剑光过后", next.Injection.Baseline, StringComparison.Ordinal);
        Assert.DoesNotContain("剑光过后", next.Injection.Design, StringComparison.Ordinal);
        Assert.DoesNotContain("剑光过后", next.Injection.Task, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletedEntryIsCalledOutToTheNextRoundSoTheDomainStopsReferringToIt()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        await Entry(fixture, work.Id, WorkDomains.MaterialKey, "本书素材");

        WorkIndexEntry doomed = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.WorldKey,
            null,
            null,
            Token))!;

        await fixture.Structure.RenameAsync(work.Id, WorkDomains.WorldKey, doomed.Id, "旧灵脉体系", Token);

        Assert.Empty(fixture.Erasures.Recent(work.Id));
        Assert.False(
            (await Prepare(fixture, work.Id, WorkDomains.CharacterKey))
                .Arguments.TryGetProperty(WorkArguments.Erased, out _));

        Assert.True(
            (await fixture.Removals.RemoveAndDetachAsync(
                work.Id,
                WorkDomains.WorldKey,
                doomed.Id,
                Token)).Removed);

        WorkErasureRow noted = Assert.Single(fixture.Erasures.Recent(work.Id));

        Assert.Equal(WorkDomains.WorldKey, noted.DomainKey);
        Assert.Equal(doomed.Id, noted.EntryId);
        Assert.Equal("旧灵脉体系", noted.Title);

        AgentPreparation prep = await PrepareFull(fixture, work.Id, WorkDomains.CharacterKey);
        AgentDomainCall prepared = prep.Call;

        JsonElement erased = prepared.Arguments.GetProperty(WorkArguments.Erased);
        JsonElement only = Assert.Single(erased.EnumerateArray().ToArray());

        Assert.Equal(doomed.Id, only.GetProperty("id").GetString());
        Assert.Equal("旧灵脉体系", only.GetProperty("title").GetString());

        JsonElement upstream = Roster(prep);

        Assert.Empty(upstream.GetProperty(WorkDomains.WorldKey).EnumerateArray());

        string request = fixture.Domain(WorkDomains.CharacterKey).ComposeRequest(prepared.Arguments);

        Assert.Contains("<erased>", request, StringComparison.Ordinal);
        Assert.Contains("旧灵脉体系", request, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADeletionOlderThanTheWindowStopsBeingCalledOut()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry doomed = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.WorldKey,
            null,
            null,
            Token))!;

        Assert.True(
            (await fixture.Removals.RemoveAndDetachAsync(
                work.Id,
                WorkDomains.WorldKey,
                doomed.Id,
                Token)).Removed);

        Assert.Single(fixture.Erasures.Recent(work.Id));

        fixture.Clock.Advance(WorkErasures.Window + TimeSpan.FromHours(1));

        Assert.Empty(fixture.Erasures.Recent(work.Id));
        Assert.False(
            (await Prepare(fixture, work.Id, WorkDomains.CharacterKey))
                .Arguments.TryGetProperty(WorkArguments.Erased, out _));
    }

    [Fact]
    public async Task TheProseDomainsNeverSeeTheDeletionCallOutBecauseTheyHoldNoReferences()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        WorkIndexEntry doomed = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.WorldKey,
            null,
            null,
            Token))!;

        Assert.True(
            (await fixture.Removals.RemoveAndDetachAsync(
                work.Id,
                WorkDomains.WorldKey,
                doomed.Id,
                Token)).Removed);

        Assert.Single(fixture.Erasures.Recent(work.Id));

        Assert.True(WorkInjection.Recalls(WorkDomains.CharacterKey));
        Assert.False(WorkInjection.Recalls(WorkDomains.PolishKey));
        Assert.False(WorkInjection.Recalls(WorkDomains.ManuscriptKey));
        Assert.False(WorkInjection.Recalls(WorkDomains.AnalysisKey));

        Assert.False(
            (await Prepare(fixture, work.Id, WorkDomains.AnalysisKey))
                .Arguments.TryGetProperty(WorkArguments.Erased, out _));
    }

    [Fact]
    public async Task OnlyTheLastTwentyDeletionsAreKeptSoTheCallOutNeverGrowsWithoutBound()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        List<string> doomed = [];

        for (int index = 0; index < WorkErasures.Keep + 5; index++)
        {
            doomed.Add((await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.WorldKey,
                null,
                null,
                Token))!.Id);
        }

        foreach (string entryId in doomed)
        {
            Assert.True(
                (await fixture.Removals.RemoveAndDetachAsync(
                    work.Id,
                    WorkDomains.WorldKey,
                    entryId,
                    Token)).Removed);
        }

        IReadOnlyList<WorkErasureRow> kept = fixture.Erasures.Recent(work.Id);

        Assert.Equal(WorkErasures.Keep, kept.Count);
        Assert.Equal(doomed[^1], kept[^1].EntryId);
        Assert.DoesNotContain(doomed[0], kept.Select(row => row.EntryId));
    }

    private static JsonElement Produced(string prose, string body)
    {
        string filled = string.Join(
            ",",
            WorkLedger.All
                .Where(partition => !body.Contains("\"" + partition.Key + "\"", StringComparison.Ordinal))
                .Select(partition => "\"" + partition.Key + "\":" + (partition.Single ? "{}" : "[]")));

        using JsonDocument document = JsonDocument.Parse(
            "{\"text\":" + JsonSerializer.Serialize(prose) + ",\"changes\":{" + body + "," + filled + "}}");

        return document.RootElement.Clone();
    }

    private static JsonElement Arguments(params (string Key, object Value)[] pairs)
    {
        using System.IO.MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();

            foreach ((string key, object value) in pairs)
            {
                writer.WritePropertyName(key);

                if (value is int number)
                {
                    writer.WriteNumberValue(number);
                }
                else if (value is bool flag)
                {
                    writer.WriteBooleanValue(flag);
                }
                else
                {
                    writer.WriteStringValue(value.ToString());
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
