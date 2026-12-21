using TY.Framework.Common.Contracts;

namespace TY.Tests.Framework.Common;

public sealed class FixedBudgets : IAgentBudgets
{
    public const int ContextTokens = 128_000;

    public const int OutputTokens = 16_000;

    public const int Rounds = 20;

    public const double Threshold = 0.8;

    public AgentBudget Domains { get; set; } =
        new(ContextTokens - OutputTokens, Rounds, Threshold)
        {
            ContextTokens = ContextTokens,
            OutputTokens = OutputTokens
        };
}
