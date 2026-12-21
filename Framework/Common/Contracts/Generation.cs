using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TY.Framework.Common.Contracts;

public static class GenerationModes
{
    public const string Step = "Step";

    public const string Plan = "Plan";

    public const string Keep = "";

    public static IReadOnlyList<string> All { get; } = [Step, Plan];
}

public static class GenerationRoles
{
    public const string User = "User";

    public const string Assistant = "Assistant";

    public const string System = "System";

    public const string Tool = "Tool";
}

public static class GenerationTools
{
    public const string List = "ListEntries";

    public const string Read = "ReadEntry";

    public const string Search = "SearchEntries";

    public const string Brief = "ReadBrief";

    public const string Submit = "SubmitEntry";

    public const string Compose = "Compose";
}

public static class GenerationEfforts
{
    public const string Off = "none";
}

public sealed record GenerationAttachment(string Name, string Text);

public sealed record GenerationReference(string DomainKey, string EntryId, string Title);

public enum GenerationApprovalScope
{
    Once,
    Current,
    Global,
    Permanent
}

public abstract record GenerationTurn
{
    public sealed record Message(string Body) : GenerationTurn
    {
        public IReadOnlyList<GenerationAttachment> Attachments { get; init; } = [];

        public string Id { get; init; } = string.Empty;
    }

    public sealed record Approval(
        string CallId,
        bool Approved,
        string Reason,
        GenerationApprovalScope Scope = GenerationApprovalScope.Once) : GenerationTurn;

    public sealed record Resume : GenerationTurn
    {
        public bool Plan { get; init; }

        public GenerationDiagnostic? Previous { get; init; }
    }
}

public sealed record GenerationRequest(string WorkId, string SessionKey, GenerationTurn Turn)
{
    public string? ScopeId { get; init; }

    public string ModeKey { get; init; } = GenerationModes.Keep;

    public string TargetKey { get; init; } = string.Empty;

    public IReadOnlyList<string> EntryIds { get; init; } = [];

    public IReadOnlyList<GenerationReference> References { get; init; } = [];

    public string ProviderKey { get; init; } = string.Empty;

    public string ModelId { get; init; } = string.Empty;

    public string OperationId { get; init; } = string.Empty;
}

public abstract record GenerationUpdate
{
    public sealed record Text(string Delta) : GenerationUpdate
    {
        public string MessageId { get; init; } = string.Empty;
    }

    public sealed record Reasoning(string Delta) : GenerationUpdate
    {
        public string MessageId { get; init; } = string.Empty;
    }

    public sealed record Thought(int Seconds) : GenerationUpdate;

    public sealed record Tool(string CallId, string Name, string Summary) : GenerationUpdate
    {
        public string Arguments { get; init; } = string.Empty;
    }

    public sealed record Search(IReadOnlyList<string> Keywords, IReadOnlyList<string> Results) : GenerationUpdate;

    public sealed record Domain(string DomainKey, IReadOnlyList<AgentEntryRef> Entries) : GenerationUpdate
    {
        public long Tokens { get; init; }
    }

    public sealed record Approval(string CallId, string Name, string Arguments) : GenerationUpdate;

    public sealed record Progress(int Completed, int Total, string Label) : GenerationUpdate
    {
        public GenerationProgressUnit Unit { get; init; } = GenerationProgressUnit.Chapter;
    }

    public sealed record Plan(IReadOnlyList<AgentPlanLine> Lines) : GenerationUpdate;

    public sealed record Usage(long InputTokens, long OutputTokens, int InputBudget) : GenerationUpdate;

    public sealed record Issue(string DomainKey, AgentIssue Detail) : GenerationUpdate;

    public sealed record Working(string DomainKey, string CallId, string Delta) : GenerationUpdate;

    public sealed record Waiting(int Seconds, int Limit) : GenerationUpdate;

    public sealed record Diagnostic(GenerationDiagnostic Detail) : GenerationUpdate;

    public sealed record Completion(bool Cancelled, string Reason) : GenerationUpdate
    {
        public bool Exhausted { get; init; }

        public GenerationDiagnostic? Stop { get; init; }
    }
}

public enum GenerationStepKind
{
    Tool,
    Search
}

public enum GenerationProgressUnit
{
    Chapter,
    Step
}

public sealed record GenerationStep(GenerationStepKind Kind, string Name, string Body)
{
    public IReadOnlyList<string> Keywords { get; init; } = [];

    public IReadOnlyList<AgentEntryRef> Entries { get; init; } = [];

    public string Arguments { get; init; } = string.Empty;
}

