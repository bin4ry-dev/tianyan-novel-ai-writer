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
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksMemoryTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private const string Prose = "剑光过后，山门只剩雪。他在雪里站了很久，才想起该走了。此后再无人提起那一夜。";

    [Fact]
    public async Task TheSummaryAndTheMilestoneFallOutOfTheWriteBackWithoutAnotherModelCall()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        WorkDispatchResult booked = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.Equal(1, booked.Records);

        WorkDigestRow row = Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        Assert.Equal(book.Chapters[0], row.Chapter);
        Assert.EndsWith("。", row.Opening, StringComparison.Ordinal);
        Assert.Contains("突破筑基", Assert.Single(row.Events), StringComparison.Ordinal);

        WorkMilestoneFile milestones = fixture.Memory.Milestones(book.WorkId, book.VolumeId);

        Assert.Single(milestones.Notes);
        Assert.StartsWith(book.Chapters[0], milestones.Notes[0], StringComparison.Ordinal);
        Assert.True(milestones.Notes[0].Length <= WorkLedgerThresholds.MilestoneNote + book.Chapters[0].Length + 1);
    }

    [Fact]
    public async Task OnlyTheCriticalChangesReachTheKeyEventIndex()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "在此陨落"),
            Prose,
            Token);

        WorkMilestoneFile marked = fixture.Memory.Milestones(book.WorkId, book.VolumeId);

        Assert.Single(marked.Highlights);
        Assert.Contains("在此陨落", marked.Highlights[0], StringComparison.Ordinal);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[1],
            Changes(book.CharacterId, "在城里歇了一天"),
            Prose,
            Token);

        WorkMilestoneFile quiet = fixture.Memory.Milestones(book.WorkId, book.VolumeId);

        Assert.Single(quiet.Highlights);
        Assert.Equal(2, quiet.Notes.Count);
    }

    [Fact]
    public void TheWindowTakesTheSmallerOfTheRoundCapAndWhatTheTokensAllow()
    {
        using WorksFixture fixture = new();

        Assert.Equal(
            FixedBudgets.Rounds - WorkLedgerThresholds.HistoryReserve,
            fixture.Recall.Window(WorkLedgerThresholds.ChapterEstimate));

        int fits = (int)(FixedBudgets.ContextTokens - FixedBudgets.OutputTokens)
            * 8
            / 10
            / WorkTokens.ForWords(20_000);

        Assert.Equal(
            fits - WorkLedgerThresholds.HistoryReserve,
            fixture.Recall.Window(20_000));

        Assert.Equal(0, fixture.Recall.Window(40_000));
        Assert.True(fixture.Recall.Window(0) > 0);
    }

    [Fact]
    public void WithNoModelConfiguredTheWindowClosesAndEverySummaryGoesOut()
    {
        using WorksFixture fixture = new();

        fixture.Budgets.Domains = AgentBudget.Unknown;

        Assert.Equal(0, fixture.Recall.Window(WorkLedgerThresholds.ChapterEstimate));
    }

    [Fact]
    public async Task TheInjectionSkipsTheChaptersTheHistoryStillHoldsAndSendsTheOlderOnes()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 5);

        foreach (string chapterId in book.Chapters.Take(4))
        {
            await fixture.Dispatch.RunAsync(
                book.WorkId,
                chapterId,
                Changes(book.CharacterId, "走到了下一处"),
                Prose,
                Token);
        }

        string memory = fixture.Recall.Render(book.WorkId, new WorkRecallSource
        {
            Chapter = book.Chapters[4],
            Volume = book.VolumeId,
            Plan = book.Plan,
            Words = 20_000
        });

        int window = fixture.Recall.Window(20_000);

        Assert.True(window is > 0 and < 4, "这一条要的是窗口落在五章之内");

        for (int index = 0; index < 4; index++)
        {
            bool sent = index + 1 <= 5 - window;

            if (sent)
            {
                Assert.Contains(book.Chapters[index], memory, StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotContain(book.Chapters[index], memory, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public async Task TheTailOfThePreviousChapterNeverGoesIntoTheInjection()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "走到了下一处"),
            Prose,
            Token);

        string memory = fixture.Recall.Render(book.WorkId, new WorkRecallSource
        {
            Chapter = book.Chapters[1],
            Volume = book.VolumeId,
            Plan = book.Plan,
            Words = WorkLedgerThresholds.ChapterEstimate
        });

        Assert.DoesNotContain("此后再无人提起那一夜", memory, StringComparison.Ordinal);
        Assert.DoesNotContain(book.Chapters[0], memory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheTwoRecallSlotsReachTheInjectionAndAreTheFirstToGoWhenItShrinks()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        WorkRecallSource source = new()
        {
            Chapter = book.Chapters[1],
            Volume = book.VolumeId,
            Plan = book.Plan,
            Recall = ["很久以前埋下的那一句"],
            FirstSight = ["他第一次见到那把剑"]
        };

        string full = fixture.Recall.Render(book.WorkId, source);

        Assert.Contains("很久以前埋下的那一句", full, StringComparison.Ordinal);
        Assert.Contains("他第一次见到那把剑", full, StringComparison.Ordinal);

        string lean = fixture.Recall.Render(book.WorkId, source, WorkRecallTier.Lean);

        Assert.DoesNotContain("很久以前埋下的那一句", lean, StringComparison.Ordinal);
        Assert.DoesNotContain("他第一次见到那把剑", lean, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARecalledLineIsCutToTheExcerptLengthOnTheWayIn()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        string longer = new('雪', WorkLedgerThresholds.RecallExcerpt + 200);

        string memory = fixture.Recall.Render(book.WorkId, new WorkRecallSource
        {
            Chapter = book.Chapters[1],
            Volume = book.VolumeId,
            Plan = book.Plan,
            Recall = [longer]
        });

        Assert.Contains(new string('雪', WorkLedgerThresholds.RecallExcerpt), memory, StringComparison.Ordinal);
        Assert.DoesNotContain(longer, memory, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReachingTheLastChapterOfAVolumeArchivesTheLedger()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        WorkDispatchResult first = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.Equal(0, first.Archived);
        Assert.False(fixture.Memory.Holds(book.WorkId, book.VolumeId));

        WorkDispatchResult last = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[1],
            Changes(book.CharacterId, "回到山门"),
            Prose,
            Token);

        Assert.Equal(1, last.Archived);

        WorkArchiveFile? archive = fixture.Memory.Archived(book.WorkId, book.VolumeId);

        Assert.NotNull(archive);
        Assert.Equal(book.Chapters[1], archive.Chapter);
        Assert.Contains(archive.Lines, line => line.Contains("回到山门", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SkippingTheLastChapterStillGetsTheVolumeArchivedFromTheNextOne()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.False(fixture.Memory.Holds(book.WorkId, book.VolumeId));

        WorkDispatchResult later = await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[2],
            Changes(book.CharacterId, "过了江"),
            Prose,
            Token);

        Assert.Equal(1, later.Archived);
        Assert.True(fixture.Memory.Holds(book.WorkId, book.VolumeId));
        Assert.False(fixture.Memory.Holds(book.WorkId, book.Volumes[1]));
    }

    [Fact]
    public async Task AVolumeArchiveNamesEachTouchedEntityAtItsStateAsOfThatVolume()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        WorkIndexEntry other = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            States((book.CharacterId, "Level", "筑基"), (other.Id, "Level", "炼气")),
            Prose,
            Token);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[1],
            States((book.CharacterId, "Mood", "振奋")),
            Prose,
            Token);

        string first = Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId);

        Assert.Contains("Level=筑基", first, StringComparison.Ordinal);
        Assert.Contains("Mood=振奋", first, StringComparison.Ordinal);
        Assert.Contains("Level=炼气", Archived(fixture, book.WorkId, book.VolumeId, other.Id), StringComparison.Ordinal);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[2],
            States((book.CharacterId, "Level", "金丹")),
            Prose,
            Token);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[3],
            States((book.CharacterId, "Mood", "低落")),
            Prose,
            Token);

        WorkArchiveFile second = fixture.Memory.Archived(book.WorkId, book.Volumes[1])!;

        Assert.Contains("Level=金丹", Archived(fixture, book.WorkId, book.Volumes[1], book.CharacterId), StringComparison.Ordinal);
        Assert.DoesNotContain(second.Lines, line => line.Contains("（" + other.Id + "）", StringComparison.Ordinal));

        File.Delete(fixture.Layout.ArchiveFile(book.WorkId, book.VolumeId));

        Assert.True(fixture.Memory.Fill(book.WorkId, book.VolumeId));

        string refilled = Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId);

        Assert.Contains("Level=筑基", refilled, StringComparison.Ordinal);
        Assert.DoesNotContain("金丹", refilled, StringComparison.Ordinal);
    }

    private static string Archived(WorksFixture fixture, string workId, string volumeId, string entityId)
    {
        WorkArchiveFile? archive = fixture.Memory.Archived(workId, volumeId);

        Assert.NotNull(archive);

        return Assert.Single(archive.Lines, line => line.Contains("（" + entityId + "）", StringComparison.Ordinal));
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> States(
        params (string CharacterId, string Key, string Value)[] cells)
    {
        List<WorkLedgerEntry> rows = [];

        foreach ((string characterId, string key, string value) in cells)
        {
            WorkLedgerEntry entry = new();

            entry.Fields["Character"] = WorkPlaceholders.Word(characterId);
            entry.Fields[key] = WorkPlaceholders.Word(value);

            rows.Add(entry);
        }

        return new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
        {
            [WorkLedger.CharacterStatesKey] = rows
        };
    }

    [Fact]
    public async Task TheLedgerPageFillsAMissingVolumeArchiveWhenItOpens()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        fixture.Scope.Activate(book.WorkId, "测试作品");

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[2],
            Changes(book.CharacterId, "过了江"),
            Prose,
            Token);

        Assert.True(fixture.Memory.Holds(book.WorkId, book.VolumeId));

        File.Delete(fixture.Layout.ArchiveFile(book.WorkId, book.VolumeId));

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

        Assert.Equal([book.VolumeId], fixture.Memory.Missing(book.WorkId));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.True(fixture.Memory.Holds(book.WorkId, book.VolumeId));
        Assert.Empty(fixture.Memory.Missing(book.WorkId));
        Assert.Equal(WorksLedgerText.StatusLedgerMended(WorkAllocation.Count(1)), viewModel.Status);
        Assert.DoesNotContain(
            viewModel.Faults,
            row => string.Equals(row.Kind, LedgerViewModel.ShakyKind, StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheLeanMemoryKeepsTheNearVolumesAndDropsTheFarOnes()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1, WorkLedgerThresholds.MilestoneVolumes + 2);

        foreach (string chapterId in book.Chapters)
        {
            await fixture.Dispatch.RunAsync(
                book.WorkId,
                chapterId,
                Changes(book.CharacterId, "走到了下一处"),
                Prose,
                Token);
        }

        WorkRecallSource source = new()
        {
            Chapter = book.Chapters[^1],
            Volume = book.Volumes[^1],
            Plan = book.Plan,
            Words = WorkLedgerThresholds.ChapterEstimate
        };

        string full = fixture.Recall.Render(book.WorkId, source);
        string lean = fixture.Recall.Render(book.WorkId, source, WorkRecallTier.Lean);

        Assert.True(lean.Length < full.Length);
        Assert.Contains(book.Chapters[^2], lean, StringComparison.Ordinal);
        Assert.Contains(book.Chapters[1], full, StringComparison.Ordinal);
        Assert.DoesNotContain(book.Chapters[1], lean, StringComparison.Ordinal);
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Changes(
        string characterId,
        string told)
    {
        WorkLedgerEntry entry = new();

        entry.Fields["Character"] = WorkPlaceholders.Word(characterId);
        entry.Fields[WorkLedger.KeyEventField] = WorkPlaceholders.Word(told);

        return new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
        {
            [WorkLedger.CharacterStatesKey] = [entry]
        };
    }

    [Fact]
    public async Task ABookedChapterWithoutADigestIsListedAndRebuiltFromTheProseAndTheLedger()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[0], Prose));
        Assert.True(fixture.Manuscript.Mark(book.WorkId, book.Chapters[0], WorkLedgerStanding.Booked));

        fixture.Ledger.Commit(
            book.WorkId,
            book.VolumeId,
            Stamped(book.Chapters[0], Changes(book.CharacterId, "突破筑基")));

        Assert.Equal([book.Chapters[0]], fixture.Memory.Absent(book.WorkId));
        Assert.Empty(fixture.Memory.Stray(book.WorkId));

        Assert.Equal(1, fixture.Memory.Align(book.WorkId));

        WorkDigestRow row = Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        Assert.Equal(book.Chapters[0], row.Chapter);
        Assert.StartsWith("剑光过后", row.Opening, StringComparison.Ordinal);
        Assert.Contains("突破筑基", Assert.Single(row.Events), StringComparison.Ordinal);

        Assert.Empty(fixture.Memory.Absent(book.WorkId));
        Assert.Equal(0, fixture.Memory.Align(book.WorkId));
    }

    [Fact]
    public async Task DeletingAChapterTakesItsDigestAndMilestoneWithItInsteadOfWaitingForTheRepair()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));
        Assert.Single(fixture.Memory.Milestones(book.WorkId, book.VolumeId).Notes);

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.ChapterKey, book.Chapters[0], Token);

        Assert.Empty(fixture.Memory.Digests(book.WorkId, book.VolumeId));
        Assert.Empty(fixture.Memory.Milestones(book.WorkId, book.VolumeId).Notes);
        Assert.Empty(fixture.Memory.Stray(book.WorkId));
        Assert.Equal(0, fixture.Memory.Align(book.WorkId));
    }

    [Fact]
    public async Task ADigestWhoseChapterWentMissingBehindOurBackIsListedAndDropped()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        fixture.Storage.Mutate(
            book.WorkId,
            WorkDomains.ChapterKey,
            entries => entries.RemoveAll(entry => entry.Id == book.Chapters[0]));

        Assert.Equal([book.Chapters[0]], fixture.Memory.Stray(book.WorkId));

        Assert.Equal(1, fixture.Memory.Align(book.WorkId));

        Assert.Empty(fixture.Memory.Digests(book.WorkId, book.VolumeId));
        Assert.Empty(fixture.Memory.Milestones(book.WorkId, book.VolumeId).Notes);
        Assert.Empty(fixture.Memory.Stray(book.WorkId));
    }

    [Fact]
    public async Task DeletingAVolumeTakesTheWholeSummaryMilestoneAndArchiveWithIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 1);

        await fixture.Dispatch.RunAsync(
            book.WorkId,
            book.Chapters[0],
            Changes(book.CharacterId, "突破筑基"),
            Prose,
            Token);

        Assert.True(fixture.Memory.Fill(book.WorkId, book.VolumeId));

        Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId));
        Assert.NotNull(fixture.Memory.Archived(book.WorkId, book.VolumeId));

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.VolumeKey, book.VolumeId, Token);

        Assert.False(File.Exists(fixture.Layout.SummaryFile(book.WorkId, book.VolumeId)));
        Assert.False(File.Exists(fixture.Layout.MilestoneFile(book.WorkId, book.VolumeId)));
        Assert.False(File.Exists(fixture.Layout.ArchiveFile(book.WorkId, book.VolumeId)));
    }

    [Fact]
    public async Task DeletingAChapterRewritesTheSealedArchivesSoItsFactsStopReachingLaterVolumes()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[0], States((book.CharacterId, "Level", "筑基")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[1], States((book.CharacterId, "Mood", "振奋")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[2], States((book.CharacterId, "Level", "金丹")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[3], States((book.CharacterId, "Level", "元婴")), Prose, Token);

        Assert.Contains("振奋", Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId), StringComparison.Ordinal);
        Assert.Contains("振奋", Archived(fixture, book.WorkId, book.Volumes[1], book.CharacterId), StringComparison.Ordinal);

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.ChapterKey, book.Chapters[1], Token);

        string first = Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId);
        string second = Archived(fixture, book.WorkId, book.Volumes[1], book.CharacterId);

        Assert.Contains("Level=筑基", first, StringComparison.Ordinal);
        Assert.DoesNotContain("振奋", first, StringComparison.Ordinal);
        Assert.Contains("Level=元婴", second, StringComparison.Ordinal);
        Assert.DoesNotContain("振奋", second, StringComparison.Ordinal);
        Assert.Equal(book.Chapters[0], fixture.Memory.Archived(book.WorkId, book.VolumeId)!.Chapter);
    }

    [Fact]
    public async Task DeletingAVolumeRewritesTheLaterArchivesWithoutWhatItCarried()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[0], States((book.CharacterId, "Level", "筑基")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[1], States((book.CharacterId, "Mood", "振奋")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[2], States((book.CharacterId, "Level", "金丹")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[3], States((book.CharacterId, "Level", "元婴")), Prose, Token);

        Assert.Contains("振奋", Archived(fixture, book.WorkId, book.Volumes[1], book.CharacterId), StringComparison.Ordinal);

        await fixture.Removals.RemoveAsync(book.WorkId, WorkDomains.VolumeKey, book.VolumeId, Token);

        string later = Archived(fixture, book.WorkId, book.Volumes[1], book.CharacterId);

        Assert.Contains("Level=元婴", later, StringComparison.Ordinal);
        Assert.DoesNotContain("振奋", later, StringComparison.Ordinal);
        Assert.DoesNotContain("筑基", later, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecoveringALegacyMovedChapterCarriesItsDigestAndMilestoneAndReseals()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[1], Prose));

        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[0], States((book.CharacterId, "Level", "筑基")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[1], States((book.CharacterId, "Mood", "振奋")), Prose, Token);

        Assert.Contains("振奋", Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId), StringComparison.Ordinal);

        fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, rows =>
        {
            rows.Single(row => row.Id == book.Chapters[1]).ParentId = book.Volumes[1];

            return true;
        });
        fixture.Ledger.Relocate(book.WorkId, book.Chapters[1], book.VolumeId, book.Volumes[1]);
        Assert.True(fixture.Memory.Relocate(book.WorkId, book.Chapters[1], book.VolumeId, book.Volumes[1]));

        Assert.Equal(book.Chapters[0], Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId)).Chapter);

        WorkDigestRow moved = Assert.Single(fixture.Memory.Digests(book.WorkId, book.Volumes[1]));

        Assert.Equal(book.Chapters[1], moved.Chapter);
        Assert.StartsWith("剑光过后", moved.Opening, StringComparison.Ordinal);
        Assert.Contains("振奋", Assert.Single(moved.Events), StringComparison.Ordinal);

        Assert.DoesNotContain(
            fixture.Memory.Milestones(book.WorkId, book.VolumeId).Notes,
            note => note.StartsWith(book.Chapters[1], StringComparison.Ordinal));
        Assert.Contains(
            fixture.Memory.Milestones(book.WorkId, book.Volumes[1]).Notes,
            note => note.StartsWith(book.Chapters[1], StringComparison.Ordinal));

        Assert.DoesNotContain("振奋", Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId), StringComparison.Ordinal);
        Assert.Empty(fixture.Memory.Stray(book.WorkId));
    }

    [Fact]
    public async Task TheRepairMovesADigestLeftUnderItsOldVolumeAndResealsWhatItLeaked()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, 2);

        Assert.True(fixture.Manuscript.TryWrite(book.WorkId, book.Chapters[1], Prose));

        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[0], States((book.CharacterId, "Level", "筑基")), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[1], States((book.CharacterId, "Mood", "振奋")), Prose, Token);

        Assert.True(fixture.Manuscript.Mark(book.WorkId, book.Chapters[1], WorkLedgerStanding.Booked));

        fixture.Storage.Mutate(
            book.WorkId,
            WorkDomains.ChapterKey,
            entries =>
            {
                entries.First(entry => entry.Id == book.Chapters[1]).ParentId = book.Volumes[1];

                return true;
            });

        Assert.Equal([book.Chapters[1]], fixture.Memory.Stray(book.WorkId));

        Assert.Equal(2, fixture.Memory.Align(book.WorkId));

        Assert.Equal(book.Chapters[0], Assert.Single(fixture.Memory.Digests(book.WorkId, book.VolumeId)).Chapter);
        Assert.Equal(book.Chapters[1], Assert.Single(fixture.Memory.Digests(book.WorkId, book.Volumes[1])).Chapter);
        Assert.DoesNotContain("振奋", Archived(fixture, book.WorkId, book.VolumeId, book.CharacterId), StringComparison.Ordinal);
        Assert.Empty(fixture.Memory.Stray(book.WorkId));
        Assert.Equal(0, fixture.Memory.Align(book.WorkId));
    }

    [Fact]
    public async Task DiscardingAVolumeLeavesNoBackupBehindToComeBack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2);

        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[0], Changes(book.CharacterId, "突破筑基"), Prose, Token);
        await fixture.Dispatch.RunAsync(book.WorkId, book.Chapters[1], Changes(book.CharacterId, "回到山门"), Prose, Token);

        string summaries = fixture.Layout.SummaryFile(book.WorkId, book.VolumeId);

        File.Delete(summaries);

        Assert.True(File.Exists(summaries + JsonStore.BackupSuffix));
        Assert.NotEmpty(fixture.Memory.Digests(book.WorkId, book.VolumeId));

        Assert.True(fixture.Memory.Discard(book.WorkId, book.VolumeId));

        Assert.False(File.Exists(summaries + JsonStore.BackupSuffix));
        Assert.Empty(fixture.Memory.Digests(book.WorkId, book.VolumeId));
    }

    [Fact]
    public async Task EverySectionOfTheMemoryStaysUnderItsOwnCeilingNoMatterHowLongTheBookRuns()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 2, WorkLedgerThresholds.MilestoneVolumes + 18);

        string told = new('陨', WorkLedgerThresholds.FieldCeiling);

        foreach (string chapterId in book.Chapters)
        {
            await fixture.Dispatch.RunAsync(
                book.WorkId,
                chapterId,
                Changes(book.CharacterId, string.Concat("在此陨落", told)),
                Prose,
                Token);
        }

        WorkRecallSource source = new()
        {
            Chapter = book.Chapters[^1],
            Volume = book.Volumes[^1],
            Plan = book.Plan,
            Words = WorkLedgerThresholds.ChapterEstimate
        };

        WorkSchemaInjection labels = fixture.Schemas.Labels;

        string full = fixture.Recall.Render(book.WorkId, source);

        int summaries = Sized(full, labels.MemorySummaries, labels);
        int milestones = Sized(full, labels.MemoryMilestones, labels);
        int highlights = Sized(full, labels.MemoryHighlights, labels);
        int archives = Sized(full, labels.MemoryArchives, labels);

        Assert.True(milestones > 0, "这一条要的是里程碑真的有内容");
        Assert.True(highlights > 0, "这一条要的是关键事件真的有内容");
        Assert.True(archives > 0, "这一条要的是前卷存档真的有内容");

        Assert.True(
            summaries <= WorkLedgerThresholds.MemorySummaryChars + Slack,
            $"章节摘要那一段没有上限：{summaries} 字");

        Assert.True(
            milestones <= WorkLedgerThresholds.MemoryMilestoneChars + Slack,
            $"卷里程碑那一段没有上限：{milestones} 字");

        Assert.True(
            highlights <= WorkLedgerThresholds.MemoryHighlightChars + Slack,
            $"关键事件那一段没有上限：{highlights} 字");

        Assert.True(
            archives <= WorkLedgerThresholds.MemoryArchiveChars + Slack,
            $"前卷存档那一段没有上限：{archives} 字");
    }

    [Fact]
    public void TheCapKeepsTheNewestLinesAndDropsTheOldestOnes()
    {
        string[] lines = ["第一行", "第二行", "第三行", "第四行"];

        Assert.Equal(lines, WorkRecall.Capped(lines, 100));
        Assert.Equal(["第三行", "第四行"], WorkRecall.Capped(lines, 6));
        Assert.Equal(["第四行"], WorkRecall.Capped(lines, 3));
        Assert.Empty(WorkRecall.Capped(lines, 0));
        Assert.Empty(WorkRecall.Capped([], 100));

        IReadOnlyList<string> single = WorkRecall.Capped(["一二三四五"], 2);

        Assert.Equal("一二", Assert.Single(single));
    }

    [Fact]
    public async Task TheLeanMemoryIsSmallerThanTheFullOneEvenWhenTheHighlightsReachFurtherBack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 4, WorkLedgerThresholds.MilestoneVolumes + 6);

        foreach (string chapterId in book.Chapters)
        {
            await fixture.Dispatch.RunAsync(
                book.WorkId,
                chapterId,
                Changes(book.CharacterId, "在此陨落，整座山门为之一静，自此再无人敢提起那一夜的事"),
                Prose,
                Token);
        }

        WorkRecallSource source = new()
        {
            Chapter = book.Chapters[^1],
            Volume = book.Volumes[^1],
            Plan = book.Plan,
            Words = WorkLedgerThresholds.ChapterEstimate
        };

        string full = fixture.Recall.Render(book.WorkId, source);
        string lean = fixture.Recall.Render(book.WorkId, source, WorkRecallTier.Lean);
        string digest = fixture.Recall.Render(book.WorkId, source, WorkRecallTier.Digest);

        Assert.True(lean.Length < full.Length, "精简档没有比完整档小");
        Assert.True(digest.Length < lean.Length, "只留摘要那一档没有比精简档小");

        fixture.Store.Reads.Clear();
        Func<WorkRecallTier, string> captured = fixture.Recall.Capture(book.WorkId, source);
        Assert.Equal(full, captured(WorkRecallTier.Full));
        Assert.Equal(lean, captured(WorkRecallTier.Lean));
        Assert.Equal(digest, captured(WorkRecallTier.Digest));
        string[] readPaths = fixture.Store.Reads.ToArray();
        Assert.NotEmpty(readPaths);
        Assert.Equal(readPaths.Length, readPaths.Distinct(StringComparer.Ordinal).Count());
        fixture.Store.Reads.Clear();
        Assert.Equal(full, captured(WorkRecallTier.Full));
        Assert.Empty(fixture.Store.Reads);
    }

    [Fact]
    public async Task TheDigestTierKeepsTheChapterSummaryAndDropsEverythingElse()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture, 4, 3);

        foreach (string chapterId in book.Chapters)
        {
            await fixture.Dispatch.RunAsync(
                book.WorkId,
                chapterId,
                Changes(book.CharacterId, "在此陨落"),
                Prose,
                Token);
        }

        WorkRecallSource source = new()
        {
            Chapter = book.Chapters[^1],
            Volume = book.Volumes[^1],
            Plan = book.Plan,
            Words = 20_000
        };

        WorkSchemaInjection labels = fixture.Schemas.Labels;

        string full = fixture.Recall.Render(book.WorkId, source);
        string digest = fixture.Recall.Render(book.WorkId, source, WorkRecallTier.Digest);

        Assert.Contains(labels.MemorySummaries ?? string.Empty, full, StringComparison.Ordinal);
        Assert.Contains(labels.MemoryMilestones ?? string.Empty, full, StringComparison.Ordinal);

        Assert.Contains(labels.MemorySummaries ?? string.Empty, digest, StringComparison.Ordinal);
        Assert.DoesNotContain(labels.MemoryMilestones ?? string.Empty, digest, StringComparison.Ordinal);
        Assert.DoesNotContain(labels.MemoryHighlights ?? string.Empty, digest, StringComparison.Ordinal);
        Assert.DoesNotContain(labels.MemoryArchives ?? string.Empty, digest, StringComparison.Ordinal);
    }

    private const int Slack = 400;

    private static int Sized(string memory, string? label, WorkSchemaInjection labels)
    {
        if (label is not { Length: > 0 } header)
        {
            return 0;
        }

        int from = memory.IndexOf(header, StringComparison.Ordinal);

        if (from < 0)
        {
            return 0;
        }

        from += header.Length;

        int to = memory.Length;

        foreach (string? other in new[]
        {
            labels.MemorySummaries,
            labels.MemoryMilestones,
            labels.MemoryHighlights,
            labels.MemoryArchives,
            labels.MemoryRecall,
            labels.MemoryFirstSight
        })
        {
            if (other is not { Length: > 0 } next || string.Equals(next, header, StringComparison.Ordinal))
            {
                continue;
            }

            int at = memory.IndexOf(next, from, StringComparison.Ordinal);

            if (at >= 0 && at < to)
            {
                to = at;
            }
        }

        return to - from;
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> Stamped(
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes)
    {
        foreach (WorkLedgerEntry entry in changes.Values.SelectMany(rows => rows))
        {
            entry.Chapter = chapterId;
        }

        return changes;
    }

    private sealed record Book(
        string WorkId,
        IReadOnlyList<string> Volumes,
        IReadOnlyList<string> Chapters,
        string CharacterId,
        WorkAllocationPlan Plan)
    {
        public string VolumeId => Volumes[0];
    }

    private static async Task<Book> SeedAsync(WorksFixture fixture, int chapters, int volumes = 1)
    {
        WorkItem work = await fixture.CreateAsync(Token);
        fixture.SetScale(work.Id, new WorkAllocationPlan(volumes, chapters * volumes,
            [.. Enumerable.Range(1, volumes).Select(number => new WorkVolumePlan(number,
                (number - 1) * chapters + 1, number * chapters, [], []) { Spare = chapters })]));

        List<string> volumeIds = [];
        List<string> chapterIds = [];
        List<WorkVolumePlan> rows = [];

        for (int volume = 1; volume <= volumes; volume++)
        {
            WorkIndexEntry row = (await fixture.Structure.CreateAsync(
                work.Id,
                WorkDomains.VolumeKey,
                null,
                null,
                Token))!;

            volumeIds.Add(row.Id);

            int start = chapterIds.Count + 1;

            for (int step = 0; step < chapters; step++)
            {
                WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
                    work.Id,
                    WorkDomains.ChapterKey,
                    row.Id,
                    null,
                    Token))!;

                chapterIds.Add(chapter.Id);

                await fixture.Entries.WriteAsync(
                    work.Id,
                    WorkDomains.ChapterKey,
                    chapter.Id,
                    new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                    {
                        [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(chapterIds.Count)
                    },
                    null,
                    null,
                    Token);
            }

            rows.Add(new WorkVolumePlan(volume, start, chapterIds.Count, [], []));
        }

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        WorkAllocationPlan plan = new(volumes, chapterIds.Count, rows);

        WorkIndexEntry outline = (await fixture.Structure.CreateAsync(
            work.Id,
            WorkDomains.OutlineKey,
            null,
            null,
            Token))!;

        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjection.Describe(plan)))
        {
            fields[key] = value;
        }

        await fixture.Entries.WriteAsync(work.Id, WorkDomains.OutlineKey, outline.Id, fields, null, null, Token);

        return new Book(work.Id, volumeIds, chapterIds, character.Id, plan);
    }
}
