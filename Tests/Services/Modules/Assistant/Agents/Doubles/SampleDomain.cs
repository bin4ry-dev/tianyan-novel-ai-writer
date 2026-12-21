using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using global::TY.Services.Modules.Assistant.Agents;
using global::TY.Tests.Framework.Common;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class SampleDomain : IAgentDomain
{
    public const string DomainKey = "Sample";

    public const string QueryField = WorkArguments.Query;

    public const string GeneratedField = "generated";

    private static readonly WorkSchemas Tables = new(new RecordingLogger<WorkSchemas>());

    public string Key { get; init; } = DomainKey;

    public string SchemaKey { get; init; } = WorkDomains.WorldKey;

    public string DisplayName => "样例域";

    public string Instructions => "按出参 schema 返回一格 generated";

    public string OutputContract { get; init; } = string.Empty;

    public IReadOnlyList<string> Requires { get; init; } = [];

    public AgentScope Scope { get; init; } = AgentScope.Work;

    public AgentLane Lane { get; init; } = AgentLane.Structured;

    public bool Callable { get; init; } = true;

    public bool ResultViaTool { get; init; }

    public int Batch { get; init; } = 1;

    public int Paced { get; init; }

    public int Stride => Paced > 0 ? Paced : Batch;

    public JsonElement InputSchema => Tables.Input(SchemaKey);

    public JsonElement OutputSchema => Tables.Output(SchemaKey);

    public List<AgentEntryRef> Entries { get; } = [];

    public List<AgentDomainCall> Writes { get; } = [];

    public List<AgentDomainCall> Prepared { get; } = [];

    public List<AgentDomainCall> Reviewed { get; } = [];

    public List<string> Steps { get; } = [];

    public AgentReview Verdict { get; init; } = AgentReview.Clean;

    public Queue<AgentReview> Verdicts { get; } = new();

    public int Retries { get; init; }

    public bool Discards { get; init; } = true;

    public bool DiscardsOnFailedReview => Discards;

    public string Prompt { get; init; } = "按下面的问题改一版";

    public List<string> Prompts { get; } = [];

    public string Notice { get; init; } = string.Empty;

    public Func<AgentDomainCall, Exception?>? Fault { get; init; }

    public AgentDomainCall? Owed { get; init; }

    public Action? Landed { get; init; }

    public List<(string WorkId, string OperationId)> Completed { get; } = [];

    public void Complete(string workId, string operationId)
    {
        Completed.Add((workId, operationId));
    }

    public Action<string>? Observed { get; init; }

    public IReadOnlyList<AgentIssue> Unwritten { get; init; } = [];

    public Func<AgentPlanStep, AgentPlanTally, AgentPlanUnit?>? Planner { get; init; }

    public Func<AgentPlanStep, AgentPlanStep>? Fitter { get; init; }

    public AgentPlanStep Fit(string workId, AgentPlanStep step)
    {
        return Fitter is { } fitter ? fitter(step) : step;
    }

    public int Asked { get; init; }

    public bool WritesBatch { get; init; }

    public List<int> Batches { get; } = [];

    public Func<int, Exception?>? WriteFault { get; init; }

    public ValueTask<AgentPlanUnit?> NextAsync(
        string workId,
        AgentPlanStep step,
        AgentPlanTally tally,
        CancellationToken token)
    {
        if (Planner is { } planner)
        {
            return ValueTask.FromResult(planner(step, tally));
        }

        return ValueTask.FromResult<AgentPlanUnit?>(
            tally.Rounds == 0 ? new AgentPlanUnit(step.Arguments) { Asked = 1 } : null);
    }

    public ValueTask<AgentPreparation> PrepareAsync(AgentDomainCall call, CancellationToken token)
    {
        Prepared.Add(call);
        Steps.Add(nameof(PrepareAsync));
        Observed?.Invoke(nameof(PrepareAsync));

        if (Fault?.Invoke(call) is { } fault)
        {
            return ValueTask.FromException<AgentPreparation>(fault);
        }

        int counted = call.Arguments.ValueKind == JsonValueKind.Object
            && call.Arguments.TryGetProperty(WorkArguments.Count, out JsonElement count)
            && count.ValueKind == JsonValueKind.Number
            && count.TryGetInt32(out int number)
            && number > 0
                ? number
                : 0;

        AgentDomainCall prepared = call with { Batch = counted > 0 ? counted : Asked > 0 ? Asked : Batch };

        if (Notice.Length > 0)
        {
            using JsonDocument document = JsonDocument.Parse(
                $"{{\"{AgentNotices.Argument}\":{JsonSerializer.Serialize(Notice)}}}");

            prepared = prepared with { Arguments = document.RootElement.Clone() };
        }

        return ValueTask.FromResult(Owed is { } owed
            ? new AgentPreparation(prepared) { Debts = [new AgentPreparation(owed)] }
            : new AgentPreparation(prepared));
    }

    public ValueTask<AgentReview> ReviewAsync(AgentDomainCall call, CancellationToken token)
    {
        Reviewed.Add(call);
        Steps.Add(nameof(ReviewAsync));
        Observed?.Invoke(nameof(ReviewAsync));

        return ValueTask.FromResult(Verdicts.Count > 0 ? Verdicts.Dequeue() : Verdict);
    }

    public ValueTask<string> RetryAsync(AgentDomainCall call, AgentReview review, CancellationToken token)
    {
        Steps.Add(nameof(RetryAsync));

        string prompt = review.Passed ? string.Empty : Prompt;

        Prompts.Add(prompt);

        return ValueTask.FromResult(prompt);
    }

    public string Preview(string workId, JsonElement arguments)
    {
        return arguments.TryGetProperty(WorkArguments.Query, out JsonElement query)
            && query.ValueKind == JsonValueKind.String
            && query.GetString() is { Length: > 0 } spoken
                ? string.Concat("预览:", spoken)
                : string.Empty;
    }

    public ValueTask<IReadOnlyList<AgentEntryRef>> ListAsync(
        string workId,
        string? scopeId,
        CancellationToken token)
    {
        Observed?.Invoke(nameof(ListAsync));

        return ValueTask.FromResult<IReadOnlyList<AgentEntryRef>>([.. Entries]);
    }

    public ValueTask<JsonElement?> ReadAsync(string workId, string entryId, CancellationToken token)
    {
        Observed?.Invoke(nameof(ReadAsync));
        using JsonDocument document = JsonDocument.Parse($"{{\"entryId\":\"{entryId}\"}}");

        return ValueTask.FromResult<JsonElement?>(document.RootElement.Clone());
    }

    public ValueTask<AgentDomainCall> WriteAsync(AgentDomainCall call, CancellationToken token)
    {
        Writes.Add(call);
        Steps.Add(nameof(WriteAsync));
        Observed?.Invoke(nameof(WriteAsync));
        Batches.Add(call.Batch);

        if (WriteFault?.Invoke(Writes.Count) is { } fault)
        {
            return ValueTask.FromException<AgentDomainCall>(fault);
        }

        if (Unwritten.Count > 0)
        {
            return ValueTask.FromResult(call with { Entries = [], Issues = Unwritten });
        }

        if (!WritesBatch)
        {
            Landed?.Invoke();

            return ValueTask.FromResult(call with { Entries = [new AgentEntryRef(Key, $"{Key}-{Writes.Count:D4}", "样例条目")] });
        }

        int count = Math.Max(1, call.Batch);
        List<AgentEntryRef> written = new(count);

        for (int index = 0; index < count; index++)
        {
            _minted++;

            written.Add(new AgentEntryRef(Key, $"{Key}-{_minted:D4}", "样例条目"));
        }

        Landed?.Invoke();

        return ValueTask.FromResult(call with { Entries = written });
    }

    private int _minted;
}
