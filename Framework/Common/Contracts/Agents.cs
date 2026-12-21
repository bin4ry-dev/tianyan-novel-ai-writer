using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Helpers.Json;

namespace TY.Framework.Common.Contracts;

public sealed record AgentEntryRef(string DomainKey, string EntryId, string Title)
{
    public string Category { get; init; } = string.Empty;
}

public sealed record AgentSearchResult(IReadOnlyList<AgentEntryRef> Entries)
{
    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed record AgentDomainOutcome(
    string DomainKey,
    int Asked,
    int Produced,
    int Ceiling,
    IReadOnlyList<AgentEntryRef> Entries)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fault { get; init; }
}

public sealed record AgentInjection(string Baseline, string Memory, string Design, string Task)
{
    public static AgentInjection None { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty);
}

public static class AgentComposer
{
    public const string RequestTag = "request";

    public static IReadOnlyList<string> Tags { get; } =
    [
        "role",
        "output_contract",
        "constraints",
        "chapter_plan",
        "changes_skeleton",
        "background",
        "memory",
        "task",
        RequestTag,
        "references",
        "erased",
        "plan",
        "seal",
        "final_instructions",
        "revision"
    ];

    public static string Guarded(string content, string tag)
    {
        if (content.IndexOf('<') < 0)
        {
            return content;
        }

        string held = Held(content, tag);

        foreach (string other in Tags)
        {
            if (!string.Equals(other, tag, StringComparison.Ordinal))
            {
                held = Balanced(held, other);
            }
        }

        return held;
    }

    public static string Section(string tag, string content)
    {
        string held = Guarded(content, tag);

        return held.Length == 0
            ? string.Empty
            : string.Concat("<", tag, ">\n", held.TrimEnd('\n'), "\n</", tag, ">");
    }

    public static string Context(string preformatted, string background, string memory, string task)
    {
        List<string> parts = [];

        if (preformatted.Length > 0)
        {
            parts.Add(preformatted);
        }

        Add(parts, "background", background);
        Add(parts, "memory", memory);
        Add(parts, "task", task);

        return string.Join("\n", parts);
    }

    public static string Role(string body)
    {
        return Section("role", body);
    }

    public static string Instruct(string baseline, string craft, string outputContract)
    {
        string body = craft.Length == 0
            ? baseline
            : baseline.Length == 0
                ? craft
                : string.Concat(baseline, Environment.NewLine, Environment.NewLine, craft);

        string role = body.Length == 0 ? string.Empty : Role(body);
        string contract = Section("output_contract", outputContract);

        if (role.Length == 0)
        {
            return contract;
        }

        return contract.Length == 0 ? role : string.Concat(role, Environment.NewLine, contract);
    }

    public static string Request(string arguments, string final)
    {
        string request = string.Concat(
            "<",
            RequestTag,
            ">\n",
            Guarded(arguments, RequestTag),
            "\n</",
            RequestTag,
            ">");

        return final.Length == 0
            ? request
            : string.Concat(request, "\n", Section("final_instructions", final));
    }

    public static string Revision(string text)
    {
        return Section("revision", text);
    }

    private static string Held(string content, string tag)
    {
        return content
            .Replace(Close(tag), Inert(Close(tag)), StringComparison.Ordinal)
            .Replace(Open(tag), Inert(Open(tag)), StringComparison.Ordinal);
    }

    private static string Balanced(string content, string tag)
    {
        string close = Close(tag);

        if (content.IndexOf(close, StringComparison.Ordinal) < 0)
        {
            return content;
        }

        string open = Open(tag);
        StringBuilder held = new(content.Length);
        int depth = 0;
        int at = 0;

        while (at < content.Length)
        {
            if (string.CompareOrdinal(content, at, open, 0, open.Length) == 0)
            {
                depth++;
                held.Append(open);
                at += open.Length;

                continue;
            }

            if (string.CompareOrdinal(content, at, close, 0, close.Length) == 0)
            {
                held.Append(depth > 0 ? close : Inert(close));

                if (depth > 0)
                {
                    depth--;
                }

                at += close.Length;

                continue;
            }

            held.Append(content[at]);
            at++;
        }

        return held.ToString();
    }

    private static string Open(string tag)
    {
        return string.Concat("<", tag, ">");
    }

