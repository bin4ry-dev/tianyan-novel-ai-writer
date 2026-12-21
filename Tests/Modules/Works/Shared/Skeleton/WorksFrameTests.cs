using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Json;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksFrameTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    public void StageVolumesAlwaysAddUpToTheConfirmedCount(int volumes)
    {
        WorkScalePlan plan = WorkScale.Plan(new WorkScaleAsk { TotalChapters = 250, AskedVolumes = volumes });
        Assert.Equal(volumes, plan.TotalVolumes);
        Assert.Equal(volumes, plan.StageVolumes.Values.Sum());
        Assert.Equal(volumes, plan.Plots.Where(row => row.EventType == WorkPlotFields.VolumeMain).Sum(row => row.Value));
        Assert.Equal(250, plan.StageChapters.Values.Sum());
    }

    [Fact]
    public async Task UnconfirmedScaleCannotCreateManualOrGeneratedPositions()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        Assert.Null(await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, token: Token));
        Assert.Empty(await fixture.Structure.CreateChaptersAsync(work.Id, "Volume-0001", [1], Token));
        AgentPreparation prepared = await fixture.Domain(WorkDomains.VolumeKey).PrepareAsync(
            new AgentDomainCall(work.Id, WorkDomains.VolumeKey) { Arguments = Json("{\"count\":1}") },
            Token);
        Assert.NotEmpty(WorkInjection.Named(prepared.Call.Arguments, WorkArguments.Notice)!);
        Assert.Empty(fixture.Storage.Entries(work.Id, WorkDomains.VolumeKey));
    }

    [Fact]
    public async Task ExplicitAndAutomaticVolumeModesSurviveTheDialogAndColdRead()
    {
        using WorksFixture fixture = new();
        WorkItem work = await fixture.Library.CreateAsync(Token);
        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 250, true)
        {
            Edited = new Dictionary<string, int> { [WorkScale.VolumesKey] = 6 }
        };
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Equal(6, fixture.Scale.Read(work.Id)!.AskedVolumes);
        fixture.Storage.Forget();
        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 500, true);
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Equal(6, fixture.Scale.Read(work.Id)!.TotalVolumes);
        fixture.Planner.Answer = new PlannerAnswer("Xuanhuan", 500, true)
        {
            Edited = new Dictionary<string, int> { [WorkScale.VolumesKey] = 0 }
        };
        Assert.True(fixture.Planning.Ask(work.Id).Confirmed);
        Assert.Null(fixture.Scale.Read(work.Id)!.AskedVolumes);
        Assert.Equal(4, fixture.Scale.Read(work.Id)!.TotalVolumes);
    }

    [Fact]
    public async Task ManualAndGeneratedChaptersShareTheSamePositionsInEveryVolume()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 250, 6);
        WorkAllocationPlan frame = fixture.Scale.Allocation(workId);

        foreach (WorkVolumePlan row in frame.Volumes.Reverse())
        {
            WorkIndexEntry volume = Assert.Single(fixture.Positions.Create(workId, WorkDomains.VolumeKey, null, 1, [row.Number]));
            WorkIndexEntry manual = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, volume.Id, token: Token))!;
            Assert.Equal(row.StartChapter, manual.Number);
            WorkIndexEntry generated = Assert.Single(await fixture.Structure.CreateChaptersAsync(workId, volume.Id, [row.StartChapter + 1], Token)).Value;
            Assert.Equal(row.StartChapter + 1, generated.Number);
            Assert.Empty(await fixture.Structure.CreateChaptersAsync(workId, volume.Id, [row.EndChapter + 1], Token));
            WorkIndexEntry blueprint = (await fixture.Structure.CreateAsync(workId, WorkDomains.BlueprintKey, volume.Id, token: Token))!;
            Assert.Equal(manual.Id, blueprint.ChapterId);
            Assert.Equal(manual.Id, fixture.Entries.Read(workId, WorkDomains.BlueprintKey, blueprint.Id)[WorkEntries.BlueprintChapterField].GetString());
            Assert.Equal(manual.Number, fixture.Entries.Read(workId, WorkDomains.ChapterKey, manual.Id)[WorkEntries.ChapterNumberField].GetInt32());
        }

        Assert.Equal(6, fixture.Storage.Entries(workId, WorkDomains.VolumeKey).Count);
        Assert.Null(await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token));
        Assert.Equal(12, WorkChapterNumbers.Present(fixture.Storage.Entries(workId, WorkDomains.ChapterKey)).Count);
    }

    [Fact]
    public async Task ConcurrentCreatesNeverDuplicateANumberOrABlueprintOwner()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        string volume = (await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token))!.Id;
        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, volume, token: Token)));
        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => fixture.Structure.CreateAsync(workId, WorkDomains.BlueprintKey, volume, token: Token)));
        Assert.Equal(Enumerable.Range(1, 16), fixture.Storage.Entries(workId, WorkDomains.ChapterKey).Select(row => row.Number));
        Assert.Equal(16, fixture.Storage.Entries(workId, WorkDomains.BlueprintKey).Select(row => row.ChapterId).Distinct().Count());
        Assert.Equal(16, fixture.Storage.Entries(workId, WorkDomains.BlueprintKey).Count);
    }

    [Fact]
    public async Task RebuildingAVolumeFillsItsOwnHoleWithoutShiftingOtherVolumes()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 250, 6);
        await fixture.Structure.CreateManyAsync(workId, WorkDomains.VolumeKey, null, new string?[6], Token);
        string volume = "Volume-0003";
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, volume, token: Token))!;
        await fixture.Structure.CreateAsync(workId, WorkDomains.BlueprintKey, volume, token: Token);
        await fixture.Sessions.WriteAsync(workId, WorkDomains.ChapterKey, volume, Json("{\"old\":true}"), Token);
        Assert.True(await fixture.Removals.RemoveAsync(workId, WorkDomains.VolumeKey, volume, Token));
        Assert.Equal(volume, (await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token))!.Id);
        Assert.Null(await fixture.Sessions.ReadAsync(workId, WorkDomains.ChapterKey, volume, Token));
        Assert.Equal(chapter.Id, (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, volume, token: Token))!.Id);
        Assert.Empty(fixture.Storage.Entries(workId, WorkDomains.BlueprintKey));
        Assert.Equal(4, fixture.Memory.Ordinal(workId, "Volume-0004"));
    }

    [Fact]
    public async Task ResizingPreservesOccupiedRangesAndRejectsDestructiveChanges()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 250, 6);
        fixture.Positions.Create(workId, WorkDomains.VolumeKey, null, 1, [3]);
        await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0003", token: Token);
        WorkVolumePlan[] before = [.. fixture.Scale.Allocation(workId).Volumes.Take(3)];
        Assert.True(fixture.Scale.TrySave(workId, null, new WorkScalePlan { TotalChapters = 400, TotalVolumes = 8 }, out _));
        Assert.Equal(before.Select(row => (row.Number, row.StartChapter, row.EndChapter, row.Spare)),
            fixture.Scale.Allocation(workId).Volumes.Take(3).Select(row => (row.Number, row.StartChapter, row.EndChapter, row.Spare)));
        string saved = File.ReadAllText(fixture.Layout.ScaleFile(workId));
        Assert.False(fixture.Scale.TrySave(workId, null, new WorkScalePlan { TotalChapters = 100, TotalVolumes = 2 }, out _));
        Assert.Equal(saved, File.ReadAllText(fixture.Layout.ScaleFile(workId)));
        Assert.True(WorkFrame.Valid(fixture.Scale.Allocation(workId)));
    }

    [Fact]
    public async Task StaleGeneratedResultsCannotLandAfterTheScaleChanges()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateAsync(workId, WorkDomains.OutlineKey, token: Token);
        AgentPreparation prepared = await fixture.Domain(WorkDomains.ChapterKey).PrepareAsync(new AgentDomainCall(workId, WorkDomains.ChapterKey)
        {
            ScopeId = "Volume-0001",
            Batch = 2,
            Arguments = Json("{\"count\":2}")
        }, Token);
        Assert.Equal(2, WorkInjection.Slots(prepared.Call.Arguments).Count);
        Assert.True(fixture.Scale.TrySave(workId, null, new WorkScalePlan { TotalChapters = 200, TotalVolumes = 2 }, out _));
        AgentDomainCall result = await fixture.Domain(WorkDomains.ChapterKey).WriteAsync(prepared.Call with
        {
            Generated = Json("{\"entries\":[{\"index\":1,\"title\":\"旧结果\",\"MainGoal\":\"推进\"}]}")
        }, Token);
        Assert.Empty(result.Entries);
        Assert.Contains(result.Issues, issue => issue.RuleKey == WorkLedgerRules.FrameChanged);
        Assert.Empty(fixture.Storage.Entries(workId, WorkDomains.ChapterKey));
    }

    [Fact]
    public async Task ADeletedAndRecreatedIdentityRejectsTheEarlierGeneration()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateAsync(workId, WorkDomains.OutlineKey, token: Token);
        AgentPreparation prepared = await fixture.Domain(WorkDomains.ChapterKey).PrepareAsync(new AgentDomainCall(workId, WorkDomains.ChapterKey)
        { ScopeId = "Volume-0001", Batch = 1, Arguments = Json("{\"count\":1}") }, Token);
        await fixture.Removals.RemoveAsync(workId, WorkDomains.VolumeKey, "Volume-0001", Token);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        AgentDomainCall result = await fixture.Domain(WorkDomains.ChapterKey).WriteAsync(prepared.Call with
        { Generated = Json("{\"entries\":[{\"index\":1,\"title\":\"旧卷结果\"}]}") }, Token);
        Assert.Empty(result.Entries);
    }

    [Fact]
    public async Task NumberFieldsCannotBeReassignedAndStructureCannotBeDragged()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 2);
        await fixture.Structure.CreateManyAsync(workId, WorkDomains.VolumeKey, null, new string?[2], Token);
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0001", token: Token))!;
        Assert.Null(fixture.Entries.Write(workId, WorkDomains.ChapterKey, chapter.Id,
            new Dictionary<string, JsonElement> { [WorkEntries.ChapterNumberField] = JsonValues.Of(50) }));
        Assert.False(await fixture.Structure.MoveAsync(workId, WorkDomains.ChapterKey, chapter.Id, "Volume-0002", 0, Token));
        Assert.False(await fixture.Structure.ShiftAsync(workId, WorkDomains.VolumeKey, "Volume-0002", -1, Token));
        Assert.Equal(1, fixture.Storage.Entries(workId, WorkDomains.ChapterKey).Single().Number);
    }

    [Fact]
    public async Task PackingTracksStructuralChangesButProseDoesNotInvalidateThePackage()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0001", token: Token))!;
        await fixture.Structure.CreateAsync(workId, WorkDomains.BlueprintKey, "Volume-0001", token: Token);
        WorkPackageReport packed = await fixture.Packager.PackAsync(workId, token: Token);
        Assert.True(packed.Packed, string.Join("、", packed.Issues.Select(issue => issue.RuleKey)));
        Assert.True(fixture.Manuscript.TryWrite(workId, chapter.Id, "正文落盘。"));
        Assert.Equal(WorkPackageState.Latest, fixture.Packages.Overall(workId));
        await fixture.Structure.RenameAsync(workId, WorkDomains.ChapterKey, chapter.Id, "新章名", Token);
        Assert.Equal(WorkPackageState.Changed, fixture.Packages.Overall(workId));
    }

    [Fact]
    public async Task AdoptFindsTheActualVolumeAndNeverOverwritesUnindexedProse()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 2);
        await fixture.Structure.CreateManyAsync(workId, WorkDomains.VolumeKey, null, new string?[2], Token);
        string path = fixture.Layout.ManuscriptFile(workId, "Chapter-0001");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "保留的稿件");
        Assert.Empty(await fixture.Structure.CreateChaptersAsync(workId, "Volume-0001", [1], Token));
        Assert.True(fixture.Manuscript.Adopt(workId, "Chapter-0001", "Volume-0002"));
        Assert.Equal("Volume-0001", fixture.Storage.Entries(workId, WorkDomains.ChapterKey).Single().ParentId);
        Assert.Equal("保留的稿件", File.ReadAllText(path));
    }

    [Fact]
    public async Task RepeatingOutlineAllocationNeverRecutsRangesAfterChaptersOrProseExist()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 250, 6);
        await fixture.SeedAsync(workId, 20, Token);
        AgentPreparation prepared = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(workId, WorkDomains.OutlineKey) { Arguments = Json("{\"proceed\":true}") },
            Token);
        AgentDomainCall saved = await fixture.Domain(WorkDomains.OutlineKey).WriteAsync(prepared.Call with
        { Generated = Json("{\"title\":\"大纲\",\"Theme\":\"主题\"}") }, Token);
        Assert.Single(saved.Entries);
        WorkAllocationPlan before = fixture.Scale.Allocation(workId);
        await fixture.Structure.CreateManyAsync(workId, WorkDomains.VolumeKey, null, new string?[6], Token);

        foreach (WorkVolumePlan row in before.Volumes)
        {
            await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey,
                WorkIdentity.Compose(WorkDomains.VolumeKey, row.Number), token: Token);
        }

        Assert.True(fixture.Manuscript.TryWrite(workId, "Chapter-0001", "已写正文"));
        prepared = await fixture.Domain(WorkDomains.OutlineKey).PrepareAsync(
            new AgentDomainCall(workId, WorkDomains.OutlineKey) { Arguments = Json("{\"proceed\":true,\"totalChapters\":999,\"totalVolumes\":9}") },
            Token);
        saved = await fixture.Domain(WorkDomains.OutlineKey).WriteAsync(prepared.Call with
        { Generated = Json("{\"title\":\"改大纲文字\",\"Theme\":\"新主题\"}") }, Token);
        Assert.Single(saved.Entries);
        Assert.Equal(WorkFrame.Fields(before)[WorkAllocationPlan.RowsField].GetRawText(),
            WorkFrame.Fields(fixture.Scale.Allocation(workId))[WorkAllocationPlan.RowsField].GetRawText());
        Assert.Equal(250, fixture.Scale.Allocation(workId).TotalChapters);
    }

    [Fact]
    public async Task ConcurrentAIAndManualCreationCannotOverwriteEitherResult()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateAsync(workId, WorkDomains.OutlineKey, token: Token);
        AgentPreparation prepared = await fixture.Domain(WorkDomains.ChapterKey).PrepareAsync(new AgentDomainCall(workId, WorkDomains.ChapterKey)
        { ScopeId = "Volume-0001", Batch = 1, Arguments = Json("{\"count\":1}") }, Token);
        Task<AgentDomainCall> ai = fixture.Domain(WorkDomains.ChapterKey).WriteAsync(prepared.Call with
        { Generated = Json("{\"entries\":[{\"index\":1,\"title\":\"AI章\",\"MainGoal\":\"推进\"}]}") }, Token).AsTask();
        Task<WorkIndexEntry?> manual = fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0001", token: Token);
        await Task.WhenAll(ai, manual);
        AgentDomainCall written = await ai;
        WorkIndexEntry? created = await manual;
        Assert.NotNull(created);
        WorkIndexEntry[] rows = [.. fixture.Storage.Entries(workId, WorkDomains.ChapterKey)];
        Assert.Equal(rows.Length, rows.Select(row => row.Number).Distinct().Count());
        Assert.All(rows, row => Assert.Equal(WorkIdentity.ChapterNumber(row.Id), row.Number));

        if (written.Entries.Count > 0)
        {
            Assert.Equal(2, rows.Length);
            Assert.NotEqual(written.Entries[0].EntryId, created!.Id);
        }
        else
        {
            Assert.Single(rows);
            Assert.Contains(written.Issues, issue => issue.RuleKey == WorkLedgerRules.FrameChanged);
        }
    }

    [Fact]
    public async Task OldEditorsCannotSaveIntoARecreatedChapterAndFailedScaleWritesKeepTheOldFrame()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        WorkIndexEntry old = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0001", token: Token))!;
        string frame = fixture.Positions.Stamp(workId);
        await fixture.Removals.RemoveAsync(workId, WorkDomains.ChapterKey, old.Id, Token);
        WorkIndexEntry current = (await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, "Volume-0001", token: Token))!;
        Assert.Equal(old.Id, current.Id);
        Assert.NotEqual(old.IdentityStamp, current.IdentityStamp);
        Assert.False(fixture.Manuscript.TryWrite(workId, old.Id, "旧编辑内容", old.IdentityStamp));
        Assert.Null(fixture.Entries.Write(workId, WorkDomains.ChapterKey,
            new WorkEntryDraft(old.Id, new Dictionary<string, JsonElement> { ["MainGoal"] = JsonValues.Of("旧目标") })
            { ExpectedIdentity = old.IdentityStamp }));
        Assert.False(await fixture.Manuscript.TryWriteAsync(workId, old.Id, "旧生成内容", Token, expectedFrame: frame));
        string before = File.ReadAllText(fixture.Layout.ScaleFile(workId));
        fixture.Store.FailWrites = true;
        Assert.False(fixture.Scale.TrySave(workId, null, new WorkScalePlan { TotalChapters = 200, TotalVolumes = 2 }, out _));
        Assert.Equal(before, File.ReadAllText(fixture.Layout.ScaleFile(workId)));
    }

    [Fact]
    public async Task InvalidLegacyNumbersBlockPackagingWithoutChangingSourceData()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateChaptersAsync(workId, "Volume-0001", [1, 2], Token);
        fixture.Storage.Mutate(workId, WorkDomains.ChapterKey, rows =>
        {
            rows[1].Number = 1;

            return true;
        });
        string path = fixture.Layout.DomainIndexFile(workId, WorkDomains.ChapterKey);
        string before = File.ReadAllText(path);
        WorkPackageReport report = await fixture.Packager.PackAsync(workId, token: Token);
        Assert.False(report.Packed);
        Assert.Contains(report.Issues, issue => issue.RuleKey == WorkLedgerRules.FrameChanged);
        Assert.Contains(report.Issues, issue => issue.RuleKey == WorkLedgerRules.PackageDuplicateNumber);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public async Task EmptyTailCanShrinkWhileExistingChaptersKeepTheirNumbersAndOwners()
    {
        using WorksFixture fixture = new();
        string workId = await Book(fixture, 100, 1);
        await fixture.Structure.CreateAsync(workId, WorkDomains.VolumeKey, token: Token);
        await fixture.Structure.CreateChaptersAsync(workId, "Volume-0001", Enumerable.Range(1, 10).ToArray(), Token);
        Assert.True(fixture.Scale.TrySave(workId, "Dushi", new WorkScalePlan { TotalChapters = 50, TotalVolumes = 1 }, out _));
        fixture.Planner.Answer = new PlannerAnswer("Dushi", 40, true);
        Assert.True(fixture.Planning.Ask(workId).Confirmed);
        Assert.Equal(40, fixture.Scale.Allocation(workId).TotalChapters);
        Assert.All(fixture.Storage.Entries(workId, WorkDomains.ChapterKey), chapter =>
        {
            Assert.Equal("Volume-0001", chapter.ParentId);
            Assert.InRange(chapter.Number, 1, 10);
        });
        Assert.False(fixture.Scale.TrySave(workId, "Dushi", new WorkScalePlan { TotalChapters = 5, TotalVolumes = 1 }, out _));
        Assert.Equal(40, fixture.Scale.Allocation(workId).TotalChapters);
    }

    private static async Task<string> Book(WorksFixture fixture, int chapters, int volumes)
    {
        WorkItem work = await fixture.Library.CreateAsync(Token);
        Assert.True(fixture.Scale.TrySave(work.Id, null,
            new WorkScalePlan { TotalChapters = chapters, TotalVolumes = volumes, AskedVolumes = volumes }, out _));

        return work.Id;
    }

    private static JsonElement Json(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);

        return document.RootElement.Clone();
    }
}
