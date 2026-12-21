using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public static class WorksPackageText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Works.Resources.WorksPackageText");

    public static string SectionPackageDomains => Manager.Text();

    public static string SectionPreviewPick => Manager.Text();

    public static string SectionPreviewBudget => Manager.Text();

    public static string SectionPreviewInjection => Manager.Text();

    public static string SectionPreviewConstraints => Manager.Text();

    public static string SectionPreviewPlan => Manager.Text();

    public static string SectionPreviewSkeleton => Manager.Text();

    public static string SectionPreviewReferences => Manager.Text();

    public static string SectionPreviewBackground => Manager.Text();

    public static string SectionPreviewMemory => Manager.Text();

    public static string SectionPreviewTask => Manager.Text();

    public static string SectionPreviewSystem => Manager.Text();

    public static string FieldPreviewVolume => Manager.Text();

    public static string FieldPreviewChapter => Manager.Text();

    public static string FieldPreviewTier => Manager.Text();

    public static string FieldPreviewFitted => Manager.Text();

    public static string FieldPreviewChain => Manager.Text();

    public static string FieldPreviewRaw => Manager.Text();

    public static string NonePreviewGroup => Manager.Text();

    public static string NonePreviewChapter => Manager.Text();

    public static string StatusPreviewReady => Manager.Text();

    public static string StatusPreviewAsks => Manager.Text();

    public static string StatusPreviewBlocked => Manager.Text();

    public static string StatusPreviewComposing => Manager.Text();

    public static string StatusPreviewFailed => Manager.Text();

    public static string TierPreviewFull => Manager.Text();

    public static string TierPreviewLeanMemory => Manager.Text();

    public static string TierPreviewDigestMemory => Manager.Text();

    public static string TierPreviewNoMemory => Manager.Text();

    public static string TierPreviewLeanDesign => Manager.Text();

    public static string TierPreviewTrimmedDesign => Manager.Text();

    public static string TierPreviewBlocked => Manager.Text();

    public static string HintPackage => Manager.Text();

    public static string HintPackageState => Manager.Text();

    public static string HintPackageDomains => Manager.Text();

    public static string HintPackageCheck => Manager.Text();

    public static string HintPackageClear => Manager.Text();

    public static string HintPreview => Manager.Text();

    public static string HintPreviewBudget => Manager.Text();

    public static string HintPreviewTier => Manager.Text();

    public static string HintPreviewInjection => Manager.Text();

    public static string HintPreviewSection => Manager.Text();

    public static string SummaryPackageEntries(string count)
    {
        return Manager.Format(nameof(SummaryPackageEntries), count);
    }

    public static string SummaryPreviewScale(string volumes, string chapters)
    {
        return Manager.Format(nameof(SummaryPreviewScale), volumes, chapters);
    }

    public static string SummaryPreviewFitted(string fitted, string budget)
    {
        return Manager.Format(nameof(SummaryPreviewFitted), fitted, budget);
    }

    public static string SummaryPreviewSection(string tokens)
    {
        return Manager.Format(nameof(SummaryPreviewSection), tokens);
    }

    public static string SummaryPreviewDropped(string tokens)
    {
        return Manager.Format(nameof(SummaryPreviewDropped), tokens);
    }

    public static string SummaryPreviewTrimmed(string tokens, string full)
    {
        return Manager.Format(nameof(SummaryPreviewTrimmed), tokens, full);
    }

    public static string SummaryPreviewChain(
        string context,
        string output,
        string history,
        string chapters,
        string envelope,
        string safety,
        string budget)
    {
        return Manager.Format(
            nameof(SummaryPreviewChain),
            context,
            output,
            history,
            chapters,
            envelope,
            safety,
            budget);
    }

    public static string SummaryPreviewShortChain(
        string input,
        string history,
        string chapters,
        string envelope,
        string safety,
        string budget)
    {
        return Manager.Format(
            nameof(SummaryPreviewShortChain),
            input,
            history,
            chapters,
            envelope,
            safety,
            budget);
    }

    public static string SummaryPreviewUnknown => Manager.Text();

    public static string NoticePreviewDebt(string chapter)
    {
        return Manager.Format(nameof(NoticePreviewDebt), chapter);
    }

    public static string SectionPackage => Manager.Text();

    public static string SectionPackageReady => Manager.Text();

    public static string SectionPackageChecks => Manager.Text();

    public static string MenuPackageNow => Manager.Text();

    public static string MenuPackageLater => Manager.Text();

    public static string MenuPackageOpen => Manager.Text();

    public static string MenuPackageIgnore => Manager.Text();

    public static string MessagePackageReady => Manager.Text();

    public static string MessagePackageFinished(string chapters)
    {
        return Manager.Format(nameof(MessagePackageFinished), chapters);
    }

    public static string MessagePackageBlocked(string errors)
    {
        return Manager.Format(nameof(MessagePackageBlocked), errors);
    }

    public static string MessagePackageBlockedKept(string errors)
    {
        return Manager.Format(nameof(MessagePackageBlockedKept), errors);
    }

    public static string FieldPackageState => Manager.Text();

    public static string FieldPackageProducts => Manager.Text();

    public static string ButtonPack => Manager.Text();

    public static string ButtonPackClear => Manager.Text();

    public static string AccessPackageProducts => Manager.Text();

    public static string AccessPackageChecks => Manager.Text();

    public static string CheckReferences => Manager.Text();

    public static string CheckAttachment => Manager.Text();

    public static string CheckNumbering => Manager.Text();

    public static string CheckScope => Manager.Text();

    public static string CheckElements => Manager.Text();

    public static string CheckForeshadowing => Manager.Text();

    public static string CheckConflicts => Manager.Text();

    public static string CheckAllocation => Manager.Text();

    public static string CheckStaging => Manager.Text();

    public static string SummaryCheckPassed => Manager.Text();

    public static string SummaryCheckNothing => Manager.Text();

    public static string SummaryCheckAtPack => Manager.Text();

    public static string SummaryCheckErrors(string errors)
    {
        return Manager.Format(nameof(SummaryCheckErrors), errors);
    }

    public static string SummaryCheckWarnings(string warnings)
    {
        return Manager.Format(nameof(SummaryCheckWarnings), warnings);
    }

    public static string SummaryCheckBoth(string errors, string warnings)
    {
        return Manager.Format(nameof(SummaryCheckBoth), errors, warnings);
    }

    public static string StatusPackageNever => Manager.Text();

    public static string StatusPackageChanged => Manager.Text();

    public static string StatusPackageLatest => Manager.Text();

    public static string NonePackaged => Manager.Text();

    public static string StatusDomainChanged => Manager.Text();

    public static string StatusDomainLatest => Manager.Text();

    public static string SummaryPackageStamp(string state, string stamp)
    {
        return Manager.Format(nameof(SummaryPackageStamp), state, stamp);
    }

    public static string StatusPackageCleared => Manager.Text();

    public static string StatusPackageCancelled => Manager.Text();

    public static string SummaryPackageDesign => Manager.Text();

    public static string SummaryPackageBlueprint => Manager.Text();

    public static string StatusPackageDone(string chapters)
    {
        return Manager.Format(nameof(StatusPackageDone), chapters);
    }

    public static string StatusPackageBlocked(string count)
    {
        return Manager.Format(nameof(StatusPackageBlocked), count);
    }

    public static string SummaryPackageProgress(string done, string total)
    {
        return Manager.Format(nameof(SummaryPackageProgress), done, total);
    }

    public static string SummaryPackageContent(string volume)
    {
        return Manager.Format(nameof(SummaryPackageContent), volume);
    }

    public static string SectionAudit => Manager.Text();

    public static string SectionAuditFindings => Manager.Text();

    public static string FieldAuditRun => Manager.Text();

    public static string NoneAuditRun => Manager.Text();

    public static string ButtonAudit => Manager.Text();

    public static string ButtonAuditIgnore => Manager.Text();

    public static string ButtonAuditRestore => Manager.Text();

    public static string ButtonAuditOpen => Manager.Text();

    public static string AccessAuditFindings => Manager.Text();

    public static string StatusAuditNever => Manager.Text();

    public static string StatusAuditClean => Manager.Text();

    public static string StatusAuditCancelled => Manager.Text();

    public static string StatusAuditNothing => Manager.Text();

    public static string HintAudit => Manager.Text();

    public static string HintAuditFindings => Manager.Text();

    public static string HintAuditIgnore => Manager.Text();

    public static string StatusAuditDangling(string issues)
    {
        return Manager.Format(nameof(StatusAuditDangling), issues);
    }

    public static string StatusAuditDone(string chapters, string issues)
    {
        return Manager.Format(nameof(StatusAuditDone), chapters, issues);
    }

    public static string SummaryAuditRun(string stamp, string chapters)
    {
        return Manager.Format(nameof(SummaryAuditRun), stamp, chapters);
    }

    public static string SummaryAuditFinding(string chapter, string message)
    {
        return Manager.Format(nameof(SummaryAuditFinding), chapter, message);
    }
}
