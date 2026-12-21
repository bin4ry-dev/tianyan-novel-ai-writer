using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkDirectives : IAgentDirectives
{
    private readonly WorkSchemas _schemas;

    public WorkDirectives(WorkSchemas schemas)
    {
        _schemas = schemas;
    }

    public string Feedback(GenerationDiagnostic diagnostic)
    {
        return diagnostic.Cause is GenerationCause.ToolCallLimit or GenerationCause.RepeatedToolCall
            ? WorkFeedback.Closing(diagnostic)
            : WorkFeedback.ForModel(diagnostic);
    }

    public string Main => WorksText.DirectiveMain;

    public string Closing => _schemas.Closing;

    public string Resume => WorksText.DirectiveResume;

    public string Expired => WorksText.DirectiveExpired;

    public string Submitted => WorksText.DirectiveSubmitAck;

    public string Compose => WorksText.DirectiveCompose;

    public string Mode(string modeKey)
    {
        return modeKey == GenerationModes.Plan ? WorksText.DirectivePlan : WorksText.DirectiveStep;
    }

    public string Tool(string toolKey)
    {
        return toolKey switch
        {
            GenerationTools.Read => WorksText.DirectiveRead,
            GenerationTools.Search => WorksText.DirectiveSearch,
            GenerationTools.Brief => WorksText.DirectiveBrief,
            GenerationTools.Submit => WorksText.DirectiveSubmit,
            _ => WorksText.DirectiveList
        };
    }

    public string Compaction(string domainKey)
    {
        return _schemas.Summarize(domainKey);
    }

    public string Missing(string domainKey, IReadOnlyList<string> fields)
    {
        string name = WorkDomains.Find(domainKey)?.Name ?? domainKey;

        return WorksText.DirectiveMissing(name, string.Join("、", fields));
    }

    public string Serial(string domainKey, IReadOnlyList<string> order)
    {
        return WorksText.DirectiveSerial(Named(domainKey), string.Join("-", order.Select(Named)));
    }

    public string Repeated(string domainKey)
    {
        return WorksText.DirectiveRepeated(Named(domainKey));
    }

    public string Recap => WorksPlanText.DirectiveRecap;

    public string Planned(IReadOnlyList<AgentPlanStep> steps)
    {
        return WorksPlanText.PlanPreview(string.Join(" → ", steps.Select(Labelled)));
    }

    public string Step(AgentPlanStep step)
    {
        return Labelled(step);
    }

    public string Progressed(string domainKey, int done, int asked)
    {
        return asked > 0 ? WorksPlanText.PlanProgress(Named(domainKey), done, asked) : Named(domainKey);
    }

    public string Outcome(AgentPlanReport report)
    {
        List<string> lines = [WorksPlanText.ReportHeader];

        for (int index = 0; index < report.Rows.Count; index++)
        {
            AgentPlanRow row = report.Rows[index];
            string label = Labelled(row.Step);

            string line = row.State switch
            {
                AgentPlanState.Done => WorksPlanText.ReportDone(index + 1, label, row.Produced),
                AgentPlanState.Partial => WorksPlanText.ReportPartial(index + 1, label, row.Asked, row.Produced),
                AgentPlanState.Stopped => WorksPlanText.ReportStopped(index + 1, label, row.Produced),
                _ => WorksPlanText.ReportSkipped(index + 1, label)
            };

            if (row.Passed > 0)
            {
                line += WorksPlanText.ReportPassed(row.Passed);
            }

            if (row.Carried > 0 && row.Carried < row.Produced)
            {
                line += WorksPlanText.ReportCarried(row.Carried);
            }

            if (row.State is AgentPlanState.Stopped && row.Asked > 0 && row.Short > 0)
            {
                line += WorksPlanText.ReportShort(row.Short);
            }

            if (row.Reason.Length > 0)
            {
                line += WorksPlanText.ReportReason(row.Reason);
            }

            lines.Add(line);
        }

        lines.Add(report.Cancelled
            ? WorksPlanText.ReportCancelled
            : report.Halted
                ? WorksPlanText.ReportHalted
                : WorksPlanText.ReportFinished);

        if (report.Resumable)
        {
            lines.Add(WorksPlanText.ReportResumable);
        }

        return string.Join("\n", lines);
    }

    private static string Labelled(AgentPlanStep step)
    {
        string name = Named(step.DomainKey);

        if (step.DomainKey == WorkDomains.ManuscriptKey && WorkPlanSteps.Range(step.Arguments) is { } range)
        {
            return WorksPlanText.PlanRange(name, range.From, range.To);
        }

        return WorkPlanSteps.Whole(step.Arguments, WorkArguments.Count) is { } count
            ? WorksPlanText.PlanCount(name, count)
            : name;
    }

    private static string Named(string domainKey)
    {
        return WorkDomains.Find(domainKey)?.Name ?? domainKey;
    }

    public string Unfinished(string domainKey, IReadOnlyList<AgentIssue> issues)
    {
        string name = WorkDomains.Find(domainKey)?.Name ?? domainKey;

        string detail = string.Join(
            "；",
            issues
                .Where(issue => issue.Severity == AgentIssueSeverity.Error)
                .Select(WorkLedgerRules.Message));

        return detail.Length == 0
            ? WorksText.DirectiveUnfinished(name)
            : WorksText.DirectiveUnfinishedDetail(name, detail);
    }

    public string Faulted(string domainKey, string reason)
    {
        return reason.Length == 0
            ? WorksText.DirectiveUnfinished(Named(domainKey))
            : WorksText.DirectiveFaulted(Named(domainKey), reason);
    }

    public string Refaulted(string domainKey, string reason)
    {
        return reason.Length == 0
            ? WorksText.DirectiveUnfinished(Named(domainKey))
            : WorksText.DirectiveRefaulted(Named(domainKey), reason);
    }

    public string PartlyFaulted(string domainKey, int produced, int asked, string reason)
    {
        return WorksPlanText.DirectivePartlyFaulted(Named(domainKey), produced, asked, reason);
    }

    public string PlanPending(int ordinal, IReadOnlyList<AgentPlanStep> remaining)
    {
        return WorksPlanText.DirectivePlanPending(ordinal, string.Join(" → ", remaining.Select(Labelled)));
    }

    public string PlanNothing => WorksPlanText.DirectivePlanNothing;

    public string Held => WorksPlanText.NoticePlanHeld;

    public string Interrupted(string toolKey)
    {
        return WorksText.DirectiveInterrupted(Named(toolKey));
    }

    public string Waiting(int seconds, int limit)
    {
        return WorksText.NoticeDomainWaiting(seconds, limit);
    }

    public string Stalled(int seconds)
    {
        return WorksText.NoticeDomainStalled(seconds);
    }
}
