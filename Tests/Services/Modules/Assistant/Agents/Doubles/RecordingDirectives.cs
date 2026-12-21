using System.Collections.Generic;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class RecordingDirectives : IAgentDirectives
{
    public const string MissingPrefix = "还缺：";

    public const string UnfinishedPrefix = "未完成：";

    public const string ResumeNudge = "接着把这件事做完";

    public const string ExpiredReason = "这条确认已经过期，没有执行";

    public const string SubmittedAck = "已记录本次提交";

    public string Summary { get; set; } = " 摘要提示词";

    public List<string> Compacted { get; } = [];

    public string Feedback(GenerationDiagnostic diagnostic)
    {
        return GenerationDiagnostics.Pack(diagnostic);
    }

    public string Main => "主 agent 指令";

    public string Closing => "末尾指令";

    public string Resume { get; set; } = ResumeNudge;

    public string Expired => ExpiredReason;

    public string Submitted => SubmittedAck;

    public string Compose => "连续构建工具说明";

    public string Mode(string modeKey)
    {
        return modeKey + " 模式指令";
    }

    public string Tool(string toolKey)
    {
        return toolKey + " 工具说明";
    }

    public string Compaction(string domainKey)
    {
        Compacted.Add(domainKey);

        return Summary.Length > 0 ? domainKey + Summary : string.Empty;
    }

    public string Missing(string domainKey, IReadOnlyList<string> fields)
    {
        return MissingPrefix + string.Join("、", fields);
    }

    public string Unfinished(string domainKey, IReadOnlyList<AgentIssue> issues)
    {
        return UnfinishedPrefix + domainKey;
    }

    public const string FaultedPrefix = "出错：";

    public const string RefaultedPrefix = "重跑后仍出错：";

    public const string InterruptedPrefix = "叫停：";

    public const string WaitingPrefix = "还在等：";

    public const string StalledPrefix = "卡住：";

    public string Faulted(string domainKey, string reason)
    {
        return FaultedPrefix + domainKey + "|" + reason;
    }

    public string Refaulted(string domainKey, string reason)
    {
        return RefaultedPrefix + domainKey + "|" + reason;
    }

    public const string PartlyPrefix = "做了一部分：";

    public const string PendingPrefix = "还有停着的计划：";

    public const string NothingMark = "没有停着的计划";

    public string PartlyFaulted(string domainKey, int produced, int asked, string reason)
    {
        return PartlyPrefix + domainKey + "|" + produced + "/" + asked + "|" + reason;
    }

    public string PlanPending(int ordinal, IReadOnlyList<AgentPlanStep> remaining)
    {
        return PendingPrefix + remaining.Count;
    }

    public string PlanNothing => NothingMark;

    public const string HeldMark = "前置没满足";

    public string Held => HeldMark;

    public string Interrupted(string toolKey)
    {
        return InterruptedPrefix + toolKey;
    }

    public string Waiting(int seconds, int limit)
    {
        return WaitingPrefix + seconds + "/" + limit;
    }

    public string Stalled(int seconds)
    {
        return StalledPrefix + seconds;
    }

    public const string SerialPrefix = "每轮一个：";

    public const string RepeatedPrefix = "已建过：";

    public string Serial(string domainKey, IReadOnlyList<string> order)
    {
        return SerialPrefix + domainKey + "|" + string.Join("-", order);
    }

    public string Repeated(string domainKey)
    {
        return RepeatedPrefix + domainKey;
    }

    public const string RecapNudge = "按上一次连续构建的结果汇报";

    public const string PlannedPrefix = "计划：";

    public const string OutcomePrefix = "计划结果：";

    public const string CancelledMark = "作者停下";

    public string Recap { get; set; } = RecapNudge;

    public string Planned(IReadOnlyList<AgentPlanStep> steps)
    {
        return PlannedPrefix + string.Join("-", steps.Select(step => step.DomainKey));
    }

    public string Step(AgentPlanStep step)
    {
        return step.DomainKey;
    }

    public string Progressed(string domainKey, int done, int asked)
    {
        return domainKey + " " + done + "/" + asked;
    }

    public string Outcome(AgentPlanReport report)
    {
        IEnumerable<string> rows = report.Rows.Select(row =>
            row.Step.DomainKey + ":" + row.State + ":" + row.Produced + "/" + row.Asked
            + (row.Reason.Length > 0 ? ":" + row.Reason : string.Empty));

        return OutcomePrefix
            + string.Join("；", rows)
            + (report.Cancelled ? "；" + CancelledMark : string.Empty);
    }
}