public sealed record GenerationMessage(string Role, string Body)
{
    public GenerationDiagnostic? Diagnostic { get; init; }

    public string Id { get; init; } = string.Empty;

    public string Reasoning { get; init; } = string.Empty;

    public DateTimeOffset CreatedAt { get; init; }

    public IReadOnlyList<string> Mentions { get; init; } = [];

    public IReadOnlyList<GenerationReference> References { get; init; } = [];

    public IReadOnlyList<GenerationAttachment> Attachments { get; init; } = [];

    public IReadOnlyList<GenerationStep> Steps { get; init; } = [];

    public int ThoughtSeconds { get; init; }
}

public enum GenerationRebuildState
{
    Skipped,
    Rebuilt,
    Mended,
    Failed
}

public sealed record GenerationRebuild(GenerationRebuildState State, int Messages)
{
    public static GenerationRebuild Skipped { get; } = new(GenerationRebuildState.Skipped, 0);

    public static GenerationRebuild Failed { get; } = new(GenerationRebuildState.Failed, 0);
}

public sealed record GenerationGap(string BeforeId, IReadOnlyList<GenerationMessage> Messages);

public sealed record GenerationHistory(bool Ready, IReadOnlyList<GenerationMessage> Messages)
{
    public string ModeKey { get; init; } = string.Empty;

    public static GenerationHistory Unavailable { get; } = new(false, []);
}

public interface IGenerationScope
{
    string Current { get; }

    bool IsInside { get; }

    IDisposable Begin(string operationId);
}

public static class GenerationOperation
{
    public const int MaxLength = 64;

    public static string Create()
    {
        return Guid.NewGuid().ToString("N");
    }

    public static string Derive(string operationId, string part)
    {
        string root = operationId.Trim();
        string tail = part.Trim();

        if (tail.Length == 0)
        {
            return root;
        }

        string joined = root + "-" + tail;

        return joined.Length <= MaxLength
            ? joined
            : root + "-" + Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(tail)))[..16];
    }
}

public interface IGenerationRunner
{
    IAsyncEnumerable<GenerationUpdate> RunAsync(GenerationRequest request, CancellationToken token);

    ValueTask ConcludeAsync(GenerationRequest request, bool produced, CancellationToken token);

    ValueTask<GenerationHistory> HistoryAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token);

    ValueTask<GenerationRebuild> RebuildAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationMessage> messages,
        CancellationToken token);

    ValueTask<GenerationRebuild> MendAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        IReadOnlyList<GenerationGap> gaps,
        CancellationToken token);

    ValueTask RememberAsync(GenerationRequest request, CancellationToken token);

    ValueTask DiagnoseAsync(GenerationRequest request, GenerationDiagnostic diagnostic, CancellationToken token)
    {
        return ValueTask.CompletedTask;
    }

    ValueTask ClearAsync(string workId, CancellationToken token);

    void Release(string workId, string? sessionKey = null, string? scopeId = null)
    {
    }

    void Forget()
    {
    }

    ValueTask<bool> RemoveAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token);
}

public enum ModelRole
{
    Chat,
    Structured,
    Polish
}

public sealed record ModelOption(string ProviderKey, string ModelId, string Title);

public sealed record ModelQuickView
{
    public static ModelQuickView Empty { get; } = new();

    public IReadOnlyList<ModelOption> Candidates { get; init; } = [];

    public ModelOption? Primary { get; init; }

    public ModelOption? Fallback { get; init; }

    public bool SupportsThinking { get; init; }

    public bool CanTurnOffThinking { get; init; }

    public bool CanEditThinking { get; init; }

    public bool ThinksSilently { get; init; }

    public bool SupportsFast { get; init; }

    public IReadOnlyList<string> Efforts { get; init; } = [];

    public IReadOnlyList<int> Tiers { get; init; } = [];

    public int Context { get; init; }

    public bool? Thinking { get; init; }

    public string Effort { get; init; } = string.Empty;

    public int? ContextTier { get; init; }

    public bool? Fast { get; init; }
}

public sealed record ModelTuneEdit
{
    public bool? Thinking { get; init; }

    public string Effort { get; init; } = string.Empty;

    public int? ContextTier { get; init; }

    public bool? Fast { get; init; }
}

public interface IModelChoices
{
    event System.Action? Changed;

    IReadOnlyList<ModelOption> ForChat();

    ModelQuickView Quick(ModelRole role, string providerKey, string modelId);

    Task AssignAsync(ModelRole role, ModelOption? primary, ModelOption? fallback, CancellationToken token);

    Task TuneAsync(ModelOption model, ModelTuneEdit edit, CancellationToken token);
}
