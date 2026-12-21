using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class PackagingChecksTests
{
    [Fact]
    public void EveryPackagingAndAllocationRuleSitsOnExactlyOneCard()
    {
        string[] judged =
        [
            .. WorkLedgerRules.Packaging.Select(rule => rule.Key),
            .. WorkLedgerRules.Allocation.Select(rule => rule.Key)
        ];

        foreach (string rule in judged)
        {
            int carded = PackagingChecks.All.Count(group => group.Rules.Contains(rule, StringComparer.Ordinal));
            int gated = PackagingChecks.Gates.Contains(rule, StringComparer.Ordinal) ? 1 : 0;

            Assert.Equal(1, carded + gated);
        }

        Assert.Equal(
            judged.Order(StringComparer.Ordinal),
            PackagingChecks.All
                .SelectMany(group => group.Rules)
                .Concat(PackagingChecks.Gates)
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            PackagingChecks.All.Count,
            PackagingChecks.All.Select(group => group.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(PackagingChecks.All, group => Assert.False(string.IsNullOrWhiteSpace(group.Name)));
        Assert.Equal(
            ["Staging"],
            PackagingChecks.All.Where(group => group.AtPack).Select(group => group.Key));
    }

    [Fact]
    public void ACardSaysWhetherItPassedHowManyErrorsAndWarningsItHoldsAndListsThem()
    {
        AgentIssue missing = WorkLedgerRules.Issue(WorkLedgerRules.PackageChapterReference, "Chapter-0001", "Character-0404");
        AgentIssue empty = WorkLedgerRules.Issue(WorkLedgerRules.PackageEmptyChapter, "Chapter-0002");
        AgentIssue repeated = WorkLedgerRules.Issue(WorkLedgerRules.PackageDuplicateNumber, "3", "Chapter-0003");
        AgentIssue outside = WorkLedgerRules.Issue(
            WorkLedgerRules.PackageChapterOutsideVolume,
            "Chapter-0004",
            "9",
            "1",
            "1-5");

        PackagingCheck[] cards =
        [
            .. PackagingChecks.Cards([missing, empty, repeated, outside], false, Filled)
        ];

        PackagingCheck references = cards.Single(card => card.Key == "References");
        PackagingCheck elements = cards.Single(card => card.Key == "Elements");
        PackagingCheck numbering = cards.Single(card => card.Key == "Numbering");

        Assert.Equal(WorksPackageText.SummaryCheckErrors(WorkAllocation.Count(1)), references.Summary);
        Assert.Equal([WorkLedgerRules.Message(missing)], references.Findings);
        Assert.Equal(WorksPackageText.SummaryCheckWarnings(WorkAllocation.Count(1)), elements.Summary);
        Assert.Equal(
            WorksPackageText.SummaryCheckBoth(WorkAllocation.Count(1), WorkAllocation.Count(1)),
            numbering.Summary);
        Assert.Equal(2, numbering.Findings.Count);
        Assert.Equal(
            WorksPackageText.SummaryCheckPassed,
            cards.Single(card => card.Key == "Scope").Summary);
        Assert.Equal(
            WorksPackageText.SummaryCheckAtPack,
            cards.Single(card => card.Key == "Staging").Summary);
    }

    [Fact]
    public void TheStagingCardOnlyPassesOrFailsOnceAPackHasReallyStaged()
    {
        AgentIssue mismatch = WorkLedgerRules.Issue(WorkLedgerRules.PackageStagingMismatch, "Volume-0001", "Plot-0009");

        Assert.Equal(
            WorksPackageText.SummaryCheckPassed,
            PackagingChecks.Cards([], true, Filled).Single(card => card.Key == "Staging").Summary);
        Assert.Equal(
            WorksPackageText.SummaryCheckErrors(WorkAllocation.Count(1)),
            PackagingChecks.Cards([mismatch], true, Filled).Single(card => card.Key == "Staging").Summary);
        Assert.Equal(
            WorksPackageText.SummaryCheckAtPack,
            PackagingChecks.Cards([], false, Filled).Single(card => card.Key == "Staging").Summary);
    }

    [Fact]
    public void ACardWhoseDomainsAreAllEmptySaysSoInsteadOfClaimingAPass()
    {
        PackagingCheck[] bare = [.. PackagingChecks.Cards([], false, Empty)];

        Assert.All(
            bare.Where(card => card.Key != "Staging"),
            card => Assert.Equal(WorksPackageText.SummaryCheckNothing, card.Summary));
        Assert.Equal(
            WorksPackageText.SummaryCheckAtPack,
            bare.Single(card => card.Key == "Staging").Summary);
    }

    [Fact]
    public void NeitherGateIsACardBecauseBothAreTheAbsenceOfAnythingToCheck()
    {
        Assert.Equal(
            [WorkLedgerRules.PackageEmptyWork, WorkLedgerRules.PackageNothingToPack],
            PackagingChecks.Gates);

        string[] carded = [.. PackagingChecks.All.SelectMany(group => group.Rules)];

        Assert.DoesNotContain(WorkLedgerRules.PackageEmptyWork, carded);
        Assert.DoesNotContain(WorkLedgerRules.PackageNothingToPack, carded);

        Assert.Empty(PackagingChecks.Gated([]));
        Assert.Empty(PackagingChecks.Gated(
            [WorkLedgerRules.Issue(WorkLedgerRules.PackageEmptyChapter, "Chapter-0001")]));

        foreach (string key in PackagingChecks.Gates)
        {
            AgentIssue gate = WorkLedgerRules.Issue(key);

            Assert.Equal(WorkLedgerRules.Message(gate), PackagingChecks.Gated([gate]));
            Assert.All(
                PackagingChecks.Cards([gate], false, Empty),
                card => Assert.Empty(card.Findings));
        }
    }

    [Fact]
    public void EveryCardNamesTheDomainsItReads()
    {
        Assert.All(PackagingChecks.All, group => Assert.NotEmpty(group.Subjects));
        Assert.All(
            PackagingChecks.All.SelectMany(group => group.Subjects).Distinct(StringComparer.Ordinal),
            subject => Assert.Contains(subject, WorkPackages.Compiled));
    }

    private static IReadOnlyDictionary<string, int> Filled { get; } =
        WorkPackages.Compiled.ToDictionary(key => key, _ => 1, StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, int> Empty { get; } =
        WorkPackages.Compiled.ToDictionary(key => key, _ => 0, StringComparer.Ordinal);
}
