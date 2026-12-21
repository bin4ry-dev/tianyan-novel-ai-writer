using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record PackagingCheckGroup(string Key, string Name, IReadOnlyList<string> Rules)
{
    public bool AtPack { get; init; }

    public IReadOnlyList<string> Subjects { get; init; } = [];
}

public sealed record PackagingCheck(string Key, string Name, string Summary, IReadOnlyList<string> Findings);

public sealed record PackagingCheckRow(PackagingCheck Left, PackagingCheck? Right)
{
    public bool HasRight => Right is not null;
}

public static class PackagingChecks
{
    public static IReadOnlyList<string> Gates { get; } =
    [
        WorkLedgerRules.PackageEmptyWork,
        WorkLedgerRules.PackageNothingToPack
    ];

    public static IReadOnlyList<PackagingCheckGroup> All { get; } =
    [
        new PackagingCheckGroup(
            "References",
            WorksPackageText.CheckReferences,
            [
                WorkLedgerRules.PackageVolumeReference,
                WorkLedgerRules.PackageChapterReference,
                WorkLedgerRules.PackageBlueprintReference
            ])
        {
            Subjects = [WorkDomains.VolumeKey, WorkDomains.ChapterKey, WorkDomains.BlueprintKey]
        },
        new PackagingCheckGroup(
            "Attachment",
            WorksPackageText.CheckAttachment,
            [
                WorkLedgerRules.PackageChapterWithoutVolume,
                WorkLedgerRules.PackageBlueprintWithoutChapter,
                WorkLedgerRules.PackageChapterWithoutBlueprint,
                WorkLedgerRules.PackageBlueprintRepeated,
                WorkLedgerRules.PackageBlueprintVolume
            ])
        {
            Subjects = [WorkDomains.ChapterKey, WorkDomains.BlueprintKey]
        },
        new PackagingCheckGroup(
            "Numbering",
            WorksPackageText.CheckNumbering,
            [
                WorkLedgerRules.FrameChanged,
                WorkLedgerRules.PackageDuplicateNumber,
                WorkLedgerRules.PackageChapterGap,
                WorkLedgerRules.PackageChapterOutsideVolume
            ])
        {
            Subjects = [WorkDomains.ChapterKey]
        },
        new PackagingCheckGroup("Scope", WorksPackageText.CheckScope, [WorkLedgerRules.PackageBeyondChapter])
        {
            Subjects = [WorkDomains.BlueprintKey]
        },
        new PackagingCheckGroup(
            "Elements",
            WorksPackageText.CheckElements,
            [WorkLedgerRules.PackageEmptyChapter, WorkLedgerRules.PackageEntityUnused])
        {
            Subjects = [WorkDomains.ChapterKey]
        },
        new PackagingCheckGroup(
            "Foreshadowing",
            WorksPackageText.CheckForeshadowing,
            [WorkLedgerRules.PackageForeshadowNeverPaid])
        {
            Subjects = [WorkDomains.PlotKey]
        },
        new PackagingCheckGroup("Conflicts", WorksPackageText.CheckConflicts, [WorkLedgerRules.PackageConflictNeverTouched])
        {
            Subjects = [WorkDomains.PlotKey]
        },
        new PackagingCheckGroup(
            "Allocation",
            WorksPackageText.CheckAllocation,
            [
                .. WorkLedgerRules.Allocation.Select(rule => rule.Key),
                WorkLedgerRules.PackagePlotUnplaced
            ])
        {
            Subjects = [WorkDomains.PlotKey]
        },
        new PackagingCheckGroup("Staging", WorksPackageText.CheckStaging, [WorkLedgerRules.PackageStagingMismatch])
        {
            AtPack = true,
            Subjects = [WorkDomains.ChapterKey]
        }
    ];

    public static string Gated(IReadOnlyList<AgentIssue> issues)
    {
        foreach (AgentIssue issue in issues)
        {
            if (Gates.Contains(issue.RuleKey, StringComparer.Ordinal))
            {
                return WorkLedgerRules.Message(issue);
            }
        }

        return string.Empty;
    }

    public static IReadOnlyList<PackagingCheck> Cards(
        IReadOnlyList<AgentIssue> issues,
        bool staged,
        IReadOnlyDictionary<string, int> counts)
    {
        List<PackagingCheck> cards = new(All.Count);

        foreach (PackagingCheckGroup group in All)
        {
            AgentIssue[] found =
            [
                .. issues.Where(issue => group.Rules.Contains(issue.RuleKey, StringComparer.Ordinal))
            ];

            cards.Add(new PackagingCheck(
                group.Key,
                group.Name,
                Summary(group, found, staged, counts),
                [.. found.Select(WorkLedgerRules.Message)]));
        }

        return cards;
    }

    private static string Summary(
        PackagingCheckGroup group,
        IReadOnlyList<AgentIssue> found,
        bool staged,
        IReadOnlyDictionary<string, int> counts)
    {
        if (found.Count > 0)
        {
            return Counted(found);
        }

        if (group.AtPack && !staged)
        {
            return WorksPackageText.SummaryCheckAtPack;
        }

        return Bare(group, counts)
            ? WorksPackageText.SummaryCheckNothing
            : WorksPackageText.SummaryCheckPassed;
    }

    private static bool Bare(PackagingCheckGroup group, IReadOnlyDictionary<string, int> counts)
    {
        return group.Subjects.Count > 0
            && group.Subjects.All(subject => counts.GetValueOrDefault(subject) == 0);
    }

    private static string Counted(IReadOnlyList<AgentIssue> found)
    {
        int errors = found.Count(issue => issue.Severity == AgentIssueSeverity.Error);
        int warnings = found.Count - errors;

        if (errors > 0 && warnings > 0)
        {
            return WorksPackageText.SummaryCheckBoth(
                WorkAllocation.Count(errors),
                WorkAllocation.Count(warnings));
        }

        return errors > 0
            ? WorksPackageText.SummaryCheckErrors(WorkAllocation.Count(errors))
            : WorksPackageText.SummaryCheckWarnings(WorkAllocation.Count(warnings));
    }
}