    private static string Close(string tag)
    {
        return string.Concat("</", tag, ">");
    }

    private static string Inert(string tag)
    {
        return string.Concat("&lt;", tag.AsSpan(1, tag.Length - 2), "&gt;");
    }

    private static void Add(List<string> parts, string tag, string content)
    {
        string section = Section(tag, content);

        if (section.Length > 0)
        {
            parts.Add(section);
        }
    }
}

public enum AgentIssueSeverity
{
    Notice,
    Warning,
    Error
}

public enum AgentIssueState
{
    Open,
    Ignored
}

public sealed record AgentIssue(string RuleKey, AgentIssueSeverity Severity)
{
    public IReadOnlyList<string> Arguments { get; init; } = [];

    public AgentIssueState State { get; init; } = AgentIssueState.Open;
}

public sealed record AgentReview(bool Passed, IReadOnlyList<AgentIssue> Issues)
{
    public static AgentReview Clean { get; } = new(true, []);
}

public sealed record AgentBudget(int InputTokens, int Rounds, double Threshold)
{
    public static AgentBudget Unknown { get; } = new(0, 0, 0);

    public bool IsKnown => InputTokens > 0 && Rounds > 0 && Threshold > 0;

    public int ContextTokens { get; init; }

    public int OutputTokens { get; init; }
}

public interface IAgentBudgets
{
    AgentBudget Domains { get; }
}

public enum AgentScope
{
    Work,
    Volume
}

public enum AgentLane
{
    Structured,
    Polish
}

public enum AgentOutputShape
{
    Parsed,
    Salvaged,
    Unparsed
}

public sealed record AgentDomainCall(string WorkId, string DomainKey)
{
    public string? ScopeId { get; init; }

    public JsonElement Arguments { get; init; }

    public JsonElement Generated { get; init; }

    public AgentOutputShape Shape { get; init; } = AgentOutputShape.Parsed;

    public long Tokens { get; init; }

    public int Batch { get; init; } = 1;

    public JsonElement Schema { get; init; }

    public bool Revises { get; init; }

    public IReadOnlyList<AgentEntryRef> Entries { get; init; } = [];

    public IReadOnlyList<AgentIssue> Issues { get; init; } = [];

    public IReadOnlyList<GenerationAttachment> Attachments { get; init; } = [];
}

public sealed record AgentPreparation(AgentDomainCall Call)
{
    public AgentInjection Injection { get; init; } = AgentInjection.None;

    public IReadOnlyList<AgentPreparation> Debts { get; init; } = [];
}

public interface IAgentDomain
{
    string Key { get; }

    string DisplayName { get; }

    string Instructions { get; }

    string OutputContract => string.Empty;

    IReadOnlyList<string> Requires { get; }

    AgentScope Scope { get; }

    AgentLane Lane => AgentLane.Structured;

    bool Callable => true;

    bool Searchable => false;

    int Batch { get; }

    int Stride => Batch;

    JsonElement Slice(JsonElement arguments, int count, IReadOnlyList<string> produced)
    {
        return arguments;
    }

    ValueTask<AgentPlanUnit?> NextAsync(
        string workId,
        AgentPlanStep step,
        AgentPlanTally tally,
        CancellationToken token)
    {
        return ValueTask.FromResult<AgentPlanUnit?>(
            tally.Rounds == 0 ? new AgentPlanUnit(step.Arguments) { Asked = 1 } : null);
    }

    AgentPlanStep Fit(string workId, AgentPlanStep step)
    {
        return step;
    }

    AgentPlanStep Fit(string workId, AgentPlanStep step, IReadOnlyList<AgentPlanStep> preceding, int done)
    {
        return Fit(workId, step);
    }

    int Retries => 0;

    bool DiscardsOnFailedReview => true;

    bool ResultViaTool => false;

    JsonElement InputSchema { get; }

    JsonElement OutputSchema { get; }

    ValueTask<AgentPreparation> PrepareAsync(AgentDomainCall call, CancellationToken token);

    ValueTask<AgentReview> ReviewAsync(AgentDomainCall call, CancellationToken token)
    {
        return ValueTask.FromResult(AgentReview.Clean);
    }

    ValueTask<string> RetryAsync(AgentDomainCall call, AgentReview review, CancellationToken token)
    {
        return ValueTask.FromResult(string.Empty);
    }

