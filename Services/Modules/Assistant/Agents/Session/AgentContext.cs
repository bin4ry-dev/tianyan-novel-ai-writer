using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentContext : IAgentBudgets
{
    public const string CompactionStateKey = "TY.Agents.Compaction";

    public const int SmallestContext = 8_192;

    public const int SmallestOutput = 512;

    public const double CompactionThreshold = 0.8;

    public const double CompactionFloor = 0.5;

    public const int CompactionRounds = 20;

    public const int PreservedGroups = 2;

    private readonly IChatClientFactory _clients;

    private readonly IAgentDirectives _directives;

    private readonly ILoggerFactory _loggers;

    private readonly TimeProvider _clock;

    private readonly ILogger<AgentContext> _logger;

    public AgentContext(
        IChatClientFactory clients,
        IAgentDirectives directives,
        ILoggerFactory loggers,
        TimeProvider clock,
        ILogger<AgentContext> logger)
    {
        _clients = clients;
        _directives = directives;
        _loggers = loggers;
        _clock = clock;
        _logger = logger;
    }

    public AgentModeProvider Modes(string modeKey)
    {
        return new AgentModeProvider(new AgentModeProviderOptions
        {
            Modes =
            [
                .. GenerationModes.All.Select(key =>
                    new AgentModeProviderOptions.AgentMode(key, _directives.Mode(key)))
            ],
            DefaultMode = Known(modeKey)
        });
    }

    public int Budget(ModelProfile profile)
    {
#pragma warning disable MAAI001
        return Window(profile).InputBudgetTokens;
#pragma warning restore MAAI001
    }

    public AgentBudget Domains => _clients.TryProfileFor(ModelPurpose.Structured, out ModelProfile? profile)
        ? new AgentBudget(Budget(profile), CompactionRounds, CompactionThreshold)
        {
            ContextTokens = Context(profile),
            OutputTokens = Output(profile)
        }
        : AgentBudget.Unknown;

    public IReadOnlyList<AIContextProvider> Providers(
        AgentModeProvider modes,
        ModelProfile profile,
        string agentKey,
        AgentResources resources)
    {
        return [modes, Compaction(profile, ModelPurpose.Chat, agentKey, resources)];
    }

    public AIContextProvider Compaction(ModelProfile profile, ModelPurpose purpose, string agentKey, AgentResources resources)
    {
#pragma warning disable MAAI001
        return new Microsoft.Agents.AI.Compaction.CompactionProvider(
            Strategy(profile, purpose, agentKey, resources),
            CompactionStateKey,
            _loggers);
#pragma warning restore MAAI001
    }

#pragma warning disable MAAI001
    public Microsoft.Agents.AI.Compaction.CompactionStrategy Strategy(
        ModelProfile profile,
        ModelPurpose purpose,
        string agentKey,
        AgentResources resources)
    {
        Microsoft.Agents.AI.Compaction.ContextWindowCompactionStrategy window = Window(profile);

        return Summarizing(window, purpose, agentKey, resources) is { } summarizing
            ? new Microsoft.Agents.AI.Compaction.PipelineCompactionStrategy([summarizing, window])
            : window;
    }
#pragma warning restore MAAI001

    public static AgentCompactionLimits Limits(int inputBudget)
    {
        return new AgentCompactionLimits(
            Math.Max(SmallestOutput, (int)(inputBudget * CompactionThreshold)),
            Math.Max(SmallestOutput / 2, (int)(inputBudget * CompactionFloor)),
            CompactionRounds,
            PreservedGroups);
    }

    public static string Known(string modeKey)
    {
        return GenerationModes.All.Contains(modeKey) ? modeKey : GenerationModes.Step;
    }

    public static bool Asked(string modeKey)
    {
        return GenerationModes.All.Contains(modeKey);
    }

#pragma warning disable MAAI001
    private AgentCompaction? Summarizing(
        Microsoft.Agents.AI.Compaction.ContextWindowCompactionStrategy window,
        ModelPurpose purpose,
        string agentKey,
        AgentResources resources)
    {
        if (!_clients.TryCreateFor(purpose, out IChatClient? client, out _))
        {
            _logger.LogWarning("{Purpose} 那一档没有可用模型，长会话只做截断不做摘要", purpose);

            return null;
        }

        resources.Own(client);

        return new AgentCompaction(
            client,
            _directives.Compaction(agentKey),
            Limits(window.InputBudgetTokens),
            agentKey,
            _clock,
            _logger);
    }

    private static Microsoft.Agents.AI.Compaction.ContextWindowCompactionStrategy Window(ModelProfile profile)
    {
        return new Microsoft.Agents.AI.Compaction.ContextWindowCompactionStrategy(
            Context(profile),
            Output(profile));
    }
#pragma warning restore MAAI001

    private static int Context(ModelProfile profile)
    {
        return Math.Max(profile.Context, SmallestContext);
    }

    private static int Output(ModelProfile profile)
    {
        int context = Context(profile);

        return Math.Clamp(profile.MaxOutput, SmallestOutput, context / 2);
    }
}
