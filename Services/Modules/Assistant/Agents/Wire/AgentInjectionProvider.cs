using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentInjectionCarry
{
    public string Baseline { get; set; } = string.Empty;

    public string Memory { get; set; } = string.Empty;

    public string Design { get; set; } = string.Empty;

    public string Task { get; set; } = string.Empty;
}

public sealed class AgentInjectionProvider : AIContextProvider
{
    public const string StateKey = "TY.Agents.Injection";

    private readonly ProviderSessionState<AgentInjectionCarry> _state =
        new(_ => new AgentInjectionCarry(), StateKey);

    private readonly IList<AITool> _readers;

    private readonly AgentPrelude _prelude;

    public AgentInjectionProvider(IList<AITool> readers, AgentPrelude prelude)
    {
        _readers = readers;
        _prelude = prelude;
    }

    public override IReadOnlyList<string> StateKeys => [_state.StateKey];

    public void Carry(AgentSession session, AgentInjection injection)
    {
        _state.SaveState(
            session,
            new AgentInjectionCarry
            {
                Baseline = injection.Baseline,
                Memory = injection.Memory,
                Design = injection.Design,
                Task = injection.Task
            });
    }

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        AgentInjectionCarry carried = _state.GetOrInitializeState(context.Session);

        _prelude.Set(AgentComposer.Context(
            carried.Baseline,
            carried.Design,
            carried.Memory,
            carried.Task));

        AIContext provided = new()
        {
            Tools = _readers
        };

        _state.SaveState(context.Session, new AgentInjectionCarry());

        return ValueTask.FromResult(provided);
    }
}
