using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed record AgentRoute(string ProviderKey, string ModelId, int Revision)
{
    public static AgentRoute Unset { get; } = new(string.Empty, string.Empty, -1);
}

public sealed class AgentHandle : IDisposable
{
    public AgentHandle(
        AIAgent agent,
        AgentSession session,
        ModelProfile profile,
        AgentModeProvider? modes,
        DomainSink sink,
        int budget,
        string workId,
        string sessionKey,
        string? scopeId)
    {
        Agent = agent;
        Session = session;
        Profile = profile;
        Modes = modes;
        Sink = sink;
        Budget = budget;
        WorkId = workId;
        SessionKey = sessionKey;
        ScopeId = scopeId;
    }

    public AIAgent Agent { get; }

    public AgentSession Session { get; }

    public ModelProfile Profile { get; }

    public AgentModeProvider? Modes { get; }

    public DomainSink Sink { get; }

    public int Budget { get; }

    public AgentInjectionProvider? Injections { get; init; }

    public DomainSubmission Submission { get; init; } = new();

    public AgentRoute Route { get; init; } = AgentRoute.Unset;

    public int PromptRevision { get; init; }

    public string Instructions { get; init; } = string.Empty;

    public string WorkId { get; }

    public string SessionKey { get; }

    public string? ScopeId { get; }

    public ConcurrentDictionary<string, ToolApprovalRequestContent> Pending { get; } =
        new(StringComparer.Ordinal);

    public ConcurrentDictionary<string, IReadOnlyList<string>> Searches { get; } =
        new(StringComparer.Ordinal);

    public AgentApproval Approval { get; init; } = new();

    public AgentDispatch? Dispatch { get; init; }

    internal bool Saved { get; set; }

    internal long LastUsed { get; set; }

    internal AgentResources? Resources { get; init; }

    public void Dispose()
    {
        Resources?.Dispose();
    }
}

public sealed class AgentApproval
{
    private readonly IAgentApprovalStore? _permanent;

    private volatile bool _current;

    private volatile bool _global;

    public AgentApproval(IAgentApprovalStore? permanent = null)
    {
        _permanent = permanent;
    }

    public bool Current
    {
        get => _current;
        set => _current = value;
    }

    public bool Global
    {
        get => _global;
        set => _global = value;
    }

    public void Remember()
    {
        if (_permanent is null)
        {
            _global = true;

            return;
        }

        _permanent.Remember();
    }

    public bool Allows(bool isDomain)
    {
        return _global || (_current && !isDomain);
    }
}
