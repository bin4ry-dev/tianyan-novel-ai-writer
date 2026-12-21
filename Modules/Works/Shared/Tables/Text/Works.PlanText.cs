using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public static class WorksPlanText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Works.Resources.WorksPlanText");

    public static string DirectiveRecap => Manager.Text();

    public static string ScaleTitle => Manager.Text();

    public static string HintScaleNumbering => Manager.Text();

    public static string StatusScaleConflict => Manager.Text();

    public static string SummaryVolumesAutomatic(int count) => Manager.Format(nameof(SummaryVolumesAutomatic), count);

    public static string SummaryVolumesSpecified(int count) => Manager.Format(nameof(SummaryVolumesSpecified), count);

    public static string StatusScaleCancelled => Manager.Text();

    public static string ScaleGenre => Manager.Text();

    public static string ScaleChapters => Manager.Text();

    public static string ScaleConfirmPlan => Manager.Text();

    public static string ScaleConfirmStep => Manager.Text();

    public static string ScaleGroupFrame => Manager.Text();

    public static string ScaleGroupEntities => Manager.Text();

    public static string ScaleGroupDerived => Manager.Text();

    public static string ScaleAction => Manager.Text();

    public static string ScaleActionPick => Manager.Text();

    public static string MenuScale => Manager.Text();

    public static string NoticeScaleRemind => Manager.Text();

    public static string NoticeScaleRemindTitle => Manager.Text();

    public static string SummaryScaleRange(int recommended, int floor, int ceiling)
    {
        return Manager.Format(nameof(SummaryScaleRange), recommended, floor, ceiling);
    }

    public static string ScaleStageTotal => Manager.Text();

    public static string SummaryScaleStage(int recommended, int chapters)
    {
        return Manager.Format(nameof(SummaryScaleStage), recommended, chapters);
    }

    public static string NoticePlotBudgetConflict => Manager.Text();

    public static string StatusPlotsFull => Manager.Text();

    public static string NoticeScaleBudget(string stage, int expected, int actual)
        => Manager.Format(nameof(NoticeScaleBudget), stage, expected, actual);

    public static string NoticeScaleInfeasible(int count, int missing)
    {
        return Manager.Format(nameof(NoticeScaleInfeasible), count, missing);
    }

    public static string NoticeScaleVeryLong(int chapters)
    {
        return Manager.Format(nameof(NoticeScaleVeryLong), chapters);
    }

    public static string NoticeScaleGenreMissing => Manager.Text();

    public static string NoticeScaleChaptersMissing => Manager.Text();

    public static string NoticeScaleChaptersRange(int floor, int ceiling)
    {
        return Manager.Format(nameof(NoticeScaleChaptersRange), floor, ceiling);
    }

    public static string RequestScaleGeneration => Manager.Text();

    public static string DirectiveScalePlanned => Manager.Text();

    public static string DirectiveScaleStepped => Manager.Text();

    public static string SummaryScaleSettled(string genre, int chapters, int volumes)
    {
        return Manager.Format(nameof(SummaryScaleSettled), genre, chapters, volumes);
    }

    public static string NoticeScaleShortfall(string domain, int counted, int floor, int ceiling)
    {
        return Manager.Format(nameof(NoticeScaleShortfall), domain, counted, floor, ceiling);
    }

    public static string ReportHeader => Manager.Text();

    public static string ReportFinished => Manager.Text();

    public static string ReportHalted => Manager.Text();

    public static string ReportCancelled => Manager.Text();

    public static string MenuStopStep => Manager.Text();

    public static string AccessPlanCard => Manager.Text();

    public static string SummaryPlanChip => Manager.Text();

    public static string MenuLocatePlan => Manager.Text();

    public static string SummaryPlanCount(int step, int total)
    {
        return Manager.Format(nameof(SummaryPlanCount), step, total);
    }

    public static string SummaryPlanCaption(string header, string step)
    {
        return Manager.Format(nameof(SummaryPlanCaption), header, step);
    }

    public static string SummaryPlanHalted(int step, int total)
    {
        return Manager.Format(nameof(SummaryPlanHalted), step, total);
    }

    public static string SummaryPlanFinished(int total)
    {
        return Manager.Format(nameof(SummaryPlanFinished), total);
    }

    public static string SummaryPlanShort(int done, int missing)
    {
        return Manager.Format(nameof(SummaryPlanShort), done, missing);
    }

    public static string PlanCount(string domain, int count)
    {
        return Manager.Format(nameof(PlanCount), domain, count);
    }

    public static string PlanRange(string domain, int from, int to)
    {
        return Manager.Format(nameof(PlanRange), domain, from, to);
    }

    public static string PlanPreview(string steps)
    {
        return Manager.Format(nameof(PlanPreview), steps);
    }

    public static string PlanProgress(string domain, int done, int asked)
    {
        return Manager.Format(nameof(PlanProgress), domain, done, asked);
    }

    public static string ReportDone(int ordinal, string label, int produced)
    {
        return Manager.Format(nameof(ReportDone), ordinal, label, produced);
    }

    public static string ReportPartial(int ordinal, string label, int asked, int produced)
    {
        return Manager.Format(nameof(ReportPartial), ordinal, label, asked, produced);
    }

    public static string ReportStopped(int ordinal, string label, int produced)
    {
        return Manager.Format(nameof(ReportStopped), ordinal, label, produced);
    }

    public static string ReportSkipped(int ordinal, string label)
    {
        return Manager.Format(nameof(ReportSkipped), ordinal, label);
    }

    public static string ReportPassed(int passed)
    {
        return Manager.Format(nameof(ReportPassed), passed);
    }

    public static string ReportReason(string reason)
    {
        return Manager.Format(nameof(ReportReason), reason);
    }

    public static string ReportCarried(int carried)
    {
        return Manager.Format(nameof(ReportCarried), carried);
    }

    public static string ReportShort(int missing)
    {
        return Manager.Format(nameof(ReportShort), missing);
    }

    public static string ReportResumable => Manager.Text();

    public static string NoticePlanHeld => Manager.Text();

    public static string DirectivePlanNothing => Manager.Text();

    public static string DirectivePlanPending(int ordinal, string remaining)
    {
        return Manager.Format(nameof(DirectivePlanPending), ordinal, remaining);
    }

    public static string DirectivePartlyFaulted(string domain, int produced, int asked, string reason)
    {
        return Manager.Format(nameof(DirectivePartlyFaulted), domain, produced, asked, reason);
    }

    public static string SummaryPlanStep(int step, int total, string label)
    {
        return Manager.Format(nameof(SummaryPlanStep), step, total, label);
    }

    public static string SummaryPlanProgress(int step, int total)
    {
        return Manager.Format(nameof(SummaryPlanProgress), step, total);
    }
}
