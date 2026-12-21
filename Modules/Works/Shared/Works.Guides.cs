using TY.Framework.UI.Guides;

namespace TY.Modules.Works;

public static class WorksGuides
{
    public static GuideTopic Package => new(
        WorksText.LeafPackage,
        [
            new GuideNote(WorksPlanText.ScaleTitle, WorksPlanText.HintScaleNumbering),
            new GuideNote(WorksPackageText.SectionPackage, WorksPackageText.HintPackage),
            new GuideNote(WorksPackageText.FieldPackageState, WorksPackageText.HintPackageState),
            new GuideNote(WorksPackageText.SectionPackageDomains, WorksPackageText.HintPackageDomains),
            new GuideNote(WorksPackageText.SectionPackageChecks, WorksPackageText.HintPackageCheck),
            new GuideNote(WorksPackageText.ButtonPackClear, WorksPackageText.HintPackageClear)
        ]);

    public static GuideTopic Preview => new(
        WorksText.LeafPreview,
        [
            new GuideNote(WorksPackageText.SectionPreviewPick, WorksPackageText.HintPreview),
            new GuideNote(WorksPackageText.SectionPreviewBudget, WorksPackageText.HintPreviewBudget),
            new GuideNote(WorksPackageText.FieldPreviewTier, WorksPackageText.HintPreviewTier),
            new GuideNote(WorksPackageText.SectionPreviewInjection, WorksPackageText.HintPreviewInjection),
            new GuideNote(WorksPackageText.NonePreviewGroup, WorksPackageText.HintPreviewSection)
        ]);

    public static GuideTopic Tracking => new(
        WorksLedgerText.LeafTracking,
        [
            new GuideNote(WorksLedgerText.LeafTracking, WorksLedgerText.HintTracking),
            new GuideNote(WorksLedgerText.SectionLedgerEntities, WorksLedgerText.HintTrackingEntities),
            new GuideNote(WorksLedgerText.ButtonLedgerMerge, WorksLedgerText.HintTrackingMerge),
            new GuideNote(WorksLedgerText.ButtonLedgerPromote, WorksLedgerText.HintTrackingPromote),
            new GuideNote(WorksLedgerText.SectionLedgerRecords, WorksLedgerText.HintTrackingRecords),
            new GuideNote(WorksLedgerText.SectionLedgerFaults, WorksLedgerText.HintTrackingFaults),
            new GuideNote(WorksLedgerText.SectionLedgerGaps, WorksLedgerText.HintTrackingGaps),
            new GuideNote(WorksLedgerText.SectionLedgerDigests, WorksLedgerText.HintTrackingDigests),
            new GuideNote(WorksLedgerText.SectionLedgerIndexes, WorksLedgerText.HintTrackingIndexes),
            new GuideNote(WorksLedgerText.SectionLedgerUnbooked, WorksLedgerText.HintTrackingUnbooked),
            new GuideNote(WorksLedgerText.SectionLedgerLoose, WorksLedgerText.HintTrackingLoose),
            new GuideNote(WorksLedgerText.SectionLedgerShaky, WorksLedgerText.HintTrackingShaky),
            new GuideNote(WorksLedgerText.SectionLedgerStale, WorksLedgerText.HintLedgerStale)
        ]);

    public static GuideTopic Audit => new(
        WorksText.LeafAudit,
        [
            new GuideNote(WorksPackageText.SectionAudit, WorksPackageText.HintAudit),
            new GuideNote(WorksPackageText.SectionAuditFindings, WorksPackageText.HintAuditFindings),
            new GuideNote(WorksPackageText.ButtonAuditIgnore, WorksPackageText.HintAuditIgnore)
        ]);
}
