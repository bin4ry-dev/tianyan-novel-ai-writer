using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Dialogs;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Works;

public class PackagingViewModelTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OpeningThePageRunsTheChecksAndListsOneCardPerKindWithoutAButton()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.StatusPackageNever, viewModel.State);
        Assert.Empty(viewModel.Products);
        Assert.Equal(
            PackagingChecks.All.Select(group => group.Key),
            viewModel.Checks.Select(check => check.Key));
        Assert.Equal((PackagingChecks.All.Count + 1) / 2, viewModel.CheckRows.Count);
        Assert.Equal(WorksPackageText.SummaryCheckAtPack, Card(viewModel, "Staging").Summary);
        Assert.Null(typeof(PackagingViewModel).GetProperty("CheckCommand"));
    }

    [Fact]
    public async Task AWorkWithoutOneChapterSaysSoAboveTheButtonsNotOnACheckCard()
    {
        using WorksFixture fixture = new();

        await SeedAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksLedgerText.NoticePackageNothingToPack, viewModel.Notice);
        Assert.Empty(viewModel.Status);
        Assert.DoesNotContain("Content", viewModel.Checks.Select(check => check.Key));
        Assert.All(viewModel.Checks, check => Assert.Empty(check.Findings));
        Assert.Equal(WorksPackageText.SummaryCheckNothing, Card(viewModel, "Numbering").Summary);
        Assert.Equal(WorksPackageText.SummaryCheckNothing, Card(viewModel, "Elements").Summary);
        Assert.Equal(WorksPackageText.SummaryCheckNothing, Card(viewModel, "Allocation").Summary);
        Assert.Equal(WorksPackageText.SummaryCheckPassed, Card(viewModel, "References").Summary);
    }

    [Fact]
    public async Task AWorkWithNothingAtAllIsToldToGoDesignBeforeItIsToldAboutChapters()
    {
        using WorksFixture fixture = new();

        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksLedgerText.NoticePackageEmptyWork, viewModel.Notice);
        Assert.All(viewModel.Domains, domain => Assert.Equal(
            WorksPackageText.SummaryPackageEntries(WorkAllocation.Count(0)),
            domain.Entries));
        Assert.All(
            viewModel.Checks.Where(check => check.Key != "Staging"),
            check => Assert.Equal(WorksPackageText.SummaryCheckNothing, check.Summary));

        await viewModel.PackCommand.ExecuteAsync(null);

        Assert.False(fixture.Packages.Packed(work.Id));
        Assert.Equal(WorksLedgerText.NoticePackageEmptyWork, Assert.Single(fixture.Confirm.Asked).Message);
    }

    [Fact]
    public async Task PackingAWorkWithoutOneChapterIsRefusedAndSaidOutLoud()
    {
        using WorksFixture fixture = new();

        string workId = await SeedAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);

        Assert.False(fixture.Packages.Packed(workId));
        Assert.Equal(WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(1)), viewModel.Status);
        Assert.Equal(WorksPackageText.StatusPackageNever, viewModel.State);
        Assert.Equal(WorksLedgerText.NoticePackageNothingToPack, viewModel.Notice);
        Assert.Empty(viewModel.Products);

        ConfirmRequest told = Assert.Single(fixture.Confirm.Asked);

        Assert.Equal(WorksPackageText.SectionPackage, told.Title);
        Assert.False(told.ShowsCancelButton);
        Assert.Equal(WorksLedgerText.NoticePackageNothingToPack, told.Message);
    }

    [Fact]
    public async Task PackingFillsTheProductListAndTurnsTheStateToLatest()
    {
        using WorksFixture fixture = new();

        string workId = await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);

        Assert.StartsWith(WorksPackageText.StatusPackageLatest, viewModel.State, StringComparison.Ordinal);
        Assert.Contains(WorksPackageText.SummaryPackageDesign, viewModel.Products);
        Assert.Contains(WorksPackageText.SummaryPackageBlueprint, viewModel.Products);
        Assert.Equal(WorksPackageText.StatusPackageDone(WorkAllocation.Count(1)), viewModel.Status);
        Assert.Empty(viewModel.Notice);
        Assert.Equal(WorksPackageText.SummaryCheckPassed, Card(viewModel, "Staging").Summary);
        Assert.True(fixture.Packages.Packed(workId));
        Assert.Empty(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task ThePackedStateCarriesTheTimeOfThatPackNotOneTimePerDomain()
    {
        using WorksFixture fixture = new();

        await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);

        Assert.NotEqual(WorksPackageText.StatusPackageLatest, viewModel.State);
        Assert.StartsWith(WorksPackageText.StatusPackageLatest, viewModel.State, StringComparison.Ordinal);
        Assert.Equal(WorkPackages.Compiled.Count, viewModel.Domains.Count);
        Assert.All(
            viewModel.Domains,
            domain => Assert.Equal(WorksPackageText.StatusDomainLatest, domain.State));
        Assert.Null(typeof(PackagingDomain).GetProperty("Packed"));
    }

    [Fact]
    public async Task EditingAnalysisLeavesThePackageAloneBecauseItIsNeverCompiled()
    {
        using WorksFixture fixture = new();

        string workId = await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);

        WorkIndexEntry analysis = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.AnalysisKey,
            null,
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.AnalysisKey,
            analysis.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            "手法",
            null,
            Token);

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.StartsWith(WorksPackageText.StatusPackageLatest, viewModel.State, StringComparison.Ordinal);
        Assert.Equal(WorkPackageState.Latest, fixture.Packages.Overall(workId));
        Assert.DoesNotContain(
            WorkDomains.AnalysisKey,
            viewModel.Domains.Select(domain => domain.Key));
    }

    [Fact]
    public async Task ClearingTakesThePackageAwayAndSaysTheLedgerStayed()
    {
        using WorksFixture fixture = new();

        string workId = await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);
        await viewModel.ClearCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.StatusPackageCleared, viewModel.Status);
        Assert.Equal(WorksPackageText.StatusPackageNever, viewModel.State);
        Assert.Empty(viewModel.Notice);
        Assert.Empty(viewModel.Progress);
        Assert.Equal(WorksPackageText.SummaryCheckAtPack, Card(viewModel, "Staging").Summary);
        Assert.False(Directory.Exists(fixture.Layout.PackageDirectory(workId)));
    }

    [Fact]
    public async Task EveryFindingLandsOnTheCardOfItsOwnKindAndLeavesThePackageAlone()
    {
        using WorksFixture fixture = new();

        string workId = await SeedAsync(fixture);

        await fixture.Structure.CreateAsync(workId, WorkDomains.ChapterKey, Volume(fixture, workId), null, Token);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);

        PackagingCheck elements = Card(viewModel, "Elements");

        Assert.Equal(WorksPackageText.SummaryCheckWarnings(WorkAllocation.Count(1)), elements.Summary);
        Assert.Single(elements.Findings);
        Assert.Empty(Card(viewModel, "References").Findings);
        Assert.Empty(viewModel.Notice);
        Assert.False(fixture.Packages.Packed(workId));
    }

    [Fact]
    public async Task ABlockedPackShowsItsErrorsOnTheCardsAndLeavesTheStagingCheckUnrun()
    {
        using WorksFixture fixture = new();

        string workId = await SeedAsync(fixture);

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            Volume(fixture, workId),
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["Characters"] = WorkPlaceholders.Words(["Character-0404"])
            },
            null,
            null,
            Token);

        await fixture.CoverAsync(workId, Token);

        PackagingViewModel viewModel = Create(fixture);

        await viewModel.LoadCommand.ExecuteAsync(null);
        await viewModel.PackCommand.ExecuteAsync(null);

        Assert.False(fixture.Packages.Packed(workId));
        Assert.Equal(WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(1)), viewModel.Status);
        Assert.Equal(
            WorksPackageText.SummaryCheckErrors(WorkAllocation.Count(1)),
            Card(viewModel, "References").Summary);
        Assert.Equal(WorksPackageText.SummaryCheckAtPack, Card(viewModel, "Staging").Summary);
        Assert.Single(fixture.Confirm.Asked);
    }

    [Fact]
    public async Task AReportHandedOverFromTheConversationStaysOnTheCardsUntilTheNextLoad()
    {
        using WorksFixture fixture = new();

        string workId = await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        AgentIssue mismatch = WorkLedgerRules.Issue(WorkLedgerRules.PackageStagingMismatch, "Volume-0001", "Plot-0009");

        viewModel.Expect(new WorkPackageReport(false, 0, [mismatch]));

        Assert.Equal(WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(1)), viewModel.Status);

        await viewModel.LoadCommand.ExecuteAsync(null);

        PackagingCheck staging = Card(viewModel, "Staging");

        Assert.Equal(WorksPackageText.SummaryCheckErrors(WorkAllocation.Count(1)), staging.Summary);
        Assert.Equal(WorkLedgerRules.Message(mismatch), Assert.Single(staging.Findings));

        await viewModel.LoadCommand.ExecuteAsync(null);

        Assert.Equal(WorksPackageText.SummaryCheckAtPack, Card(viewModel, "Staging").Summary);
        Assert.False(fixture.Packages.Packed(workId));
    }

    [Fact]
    public async Task LoadingAndPackingFillTheBoundListsFromTheInterfaceThread()
    {
        using WorksFixture fixture = new();

        await ChapteredAsync(fixture);

        PackagingViewModel viewModel = Create(fixture);

        await UIThread.RunAsync(async () =>
        {
            IReadOnlyList<ICollectionView> bound = UIThread.Watch(
                viewModel.Products,
                viewModel.Domains,
                viewModel.Checks,
                viewModel.CheckRows);

            await viewModel.LoadCommand.ExecuteAsync(null);
            await viewModel.PackCommand.ExecuteAsync(null);
            await viewModel.ClearCommand.ExecuteAsync(null);

            Assert.Equal(4, bound.Count);
        });

        Assert.Equal(PackagingChecks.All.Count, viewModel.Checks.Count);
        Assert.NotEmpty(viewModel.Domains);
    }

    private static PackagingCheck Card(PackagingViewModel viewModel, string key)
    {
        return viewModel.Checks.Single(check => check.Key == key);
    }

    private static PackagingViewModel Create(WorksFixture fixture)
    {
        return fixture.ViewModelPackaging();
    }

    private static string Volume(WorksFixture fixture, string workId)
    {
        return fixture.Storage.Entries(workId, WorkDomains.VolumeKey)[0].Id;
    }

    private static async Task<string> SeedAsync(WorksFixture fixture)
    {
        WorkItem work = await fixture.CreateAsync(Token);

        fixture.Scope.Activate(work.Id, work.Title);

        await fixture.Structure.CreateAsync(work.Id, WorkDomains.VolumeKey, null, null, Token);

        return work.Id;
    }

    private static async Task<string> ChapteredAsync(WorksFixture fixture)
    {
        string workId = await SeedAsync(fixture);

        WorkIndexEntry character = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.CharacterKey,
            null,
            null,
            Token))!;

        WorkIndexEntry chapter = (await fixture.Structure.CreateAsync(
            workId,
            WorkDomains.ChapterKey,
            Volume(fixture, workId),
            null,
            Token))!;

        await fixture.Entries.WriteAsync(
            workId,
            WorkDomains.ChapterKey,
            chapter.Id,
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [WorkEntries.ChapterNumberField] = WorkPlaceholders.Number(1),
                ["Characters"] = WorkPlaceholders.Words([character.Id])
            },
            null,
            null,
            Token);

        await fixture.CoverAsync(workId, Token);

        return workId;
    }
}
