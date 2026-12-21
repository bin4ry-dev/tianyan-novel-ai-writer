using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkBudgetEnvelope
{
    public const int RewriteIssueChars = 200;

    private readonly WorkSchemas _schemas;

    private readonly IPromptCatalog _prompts;

    public WorkBudgetEnvelope(WorkSchemas schemas, IPromptCatalog prompts)
    {
        _schemas = schemas;
        _prompts = prompts;
    }

    public int Tokens(string domainKey, JsonElement arguments)
    {
        string instructions = AgentComposer.Instruct(
            _schemas.Instructions(domainKey),
            _prompts.ForDomain(domainKey),
            _schemas.OutputContract(domainKey));

        int asked = WorkTokens.Estimate(
            AgentComposer.Request(WorkRequests.Compose(arguments), _schemas.Closing));

        return WorkTokens.Estimate(instructions) + System.Math.Max(asked, Revision());
    }

    private int Revision()
    {
        WorkSchemaRewrite words = _schemas.Rewrite;

        int templates = WorkTokens.Estimate(
            words.Preamble ?? string.Empty,
            words.PolishPreamble ?? string.Empty,
            words.Issues ?? string.Empty,
            words.Baseline ?? string.Empty,
            words.Contract ?? string.Empty,
            words.PolishContract ?? string.Empty,
            words.ChangesOnly ?? string.Empty,
            words.Whole ?? string.Empty,
            words.Refill ?? string.Empty,
            words.Reshape ?? string.Empty);

        return templates
            + WorkTokens.ForChars(WorkLedgerThresholds.RewriteIssues * RewriteIssueChars);
    }
}
