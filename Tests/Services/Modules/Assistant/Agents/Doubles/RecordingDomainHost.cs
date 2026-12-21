using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public delegate ValueTask<AgentDomainRun?> DomainRunner(
    IAgentDomain domain,
    AgentDomainCall call,
    AgentInjection injection,
    CancellationToken token);

public sealed class RecordingDomainHost : IDomainHost
{
    private readonly DomainRunner _runner;

    public RecordingDomainHost(DomainRunner runner)
    {
        _runner = runner;
    }

    public List<AgentDomainCall> Runs { get; } = [];

    public List<int> Forgotten { get; } = [];

    public List<int> Discarded { get; } = [];

    public List<DomainBeat> Beats { get; } = [];

    public ValueTask<AgentDomainRun?> RunAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token,
        Action<DomainBeat>? beating = null)
    {
        Runs.Add(call);

        beating?.Invoke(new DomainBeat(domain.Key, string.Empty, "子域正在想"));

        return _runner(domain, call, injection, token);
    }

    public ValueTask ForgetAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        Forgotten.Add(rounds);

        return ValueTask.CompletedTask;
    }

    public ValueTask DiscardAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        int rounds,
        CancellationToken token)
    {
        Discarded.Add(rounds);

        return ValueTask.CompletedTask;
    }
}
