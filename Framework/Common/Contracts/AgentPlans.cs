using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TY.Framework.Common.Contracts;

public sealed record AgentPlanStep(string DomainKey, JsonElement Arguments);

public sealed record AgentPlanTally(int Done, int Rounds, IReadOnlyList<string> Spent)
{
    public int Asked { get; init; }
}

public sealed record AgentPlanUnit(JsonElement Arguments)
{
    public string? ScopeId { get; init; }

    public int Asked { get; init; }

    public int Passed { get; init; }

    public string Remark { get; init; } = string.Empty;

    public string Notice { get; init; } = string.Empty;

    public bool Runs => Arguments.ValueKind == JsonValueKind.Object && Notice.Length == 0;

    public static AgentPlanUnit Halted(string notice)
    {
        return new AgentPlanUnit(default(JsonElement)) { Notice = notice };
    }

    public static AgentPlanUnit Closed(string remark)
    {
        return new AgentPlanUnit(default(JsonElement)) { Remark = remark };
    }
}

public enum AgentPlanState
{
    Done,
    Partial,
    Stopped,
    Skipped
}

public enum AgentPlanLineState
{
    Pending,
    Running,
    Done,
    Partial,
    Stopped,
    Skipped
}

public sealed record AgentPlanLine(string DomainKey, string Label, AgentPlanLineState State)
{
    public string Detail { get; init; } = string.Empty;
}

public sealed record AgentPlanRow(AgentPlanStep Step, AgentPlanState State)
{
    public int Asked { get; init; }

    public int Produced { get; init; }

    public int Passed { get; init; }

    public int Carried { get; init; }

    public bool Earlier { get; init; }

    public string Reason { get; init; } = string.Empty;

    public string Cause { get; init; } = string.Empty;

    public int Short => Asked > Produced + Passed ? Asked - Produced - Passed : 0;
}

public sealed record AgentPlanReport(IReadOnlyList<AgentPlanRow> Rows, bool Cancelled)
{
    public bool Resumable { get; init; }

    public bool Halted => !Cancelled && Rows.Any(row => row.State == AgentPlanState.Stopped);
}
