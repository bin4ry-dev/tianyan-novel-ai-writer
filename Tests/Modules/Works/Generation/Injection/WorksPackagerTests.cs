using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksPackagerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CachedPlotPropertiesMatchEveryOriginalSliceAndRefreshOnTheNextPack()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);

        for (int index = 0; index < 6; index++)
        {
            string plot = await CreateAsync(fixture, book.WorkId, WorkDomains.PlotKey, "Beginning");
            await WriteAsync(fixture, book.WorkId, WorkDomains.PlotKey, plot, new()
            {
                ["Characters"] = List(index % 2 == 0 ? [book.CharacterId] : []),
                ["PovCharacter"] = WorkPlaceholders.Word(index % 2 == 1 ? book.CharacterId : ""),
                ["Steps"] = Rows(("Conflict", index % 3 == 0 ? "冲突" : ""), ("Result", index % 3 == 1 ? "结果" : ""))
            });
        }

        for (int index = 8; index <= 10; index++)
        {
            string chapter = await CreateAsync(fixture, book.WorkId, WorkDomains.ChapterKey, null, book.VolumeId);
            await WriteAsync(fixture, book.WorkId, WorkDomains.ChapterKey, chapter, new()
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index),
                ["Characters"] = List([book.CharacterId])
            });
            await CreateAsync(fixture, book.WorkId, WorkDomains.BlueprintKey, null, book.VolumeId);
        }

        Assert.True((await fixture.Packager.PackAsync(book.WorkId, null, Token)).Packed);
        ComparePlots(fixture, book);
        await WriteAsync(fixture, book.WorkId, WorkDomains.PlotKey, book.SetupId, new()
        {
            ["EventType"] = WorkPlaceholders.Word(WorkPlotFields.ForeshadowReveal),
            ["PovCharacter"] = WorkPlaceholders.Word(book.CharacterId),
            ["Steps"] = Rows(("Conflict", "新冲突"), ("Result", "新结果"))
        });
        Assert.True((await fixture.Packager.PackAsync(book.WorkId, null, Token)).Packed);
        ComparePlots(fixture, book);
    }

    private static void ComparePlots(WorksFixture fixture, Book book)
    {
        foreach (WorkPackageSlice slice in fixture.Packages.Content(book.WorkId, book.VolumeId)!.Slices)
        {
            HashSet<string> cast = new(slice.Characters, StringComparer.Ordinal);
            List<string> plots = [];
            List<string> conflicts = [];
            List<string> setups = [];
            List<string> payoffs = [];

            foreach (WorkIndexEntry plot in fixture.Storage.Entries(book.WorkId, WorkDomains.PlotKey))
            {
                var fields = fixture.Entries.Read(book.WorkId, WorkDomains.PlotKey, plot.Id);

                if (!WorkPackageFields.Casts(fields, cast))
                {
                    continue;
                }

                plots.Add(plot.Id);

                if (WorkPackageFields.Conflicted(fields))
                {
                    conflicts.Add(plot.Id);
                }

                string kind = WorkPackageFields.Word(fields, "EventType");

                if (kind == WorkPlotFields.ForeshadowSetup || (kind.Length == 0 && !WorkPackageFields.Resolved(fields)))
                {
                    setups.Add(plot.Id);
                }
                else if (kind == WorkPlotFields.ForeshadowReveal || (kind.Length == 0 && WorkPackageFields.Resolved(fields)))
                {
                    payoffs.Add(plot.Id);
                }
            }

            Assert.Equal(plots, slice.Plots);
            Assert.Equal(conflicts, slice.Conflicts);
            Assert.Equal(setups, slice.ForeshadowSetups);
            Assert.Equal(payoffs, slice.ForeshadowPayoffs);
        }
    }

    [Fact]
    public async Task PlotIndexChangesDuringPackingRejectTheMixedSnapshot()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        string second = (await fixture.Structure.CreateChaptersAsync(book.WorkId, book.VolumeId, [8], Token))[8].Id;
        await WriteAsync(fixture, book.WorkId, WorkDomains.ChapterKey, second, new()
        {
            [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(8),
            ["Characters"] = List([book.CharacterId])
        });
        await CreateAsync(fixture, book.WorkId, WorkDomains.BlueprintKey, null, book.VolumeId);
        string added = string.Empty;
        InlineProgress progress = new(value =>
        {
            if (value.Done != 1)
            {
                return;
            }

            added = fixture.Structure.Declare(book.WorkId, WorkDomains.PlotKey, "新增剧情")!.Id;
            fixture.Entries.Write(book.WorkId, WorkDomains.PlotKey, added, new Dictionary<string, JsonElement>
            {
                ["Characters"] = List([book.CharacterId]),
                ["EventType"] = WorkPlaceholders.Word(WorkPlotFields.ForeshadowReveal)
            });
        });

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, progress, Token);

        Assert.False(report.Packed);
        Assert.Contains(report.Issues, issue => issue.RuleKey == WorkLedgerRules.FrameChanged);
        Assert.Null(fixture.Packages.Manifest(book.WorkId));
    }

    private sealed class InlineProgress(Action<WorkPackageProgress> report) : IProgress<WorkPackageProgress>
    {
        public void Report(WorkPackageProgress value) => report(value);
    }

    [Fact]
    public async Task TheWrittenStagingIsStillVerifiedInsteadOfTrustingThePreparedContent()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        bool corrupted = false;
        fixture.Store.AfterWrite = path =>
        {
            if (!path.StartsWith(fixture.Packages.Staging(book.WorkId), StringComparison.OrdinalIgnoreCase)
                || !Path.GetFileName(path).StartsWith(WorkPackages.ContentPrefix, StringComparison.Ordinal))
            {
                return;
            }

            string text = File.ReadAllText(path);
            File.WriteAllText(path, text.Replace(book.CharacterId, "Character-9999", StringComparison.Ordinal));
            corrupted = true;
        };

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.True(corrupted);
        Assert.False(report.Packed);
        Assert.Contains(report.Issues, issue => issue.RuleKey == WorkLedgerRules.PackageStagingMismatch);
        Assert.False(fixture.Packages.Packed(book.WorkId));
    }

    [Fact(Explicit = true)]
    public async Task ReportPackingPlotPropertiesAcrossManyChapters()
    {
        global::TY.Tests.Framework.Common.ProbeReport report = new("打包剧情属性");
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);

        for (int index = 0; index < 80; index++)
        {
            string plot = await CreateAsync(fixture, book.WorkId, WorkDomains.PlotKey, "Beginning");
            await WriteAsync(fixture, book.WorkId, WorkDomains.PlotKey, plot, new()
            {
                ["Characters"] = List([book.CharacterId]),
                ["Steps"] = Rows(("Conflict", "冲突"), ("Result", index % 2 == 0 ? "结果" : ""))
            });
        }

        for (int index = 8; index < 87; index++)
        {
            string chapter = await CreateAsync(fixture, book.WorkId, WorkDomains.ChapterKey, null, book.VolumeId);
            await WriteAsync(fixture, book.WorkId, WorkDomains.ChapterKey, chapter, new()
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(index),
                ["Characters"] = List([book.CharacterId])
            });
        }

        for (int round = 0; round <= report.Repeat; round++)
        {
            report.Warming = round == 0;
            fixture.Store.Reads.Clear();
            WorkPackageReport result = await report.MeasureAsync("C24 80章82剧情打包", () => fixture.Packager.PackAsync(book.WorkId, null, Token));
            Assert.True(result.Packed);
            report.Count("C24 读取", fixture.Store.Reads.Count);
            report.Output("全部打包内容", JsonSerializer.Serialize(fixture.Packages.Content(book.WorkId, book.VolumeId)));
            report.Output("全部问题", JsonSerializer.Serialize(result.Issues));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    [Fact]
    public async Task ACorruptNonHeadingFieldStillRequiresTheBackupWhenOnlyChapterTitlesAreNeeded()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        await fixture.PackAsync(book.WorkId, Token);
        string path = Path.Combine(fixture.Layout.PackageDirectory(book.WorkId), WorkPackages.ContentPrefix + book.VolumeId + WorkLayout.EntryExtension);
        string valid = File.ReadAllText(path);

        File.WriteAllText(path + ".bak", valid);
        File.WriteAllText(path, "{\"Slices\":[{\"Chapter\":\"Chapter-9999\",\"Title\":\"坏包标题\",\"Number\":9999}],\"Elements\":123}");

        Assert.DoesNotContain(fixture.Packages.Content(book.WorkId, book.VolumeId)!.Slices,
            slice => slice.Chapter == "Chapter-9999");

        fixture.Scope.Activate(book.WorkId, "测试作品");
        PreviewViewModel preview = fixture.ViewModelPreview();
        await preview.LoadCommand.ExecuteAsync(null);

        Assert.DoesNotContain(preview.Chapters, chapter => chapter.Id == "Chapter-9999");
        Assert.Contains(preview.Chapters, chapter => chapter.Id == book.ChapterId);
    }

    [Fact]
    public async Task FreshnessCanReuseTheManifestAlreadyReadWithoutReadingItAgain()
    {
        using WorksFixture fixture = new();
        Book book = await SeedAsync(fixture);
        await fixture.PackAsync(book.WorkId, Token);
        var expected = fixture.Packages.Freshness(book.WorkId);
        fixture.Store.Reads.Clear();

        WorkPackageManifest? manifest = fixture.Packages.Manifest(book.WorkId);
        var actual = fixture.Packages.Freshness(book.WorkId, manifest);

        Assert.Equal(expected, actual);
        Assert.Equal(Path.Combine(fixture.Layout.PackageDirectory(book.WorkId), WorkPackages.ManifestFileName),
            Assert.Single(fixture.Store.Reads, path => path.EndsWith(WorkPackages.ManifestFileName, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task PackingCompilesTwoLayersPlusTheThreeDesignDimensions()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.True(report.Packed, string.Join(" / ", Rules(report)));
        Assert.False(report.Blocked);
        Assert.Equal(1, report.Chapters);

        WorkPackageManifest manifest = fixture.Packages.Manifest(book.WorkId)!;

        Assert.Equal([book.VolumeId], manifest.Volumes);
        Assert.Equal(1, manifest.Chapters);
        Assert.Equal(WorkPackages.Compiled.Count, manifest.Domains.Count);
        Assert.DoesNotContain(WorkDomains.AnalysisKey, manifest.Domains.Keys);

        WorkPackageDesign design = fixture.Packages.Design(book.WorkId)!;

        Assert.Equal("黑", Assert.Single(design.Characters).Fields["HairColor"]);
        Assert.Contains("凡人不可飞行", Assert.Single(design.Rules).Fields["HardRules"], StringComparison.Ordinal);
        Assert.Equal("青石铺地", Assert.Single(design.Places).Fields["Description"]);

        Assert.Equal(book.BlueprintId, Assert.Single(fixture.Packages.Blueprints(book.WorkId)!.Rows).Id);

        WorkPackageContent content = fixture.Packages.Content(book.WorkId, book.VolumeId)!;

        Assert.Equal(book.VolumeId, content.Volume);
        Assert.Contains(WorkDomains.CharacterKey, content.Elements.Keys);
        Assert.Equal(
            book.CharacterId,
            Assert.Single(content.Elements[WorkDomains.CharacterKey]).Id);

        string[] files =
        [
            .. Directory
                .GetFiles(fixture.Layout.PackageDirectory(book.WorkId))
                .Select(Path.GetFileName)
                .Select(name => name!)
                .Order(StringComparer.Ordinal)
        ];

        Assert.Equal(
            [
                WorkPackages.BlueprintFileName,
                WorkPackages.ContentPrefix + book.VolumeId + WorkLayout.EntryExtension,
                WorkPackages.DesignFileName,
                WorkPackages.ManifestFileName
            ],
            files);
    }

    [Fact]
    public async Task TheChapterSliceComesFromTheEntriesAndCarriesTheThreeDerivedLists()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        WorkPackageSlice slice = fixture.Packages.Slice(book.WorkId, book.VolumeId, book.ChapterId)!;

        Assert.Equal(7, slice.Number);
        Assert.Equal([book.CharacterId], slice.Characters);
        Assert.Equal([book.PlaceId], slice.Places);
        Assert.Equal([book.BlueprintId], slice.Blueprints);

        Assert.Equal([book.SetupId, book.RevealId], slice.Plots.Order(StringComparer.Ordinal));
        Assert.Equal([book.SetupId], slice.ForeshadowSetups);
        Assert.Equal([book.RevealId], slice.ForeshadowPayoffs);
        Assert.Equal([book.RevealId], slice.Conflicts);
    }

    [Fact]
    public async Task TheSliceDrawsItsCastFromTheChapterAndTheRosterIsTheChapterRefs()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        string extra = await CreateAsync(fixture, book.WorkId, WorkDomains.CharacterKey);

        await WriteAsync(fixture, book.WorkId, WorkDomains.ChapterKey, book.ChapterId, new()
        {
            [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(7),
            ["Characters"] = List([book.CharacterId, extra]),
            ["Places"] = List([book.PlaceId])
        });

        string bare = (await fixture.Structure.CreateChaptersAsync(book.WorkId, book.VolumeId, [8], Token))[8].Id;

        await WriteAsync(fixture, book.WorkId, WorkDomains.ChapterKey, bare, new()
        {
            [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(8),
            ["Characters"] = List([book.CharacterId])
        });

        string own = await CreateAsync(fixture, book.WorkId, WorkDomains.BlueprintKey, null, book.VolumeId);

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        WorkPackageSlice planned = fixture.Packages.Slice(book.WorkId, book.VolumeId, book.ChapterId)!;

        Assert.Contains(extra, planned.Characters);
        Assert.Equal([book.CharacterId, extra], planned.Roster);

        WorkPackageSlice loose = fixture.Packages.Slice(book.WorkId, book.VolumeId, bare)!;

        Assert.Equal([own], loose.Blueprints);
        Assert.Equal([book.CharacterId], loose.Roster);
    }

    [Fact]
    public async Task AnErrorInThePreChecksStopsThePackAndTheContainmentCheckRunsAnyway()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry bare = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        WorkIndexEntry other = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        await WriteAsync(fixture, book.WorkId, WorkDomains.BlueprintKey, book.BlueprintId, new()
        {
            [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(book.ChapterId),
            ["Pov"] = WorkPlaceholders.Word(other.Id)
        });

        IReadOnlyList<AgentIssue> issues = fixture.Packager.Check(book.WorkId);

        Assert.Contains(WorkLedgerRules.PackageBeyondChapter, Keys(issues));
        Assert.Contains(WorkLedgerRules.PackageEmptyChapter, Keys(issues));

        Assert.Equal(
            AgentIssueSeverity.Warning,
            Assert.Single(issues, issue => issue.RuleKey == WorkLedgerRules.PackageEmptyChapter).Severity);

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.False(report.Packed);
        Assert.True(report.Blocked);
        Assert.False(fixture.Packages.Packed(book.WorkId));
        Assert.False(Directory.Exists(fixture.Packages.Staging(book.WorkId)));

        Assert.Equal(bare.Id, Assert.Single(issues, issue =>
            issue.RuleKey == WorkLedgerRules.PackageEmptyChapter).Arguments[0]);
    }

    [Fact]
    public async Task AnOrphanForeshadowingIsAWarningAndStillLetsThePackThrough()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await WriteAsync(fixture, book.WorkId, WorkDomains.PlotKey, book.RevealId, new()
        {
            ["EventType"] = WorkPlaceholders.Word(WorkPlotFields.ForeshadowReveal),
            ["PovCharacter"] = WorkPlaceholders.Word(book.CharacterId),
            ["Prerequisites"] = List([])
        });

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.True(report.Packed, string.Join(" / ", Rules(report)));
        Assert.Contains(WorkLedgerRules.PackageForeshadowNeverPaid, Rules(report));
        Assert.All(report.Issues, issue => Assert.NotEqual(AgentIssueSeverity.Error, issue.Severity));
    }

    [Fact]
    public async Task PackingTwiceLeavesNoStagingBehindAndTheLiveTreeIsSwappedNotDeleted()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        DateTimeOffset first = fixture.Packages.Manifest(book.WorkId)!.PackedAt;

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.True(fixture.Packages.Manifest(book.WorkId)!.PackedAt >= first);
        Assert.False(Directory.Exists(fixture.Packages.Staging(book.WorkId)));
        Assert.False(Directory.Exists(
            fixture.Layout.PackageDirectory(book.WorkId) + WorkPackages.RetiredSuffix));

        string body = File.ReadAllText(fixture.Layout.PackageDirectory(book.WorkId)
            + Path.DirectorySeparatorChar
            + WorkPackages.ManifestFileName);

        Assert.Contains(book.VolumeId, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheFreshnessOfEveryDomainIsAThreeWayStateAndTheOverallOneFollowsIt()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        Assert.Equal(WorkPackageState.Never, fixture.Packages.Overall(book.WorkId));
        Assert.All(
            fixture.Packages.Freshness(book.WorkId).Values,
            state => Assert.Equal(WorkPackageState.Never, state));

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.Equal(WorkPackageState.Latest, fixture.Packages.Overall(book.WorkId));

        await Task.Delay(20, Token);

        await WriteAsync(fixture, book.WorkId, WorkDomains.CharacterKey, book.CharacterId, new()
        {
            ["HairColor"] = WorkPlaceholders.Word("白")
        });

        Assert.Equal(WorkPackageState.Changed, fixture.Packages.Overall(book.WorkId));
        Assert.Equal(
            WorkPackageState.Changed,
            fixture.Packages.Freshness(book.WorkId)[WorkDomains.CharacterKey]);
        Assert.Equal(
            WorkPackageState.Latest,
            fixture.Packages.Freshness(book.WorkId)[WorkDomains.PlaceKey]);
    }

    [Fact]
    public async Task DeletingAnEntryMarksItsDomainChangedEvenThoughNoFileGotNewer()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.Equal(WorkPackageState.Latest, fixture.Packages.Overall(book.WorkId));

        Assert.True(await fixture.Removals.RemoveAsync(
            book.WorkId,
            WorkDomains.CharacterKey,
            book.CharacterId,
            Token));

        Assert.Equal(
            WorkPackageState.Changed,
            fixture.Packages.Freshness(book.WorkId)[WorkDomains.CharacterKey]);
        Assert.Equal(WorkPackageState.Changed, fixture.Packages.Overall(book.WorkId));
        Assert.Equal(
            WorkPackageState.Latest,
            fixture.Packages.Freshness(book.WorkId)[WorkDomains.PlaceKey]);
    }

    [Fact]
    public async Task ClearingThePackageTakesTheWholeTreeAndLeavesTheLedgerAlone()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await fixture.Packager.PackAsync(book.WorkId, null, Token);

        string volume = book.VolumeId;

        fixture.Ledger.Commit(
            book.WorkId,
            volume,
            new Dictionary<string, IReadOnlyList<WorkLedgerEntry>>(StringComparer.Ordinal)
            {
                [WorkLedger.CharacterStatesKey] = [Entry(book)]
            });

        fixture.Packages.Clear(book.WorkId);

        Assert.False(Directory.Exists(fixture.Layout.PackageDirectory(book.WorkId)));
        Assert.False(fixture.Packages.Packed(book.WorkId));
        Assert.Single(fixture.Ledger.Shard(book.WorkId, WorkLedger.CharacterStatesKey, volume));
        Assert.True(Directory.Exists(fixture.Layout.LedgerDirectory(book.WorkId)));
    }

    [Fact]
    public async Task PackingReportsProgressAndStopsWhenItIsCancelled()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        List<WorkPackageProgress> beats = [];

        await fixture.Packager.PackAsync(
            book.WorkId,
            new Progress(beats),
            Token);

        Assert.Contains(beats, beat => beat is { Done: 1, Total: 1 });

        using CancellationTokenSource cancelled = new();

        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Packager.PackAsync(book.WorkId, null, cancelled.Token));
    }

    [Fact]
    public async Task PackingChecksTheAllocationTheOutlineHoldsAndNotOneItWorksOutAfresh()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkPackageReport loose = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.DoesNotContain(WorkLedgerRules.AllocationTooManyPlots, Rules(loose));

        await OutlineAsync(fixture, book.WorkId, 1);

        WorkPackageReport tight = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.Contains(WorkLedgerRules.AllocationTooManyPlots, Rules(tight));
    }

    [Fact]
    public async Task AnOutlineWithoutAnAllocationLeavesPackingOnTheAutomaticCounts()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await CreateAsync(fixture, book.WorkId, WorkDomains.OutlineKey);

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.DoesNotContain(WorkLedgerRules.AllocationTooManyPlots, Rules(report));
        Assert.DoesNotContain(WorkLedgerRules.AllocationChapterMismatch, Rules(report));
    }

    [Fact]
    public async Task AChapterLeftOutsideItsVolumesRangeAfterAReallocationGetsCalledOut()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await OutlineAsync(fixture, book.WorkId, 40);

        WorkPackageReport inside = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.DoesNotContain(WorkLedgerRules.PackageChapterOutsideVolume, Rules(inside));

        fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == book.ChapterId).Number = 99;

            return true;
        });

        WorkPackageReport outside = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.Contains(WorkLedgerRules.PackageChapterOutsideVolume, Rules(outside));
    }

    [Fact]
    public async Task WithoutAnAllocationNobodyIsJudgedForBeingOutsideARangeThatDoesNotExist()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, entries =>
        {
            entries.Single(row => row.Id == book.ChapterId).Number = 99;

            return true;
        });

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.DoesNotContain(WorkLedgerRules.PackageChapterOutsideVolume, Rules(report));
    }

    [Fact]
    public async Task AHoleInsideAVolumesNumbersIsCalledOutAsAGapButDoesNotStopThePack()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        await OutlineAsync(fixture, book.WorkId, 40);

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        AgentIssue gap = Assert.Single(report.Issues, issue => issue.RuleKey == WorkLedgerRules.PackageChapterGap);

        Assert.Equal(AgentIssueSeverity.Warning, gap.Severity);
        Assert.Equal("1", gap.Arguments[0]);
        Assert.Equal("1、2、3、4、5、6", gap.Arguments[1]);
        Assert.True(report.Packed, string.Join(" / ", Rules(report)));
    }

    [Fact]
    public async Task TheChaptersNotLaidOutYetAfterTheLastOneAreNotAGap()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        for (int number = 1; number < 7; number++)
        {
            await fixture.Structure.CreateChaptersAsync(book.WorkId, book.VolumeId, [number], Token);
        }

        await OutlineAsync(fixture, book.WorkId, 40);

        Assert.DoesNotContain(WorkLedgerRules.PackageChapterGap, Keys(fixture.Packager.Check(book.WorkId)));
    }

    [Fact]
    public async Task TwoBlueprintsOnOneChapterStopThePackBecauseTheProseCouldNotPickOne()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Storage.Mutate(book.WorkId, WorkDomains.BlueprintKey, rows =>
        {
            rows.Add(new WorkIndexEntry { Id = "Blueprint-9999", ParentId = book.VolumeId, ChapterId = book.ChapterId });

            return true;
        });

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        AgentIssue repeated = Assert.Single(
            report.Issues,
            issue => issue.RuleKey == WorkLedgerRules.PackageBlueprintRepeated);

        Assert.Equal(AgentIssueSeverity.Error, repeated.Severity);
        Assert.Equal(book.ChapterId, repeated.Arguments[0]);
        Assert.False(report.Packed);
    }

    [Fact]
    public async Task AChapterWithoutABlueprintStopsThePackBecauseChaptersAndBlueprintsMustMatch()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        WorkIndexEntry bare = (await fixture.Structure.CreateAsync(
            book.WorkId,
            WorkDomains.ChapterKey,
            book.VolumeId,
            null,
            Token))!;

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        AgentIssue missing = Assert.Single(
            report.Issues,
            issue => issue.RuleKey == WorkLedgerRules.PackageChapterWithoutBlueprint);

        Assert.Equal(AgentIssueSeverity.Error, missing.Severity);
        Assert.Equal(bare.Id, missing.Arguments[0]);
        Assert.False(report.Packed);
    }

    [Fact]
    public async Task ABlueprintFiledUnderAnotherVolumeThanItsChapterIsCalledOut()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        string other = await CreateAsync(fixture, book.WorkId, WorkDomains.VolumeKey);

        fixture.Storage.Mutate(book.WorkId, WorkDomains.BlueprintKey, rows =>
        {
            rows.Single(row => row.Id == book.BlueprintId).ParentId = other;

            return true;
        });

        AgentIssue moved = Assert.Single(
            fixture.Packager.Check(book.WorkId),
            issue => issue.RuleKey == WorkLedgerRules.PackageBlueprintVolume);

        Assert.Equal([book.BlueprintId, other, book.ChapterId, book.VolumeId], moved.Arguments);
    }

    [Fact]
    public async Task AChapterWithoutANumberFieldStillClashesWithTheChapterThatClaimsItsNumber()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        string bare = (await fixture.Structure.CreateChaptersAsync(book.WorkId, book.VolumeId, [8], Token))[8].Id;

        fixture.Storage.Mutate(book.WorkId, WorkDomains.ChapterKey, rows =>
        {
            rows.Single(row => row.Id == book.ChapterId).Number = WorkIdentity.ChapterNumber(bare);

            return true;
        });

        Assert.Contains(
            fixture.Packager.Check(book.WorkId),
            issue => issue.RuleKey == WorkLedgerRules.PackageDuplicateNumber);
    }

    private static async Task OutlineAsync(WorksFixture fixture, string workId, int chapters)
    {
        WorkAllocationPlan plan = WorkAllocation.Allocate(
            [
                new WorkPlotEvent("Plot-0001", WorkPlotFields.ForeshadowSetup, "主线", "Beginning"),
                new WorkPlotEvent("Plot-0002", WorkPlotFields.ForeshadowReveal, "主线", "Ending")
            ],
            new WorkAllocationOptions { AskedChapters = chapters });

        fixture.SetScale(workId, plan);
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);

        foreach ((string key, JsonElement value) in WorkPlaceholders.Structure(WorkInjection.Describe(plan)))
        {
            fields[key] = value;
        }

        string outline = await CreateAsync(fixture, workId, WorkDomains.OutlineKey);

        await WriteAsync(fixture, workId, WorkDomains.OutlineKey, outline, fields);
    }

    [Fact]
    public async Task OnePackReadsEveryEntryFileAtMostOnce()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        HashSet<string> entries = new(StringComparer.Ordinal);

        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            foreach (WorkIndexEntry entry in fixture.Storage.Entries(book.WorkId, domain.Key))
            {
                entries.Add(fixture.Layout.EntryFile(book.WorkId, domain.Key, entry.Id));
            }
        }

        fixture.Store.Reads.Clear();

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        Assert.True(report.Packed, string.Join(" / ", Rules(report)));

        string[] read = [.. fixture.Store.Reads.Where(entries.Contains)];

        Assert.NotEmpty(read);
        Assert.Equal(read.Length, read.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task TwoPacksOfOneBookTakeTurnsInsteadOfSweepingEachOther()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        using Holding holding = new();

        Task<WorkPackageReport> first = fixture.Packager.PackAsync(book.WorkId, holding, Token);

        await holding.Entered.WaitAsync(Token);

        Assert.True(fixture.Scope.Holds(book.WorkId));

        List<WorkPackageProgress> beats = [];
        Task<WorkPackageReport> second;

        try
        {
            second = fixture.Packager.PackAsync(book.WorkId, new Progress(beats), Token);

            await Task.Delay(200, Token);

            Assert.False(second.IsCompleted);
            Assert.Empty(beats);
            Assert.True(Directory.Exists(fixture.Packages.Staging(book.WorkId)));
        }
        finally
        {
            holding.Release();
        }

        Assert.True((await first).Packed);
        Assert.True((await second).Packed);
        Assert.False(fixture.Scope.Holds(book.WorkId));
        Assert.NotEmpty(beats);
    }

    [Fact]
    public async Task ClearingWaitsForARunningPackInsteadOfPullingItsStagingAway()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        using Holding holding = new();

        Task<WorkPackageReport> packing = fixture.Packager.PackAsync(book.WorkId, holding, Token);

        await holding.Entered.WaitAsync(Token);

        Task clearing;

        try
        {
            clearing = fixture.Packager.ClearAsync(book.WorkId, Token);

            await Task.Delay(200, Token);

            Assert.False(clearing.IsCompleted);
            Assert.True(Directory.Exists(fixture.Packages.Staging(book.WorkId)));
        }
        finally
        {
            holding.Release();
        }

        Assert.True((await packing).Packed);

        await clearing;

        Assert.False(fixture.Packages.Packed(book.WorkId));
        Assert.False(Directory.Exists(fixture.Layout.PackageDirectory(book.WorkId)));
    }

    [Fact]
    public async Task ARetiringWorkCannotStartOrClearAPackage()
    {
        using WorksFixture fixture = new();

        Book book = await SeedAsync(fixture);

        fixture.Scope.Retire(book.WorkId);

        WorkPackageReport report = await fixture.Packager.PackAsync(book.WorkId, null, Token);

        await fixture.Packager.ClearAsync(book.WorkId, Token);

        Assert.Same(WorkPackageReport.Empty, report);
        Assert.Null(fixture.Packages.Manifest(book.WorkId));
        Assert.False(Directory.Exists(fixture.Packages.Staging(book.WorkId)));
        Assert.False(fixture.Scope.Holds(book.WorkId));
    }

    private sealed class Holding : IProgress<WorkPackageProgress>, IDisposable
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ManualResetEventSlim _gate = new(false);

        public Task Entered => _entered.Task;

        public void Report(WorkPackageProgress value)
        {
            _entered.TrySetResult();

            _gate.Wait(TimeSpan.FromSeconds(30));
        }

        public void Release()
        {
            _gate.Set();
        }

        public void Dispose()
        {
            _gate.Dispose();
        }
    }

    private sealed class Progress : IProgress<WorkPackageProgress>
    {
        private readonly List<WorkPackageProgress> _beats;

        public Progress(List<WorkPackageProgress> beats)
        {
            _beats = beats;
        }

        public void Report(WorkPackageProgress value)
        {
            _beats.Add(value);
        }
    }

    private sealed record Book(
        string WorkId,
        string VolumeId,
        string ChapterId,
        string BlueprintId,
        string CharacterId,
        string PlaceId,
        string WorldId,
        string SetupId,
        string RevealId);

    private static async Task<Book> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        string volume = await CreateAsync(fixture, work.Id, WorkDomains.VolumeKey);
        string character = await CreateAsync(fixture, work.Id, WorkDomains.CharacterKey);
        string place = await CreateAsync(fixture, work.Id, WorkDomains.PlaceKey);
        string world = await CreateAsync(fixture, work.Id, WorkDomains.WorldKey);
        string setup = await CreateAsync(fixture, work.Id, WorkDomains.PlotKey, "Beginning");
        string reveal = await CreateAsync(fixture, work.Id, WorkDomains.PlotKey, "Ending");
        string chapter = (await fixture.Structure.CreateChaptersAsync(work.Id, volume, [7], Token))[7].Id;
        string blueprint = await CreateAsync(fixture, work.Id, WorkDomains.BlueprintKey, null, volume);

        await WriteAsync(fixture, work.Id, WorkDomains.CharacterKey, character, new()
        {
            ["HairColor"] = WorkPlaceholders.Word("黑"),
            ["EyeColor"] = WorkPlaceholders.Word("琥珀"),
            ["Appearance"] = WorkPlaceholders.Word("清瘦")
        });

        await WriteAsync(fixture, work.Id, WorkDomains.PlaceKey, place, new()
        {
            ["Description"] = WorkPlaceholders.Word("青石铺地")
        });

        await WriteAsync(fixture, work.Id, WorkDomains.WorldKey, world, new()
        {
            ["HardRules"] = Rows(("Rule", "凡人不可飞行"), ("Reason", "灵气稀薄"))
        });

        await WriteAsync(fixture, work.Id, WorkDomains.PlotKey, setup, new()
        {
            ["EventType"] = WorkPlaceholders.Word(WorkPlotFields.ForeshadowSetup),
            ["PovCharacter"] = WorkPlaceholders.Word(character)
        });

        await WriteAsync(fixture, work.Id, WorkDomains.PlotKey, reveal, new()
        {
            ["EventType"] = WorkPlaceholders.Word(WorkPlotFields.ForeshadowReveal),
            ["PovCharacter"] = WorkPlaceholders.Word(character),
            ["Prerequisites"] = List([setup]),
            ["Steps"] = Rows(("Title", "对峙"), ("Conflict", "剑锋相对"), ("Result", "揭开身世"))
        });

        await WriteAsync(fixture, work.Id, WorkDomains.ChapterKey, chapter, new()
        {
            [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(7),
            ["Characters"] = List([character]),
            ["Places"] = List([place])
        });

        await WriteAsync(fixture, work.Id, WorkDomains.BlueprintKey, blueprint, new()
        {
            [WorkEntries.BlueprintChapterField] = WorkPlaceholders.Word(chapter),
            ["Pov"] = WorkPlaceholders.Word(character)
        });

        return new Book(work.Id, volume, chapter, blueprint, character, place, world, setup, reveal);
    }

    private static async Task<string> CreateAsync(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string? categoryKey = null,
        string? parentId = null)
    {
        WorkIndexEntry entry = (await fixture.Structure.CreateAsync(
            workId,
            domainKey,
            parentId,
            categoryKey,
            Token))!;

        return entry.Id;
    }

    private static async Task WriteAsync(
        WorksFixture fixture,
        string workId,
        string domainKey,
        string entryId,
        Dictionary<string, JsonElement> fields)
    {
        await fixture.Entries.WriteAsync(workId, domainKey, entryId, fields, null, null, Token);
    }

    private static WorkLedgerEntry Entry(Book book)
    {
        WorkLedgerEntry entry = new() { Chapter = book.ChapterId };

        entry.Fields["Character"] = WorkPlaceholders.Word(book.CharacterId);

        return entry;
    }

    private static IReadOnlyList<string> Keys(IReadOnlyList<AgentIssue> issues)
    {
        return [.. issues.Select(issue => issue.RuleKey)];
    }

    private static IReadOnlyList<string> Rules(WorkPackageReport report)
    {
        return Keys(report.Issues);
    }

    private static JsonElement List(IReadOnlyList<string> values)
    {
        using JsonDocument document = JsonDocument.Parse(
            "[" + string.Join(",", values.Select(value => "\"" + value + "\"")) + "]");

        return document.RootElement.Clone();
    }

    private static JsonElement Rows(params (string Key, string Value)[] fields)
    {
        string body = string.Join(",", fields.Select(field => "\"" + field.Key + "\":\"" + field.Value + "\""));

        using JsonDocument document = JsonDocument.Parse("[{" + body + "}]");

        return document.RootElement.Clone();
    }
}
