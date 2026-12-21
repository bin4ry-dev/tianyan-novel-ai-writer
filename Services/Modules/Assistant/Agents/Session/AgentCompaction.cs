using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace TY.Services.Modules.Assistant.Agents;

public enum AgentCompactionReason
{
    Budget,
    Rounds
}

public sealed record AgentCompactionLimits(int Ceiling, int Floor, int Rounds, int Preserved);

public sealed record AgentCompactionTrace(
    string AgentKey,
    AgentCompactionReason Reason,
    DateTimeOffset Started,
    int TokensBefore,
    int TokensAfter,
    int TurnsBefore,
    TimeSpan Elapsed);

#pragma warning disable MAAI001
public sealed class AgentCompaction : Microsoft.Agents.AI.Compaction.CompactionStrategy
{
    private readonly Microsoft.Agents.AI.Compaction.SummarizationCompactionStrategy _summarizing;

    private readonly string _agentKey;

    private readonly TimeProvider _clock;

    private readonly ILogger _logger;

    public AgentCompaction(
        IChatClient client,
        string prompt,
        AgentCompactionLimits limits,
        string agentKey,
        TimeProvider clock,
        ILogger logger)
        : base(Triggering(limits), Targeting(limits))
    {
        _summarizing = new Microsoft.Agents.AI.Compaction.SummarizationCompactionStrategy(
            client,
            Microsoft.Agents.AI.Compaction.CompactionTriggers.Always,
            limits.Preserved,
            prompt.Length > 0 ? prompt : null,
            Targeting(limits));

        _agentKey = agentKey;
        _clock = clock;
        _logger = logger;

        Limits = limits;
    }

    public AgentCompactionLimits Limits { get; }

    public string Prompt => _summarizing.SummarizationPrompt;

    public AgentCompactionTrace? LastTrace { get; private set; }

    protected override async ValueTask<bool> CompactCoreAsync(
        Microsoft.Agents.AI.Compaction.CompactionMessageIndex index,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        AgentCompactionReason reason = index.IncludedTokenCount > Limits.Ceiling
            ? AgentCompactionReason.Budget
            : AgentCompactionReason.Rounds;

        DateTimeOffset started = _clock.GetLocalNow();
        long stamp = _clock.GetTimestamp();
        int tokensBefore = index.IncludedTokenCount;
        int turnsBefore = index.IncludedTurnCount;

        bool compacted = await _summarizing.CompactAsync(index, logger, cancellationToken);

        AgentCompactionTrace trace = new(
            _agentKey,
            reason,
            started,
            tokensBefore,
            index.IncludedTokenCount,
            turnsBefore,
            _clock.GetElapsedTime(stamp));

        LastTrace = trace;

        _logger.LogInformation(
            "摘要压缩触发：{AgentKey} 于 {Started:HH:mm:ss} 因 {Reason} 开火，"
                + "token {TokensBefore} → {TokensAfter}，轮数 {TurnsBefore}，耗时 {Elapsed} 毫秒",
            trace.AgentKey,
            trace.Started,
            trace.Reason,
            trace.TokensBefore,
            trace.TokensAfter,
            trace.TurnsBefore,
            (long)trace.Elapsed.TotalMilliseconds);

        return compacted;
    }

    private static Microsoft.Agents.AI.Compaction.CompactionTrigger Triggering(
        AgentCompactionLimits limits)
    {
        return Microsoft.Agents.AI.Compaction.CompactionTriggers.Any(
            Microsoft.Agents.AI.Compaction.CompactionTriggers.TokensExceed(limits.Ceiling),
            Microsoft.Agents.AI.Compaction.CompactionTriggers.All(
                Microsoft.Agents.AI.Compaction.CompactionTriggers.TurnsExceed(limits.Rounds),
                Microsoft.Agents.AI.Compaction.CompactionTriggers.TokensExceed(limits.Floor)));
    }

    private static Microsoft.Agents.AI.Compaction.CompactionTrigger Targeting(
        AgentCompactionLimits limits)
    {
        return Microsoft.Agents.AI.Compaction.CompactionTriggers.TokensBelow(limits.Floor);
    }
}
#pragma warning restore MAAI001