    string Preview(string workId, JsonElement arguments)
    {
        return string.Empty;
    }

    string ComposeRequest(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Undefined ? "{}" : JsonText.Readable(arguments);
    }

    ValueTask<IReadOnlyList<AgentEntryRef>> ListAsync(
        string workId,
        string? scopeId,
        CancellationToken token);

    ValueTask<IReadOnlyList<AgentEntryRef>> SearchAsync(
        string workId,
        string query,
        int limit,
        CancellationToken token)
    {
        return ValueTask.FromResult<IReadOnlyList<AgentEntryRef>>([]);
    }

    async ValueTask<AgentSearchResult> SearchDetailedAsync(
        string workId,
        string query,
        int limit,
        CancellationToken token)
    {
        IReadOnlyList<AgentEntryRef> entries = await SearchAsync(workId, query, limit, token);
        return new(entries)
        {
            Diagnostic = entries.Count == 0 ? new(GenerationCause.NoResult) { Tool = GenerationTools.Search } : null
        };
    }

    ValueTask<JsonElement?> ReadAsync(string workId, string entryId, CancellationToken token);

    ValueTask<AgentDomainCall> WriteAsync(AgentDomainCall call, CancellationToken token);

    void Complete(string workId, string operationId)
    {
    }
}

public interface IAgentDomainSource
{
    IReadOnlyList<IAgentDomain> All { get; }

    IAgentDomain? Find(string? key);
}

public sealed record AgentToolCall(string WorkId, JsonElement Arguments);

public sealed record AgentToolReply(string Text)
{
    public string ModeKey { get; init; } = GenerationModes.Keep;
}

public interface IAgentTool
{
    string Name { get; }

    string Description { get; }

    JsonElement JsonSchema { get; }

    bool IsReadOnly { get; }

    bool AsksApproval => !IsReadOnly;

    string Preview(JsonElement arguments)
    {
        return string.Empty;
    }

    ValueTask<object?> InvokeAsync(AgentToolCall call, CancellationToken token);
}

public interface IAgentBrief
{
    ValueTask<IReadOnlyList<string>> RecentAsync(string workId, int limit, CancellationToken token);
}

public interface IAgentDirectives
{
    string Feedback(GenerationDiagnostic diagnostic);

    string Main { get; }

    string Closing { get; }

    string Resume { get; }

    string Expired { get; }

    string Submitted { get; }

    string Compose { get; }

    string Mode(string modeKey);

    string Tool(string toolKey);

    string Compaction(string domainKey);

    string Missing(string domainKey, IReadOnlyList<string> fields);

    string Unfinished(string domainKey, IReadOnlyList<AgentIssue> issues);

    string Faulted(string domainKey, string reason);

    string Refaulted(string domainKey, string reason)
    {
        return Faulted(domainKey, reason);
    }

    string PartlyFaulted(string domainKey, int produced, int asked, string reason)
    {
        return Faulted(domainKey, reason);
    }

    string PlanPending(int ordinal, IReadOnlyList<AgentPlanStep> remaining)
    {
        return Repeated(GenerationTools.Compose);
    }

    string PlanNothing => Unfinished(GenerationTools.Compose, []);

    string Held => string.Empty;

    string Interrupted(string toolKey);

    string Waiting(int seconds, int limit);

    string Stalled(int seconds);

    string Serial(string domainKey, IReadOnlyList<string> order);

    string Repeated(string domainKey);

    string Recap { get; }

    string Planned(IReadOnlyList<AgentPlanStep> steps);

    string Step(AgentPlanStep step);

    string Progressed(string domainKey, int done, int asked);

    string Outcome(AgentPlanReport report);
}

public interface IAgentSessionStore
{
    ValueTask<JsonElement?> ReadAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token);

    ValueTask WriteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        JsonElement state,
        CancellationToken token);

    ValueTask DeleteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token);

    ValueTask<IReadOnlyList<GenerationMessage>> BrokeAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token);

    ValueTask DeleteAllAsync(string workId, CancellationToken token);
}

public interface IAgentCheckpointStore
{
    string Directory(string workId);

    void Clear(string workId);
}

public interface IAgentApprovalStore
{
    bool Permanent { get; }

    void Remember();
}
