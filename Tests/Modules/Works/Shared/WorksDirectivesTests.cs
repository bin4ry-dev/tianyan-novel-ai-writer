using System;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksDirectivesTests
{
    private static readonly WorkDirectives Directives = new(new WorkSchemas(new RecordingLogger<WorkSchemas>()));

    private static readonly AgentPlanStep Characters =
        WorksPlanStepsTests.Step(WorkDomains.CharacterKey, ("query", "主角团"), ("count", 5));

    private static readonly AgentPlanStep Outline =
        WorksPlanStepsTests.Step(WorkDomains.OutlineKey, ("query", "全书大纲"));

    private static readonly AgentPlanStep Prose =
        WorksPlanStepsTests.Step(WorkDomains.ManuscriptKey, ("query", "接着写"), ("from", 1), ("to", 100));

    [Fact]
    public void ThePlanPreviewNamesEveryStepWithItsCountOrChapterRangeInOrder()
    {
        string preview = Directives.Planned([Characters, Outline, Prose]);

        Assert.Equal(
            WorksPlanText.PlanPreview(string.Join(
                " → ",
                WorksPlanText.PlanCount(Named(WorkDomains.CharacterKey), 5),
                Named(WorkDomains.OutlineKey),
                WorksPlanText.PlanRange(Named(WorkDomains.ManuscriptKey), 1, 100))),
            preview);
    }

    [Fact]
    public void TheProgressLabelCountsWhatTheStepHasSoFarAgainstWhatItWasAskedFor()
    {
        Assert.Equal(
            WorksPlanText.PlanProgress(Named(WorkDomains.CharacterKey), 3, 5),
            Directives.Progressed(WorkDomains.CharacterKey, 3, 5));
        Assert.Equal(Named(WorkDomains.OutlineKey), Directives.Progressed(WorkDomains.OutlineKey, 0, 0));
    }

    [Fact]
    public void AFinishedReportListsEveryStepAndClosesWithTheFinishedGuidance()
    {
        AgentPlanReport report = new(
            [
                new AgentPlanRow(Characters, AgentPlanState.Done) { Asked = 5, Produced = 5 },
                new AgentPlanRow(Prose, AgentPlanState.Partial)
                {
                    Asked = 100,
                    Produced = 40,
                    Passed = 2,
                    Reason = "纲要只排到第 42 章"
                }
            ],
            false);

        string label = WorksPlanText.PlanRange(Named(WorkDomains.ManuscriptKey), 1, 100);

        Assert.Equal(
            string.Join(
                "\n",
                WorksPlanText.ReportHeader,
                WorksPlanText.ReportDone(1, WorksPlanText.PlanCount(Named(WorkDomains.CharacterKey), 5), 5),
                WorksPlanText.ReportPartial(2, label, 100, 40)
                    + WorksPlanText.ReportPassed(2)
                    + WorksPlanText.ReportReason("纲要只排到第 42 章"),
                WorksPlanText.ReportFinished),
            Directives.Outcome(report));
    }

    [Fact]
    public void AReportThatStoppedOnABlockerTellsTheModelToAskTheAuthorFirst()
    {
        AgentPlanReport report = new(
            [
                new AgentPlanRow(Characters, AgentPlanState.Stopped) { Asked = 5, Reason = "还缺世界观" },
                new AgentPlanRow(Outline, AgentPlanState.Skipped)
            ],
            false);

        string outcome = Directives.Outcome(report);

        Assert.True(report.Halted);
        Assert.Contains(WorksPlanText.ReportReason("还缺世界观"), outcome, StringComparison.Ordinal);
        Assert.Contains(WorksPlanText.ReportSkipped(2, Named(WorkDomains.OutlineKey)), outcome, StringComparison.Ordinal);
        Assert.EndsWith(WorksPlanText.ReportHalted, outcome, StringComparison.Ordinal);
    }

    [Fact]
    public void AReportTheAuthorStoppedTellsTheModelNotToRedoWhatFinished()
    {
        AgentPlanReport report = new(
            [
                new AgentPlanRow(Characters, AgentPlanState.Done) { Asked = 5, Produced = 5 },
                new AgentPlanRow(Outline, AgentPlanState.Skipped)
            ],
            true);

        Assert.False(report.Halted);
        Assert.EndsWith(WorksPlanText.ReportCancelled, Directives.Outcome(report), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStoppedPlanThatCanBeResumedEndsOnTheResumeLineRightAfterTheStopLine(bool cancelled)
    {
        AgentPlanReport report = new(
            [
                new AgentPlanRow(Characters, AgentPlanState.Stopped) { Asked = 5, Produced = 2 },
                new AgentPlanRow(Outline, AgentPlanState.Skipped)
            ],
            cancelled)
        {
            Resumable = true
        };

        string stopped = cancelled ? WorksPlanText.ReportCancelled : WorksPlanText.ReportHalted;

        Assert.EndsWith(
            string.Concat(stopped, "\n", WorksPlanText.ReportResumable),
            Directives.Outcome(report),
            StringComparison.Ordinal);
    }

    private static string Named(string domainKey)
    {
        return WorkDomains.Find(domainKey)!.Name;
    }
}
