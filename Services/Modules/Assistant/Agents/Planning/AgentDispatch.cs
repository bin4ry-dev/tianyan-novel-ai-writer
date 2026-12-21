using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentDispatch
{
    private readonly object _gate = new();

    private readonly Dictionary<string, int> _ranks = new(StringComparer.Ordinal);

    private IList<ChatMessage>? _batch;

    private int _iteration = -1;

    private IReadOnlyList<string> _batchOrder = [];

    private string _claimed = string.Empty;

    private AgentPlanOrder? _scheduled;

    private AgentSession? _session;

    private AgentModeProvider? _modes;

    private IReadOnlyList<GenerationAttachment> _attachments = [];

    private const string AttachmentsStateKey = "TY.Agents.Attachments";

    private static readonly JsonSerializerOptions AttachmentOptions = new()
    {
        TypeInfoResolver = AgentDispatchJson.Default
    };

    private volatile bool _planning;

    public AgentDispatch(IAgentDomainSource domains)
    {
        for (int index = 0; index < domains.All.Count; index++)
        {
            _ranks.TryAdd(domains.All[index].Key, index);
        }
    }

    public bool Planning
    {
        get => _planning;
        set => _planning = value;
    }

    public IReadOnlyList<GenerationAttachment> Attachments
    {
        get
        {
            lock (_gate)
            {
                return _attachments;
            }
        }
    }

    public async ValueTask SetModeAsync(string modeKey, CancellationToken token)
    {
        if (_session is not null && _modes is not null)
        {
            await _modes.SetModeAsync(_session, modeKey, token);
        }

        Planning = modeKey == GenerationModes.Plan;
    }

    public void Bind(AgentSession session, AgentModeProvider? modes = null)
    {
        lock (_gate)
        {
            _session = session;
            _modes = modes;
            _attachments = session.StateBag.TryGetValue(
                AttachmentsStateKey,
                out GenerationAttachment[]? attachments,
                AttachmentOptions)
                    ? attachments ?? []
                    : [];
        }
    }

    public AgentPlanPending? Pending
    {
        get
        {
            lock (_gate)
            {
                return _session is null ? null : AgentPlanPendings.Read(_session);
            }
        }
        set
        {
            lock (_gate)
            {
                if (_session is not null)
                {
                    AgentPlanPendings.Write(_session, value);
                }
            }
        }
    }

    public bool Scheduled
    {
        get
        {
            lock (_gate)
            {
                return _scheduled is not null;
            }
        }
    }

    public void Begin()
    {
        Reset(null);
    }

    public void Begin(IReadOnlyList<GenerationAttachment> attachments)
    {
        Reset(attachments);
    }

    private void Reset(IReadOnlyList<GenerationAttachment>? attachments)
    {
        lock (_gate)
        {
            _batch = null;
            _iteration = -1;
            _batchOrder = [];
            _claimed = string.Empty;
            _scheduled = null;

            if (attachments is null)
            {
                return;
            }

            _attachments = [.. attachments];

            if (_session is null)
            {
                return;
            }

            if (_attachments.Count == 0)
            {
                _session.StateBag.TryRemoveValue(AttachmentsStateKey);
            }
            else
            {
                _session.StateBag.SetValue(AttachmentsStateKey, _attachments.ToArray(), AttachmentOptions);
            }
        }
    }

    public void Schedule(AgentPlanOrder order)
    {
        lock (_gate)
        {
            _scheduled = order;
        }
    }

    public AgentPlanOrder? TakeScheduled()
    {
        lock (_gate)
        {
            AgentPlanOrder? taken = _scheduled;

            _scheduled = null;

            return taken;
        }
    }

    public int Rank(string domainKey)
    {
        return _ranks.TryGetValue(domainKey, out int rank) ? rank : int.MaxValue;
    }

    public IReadOnlyList<string> Ordered(params string[] domainKeys)
    {
        return [.. domainKeys.Distinct(StringComparer.Ordinal).OrderBy(Rank)];
    }

    public bool TryLead(out IReadOnlyList<string> order)
    {
        order = [];

        if (FunctionInvokingChatClient.CurrentContext is not { } invoking)
        {
            return true;
        }

        lock (_gate)
        {
            if (ReferenceEquals(_batch, invoking.Messages) && _iteration == invoking.Iteration)
            {
                order = _batchOrder;

                return false;
            }

            string? callId = invoking.CallContent?.CallId;
            IReadOnlyList<FunctionCallContent> siblings = callId is { Length: > 0 } id ? Siblings(invoking, id) : [];
            IReadOnlyList<string> spread = Ordered([.. siblings.SelectMany(Domains)]);

            if (siblings.Count > 1 && siblings.MinBy(Ranked) is { } lead && lead.CallId != callId)
            {
                order = spread;

                return false;
            }

            _batch = invoking.Messages;
            _iteration = invoking.Iteration;
            _batchOrder = spread;

            return true;
        }
    }

    public bool TryAdmit(string domainKey, out string claimed)
    {
        claimed = string.Empty;

        if (!_ranks.ContainsKey(domainKey))
        {
            return true;
        }

        lock (_gate)
        {
            if (_scheduled is { Steps.Count: > 0 } plan)
            {
                claimed = plan.Lead;

                return false;
            }

            if (_claimed.Length == 0)
            {
                _claimed = domainKey;

                return true;
            }

            claimed = _claimed;

            return string.Equals(_claimed, domainKey, StringComparison.Ordinal);
        }
    }

    public void Release(string domainKey)
    {
        lock (_gate)
        {
            if (string.Equals(_claimed, domainKey, StringComparison.Ordinal))
            {
                _claimed = string.Empty;
            }
        }
    }

    private IReadOnlyList<FunctionCallContent> Siblings(FunctionInvocationContext invoking, string callId)
    {
        foreach (ChatMessage message in invoking.Messages)
        {
            List<FunctionCallContent> calls = [];
            bool found = false;

            foreach (AIContent content in message.Contents)
            {
                if (Called(content) is not { } call)
                {
                    continue;
                }

                found |= call.CallId == callId;

                if (Dispatches(call.Name))
                {
                    calls.Add(call);
                }
            }

            if (found)
            {
                return calls;
            }
        }

        return [];
    }

    private int Ranked(FunctionCallContent call)
    {
        int best = int.MaxValue;

        foreach (string key in Domains(call))
        {
            best = Math.Min(best, Rank(key));
        }

        return best;
    }

    private IEnumerable<string> Domains(FunctionCallContent call)
    {
        if (call.Name != ComposeFunction.ToolName)
        {
            return [call.Name];
        }

        if (call.Arguments is null
            || !call.Arguments.TryGetValue("steps", out object? raw)
            || raw is not JsonElement { ValueKind: JsonValueKind.Array } steps)
        {
            return [];
        }

        List<string> keys = [];

        foreach (JsonElement step in steps.EnumerateArray())
        {
            if (ComposeFunction.Keyed(step) is { Length: > 0 } key)
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    private bool Dispatches(string name)
    {
        return name == ComposeFunction.ToolName || _ranks.ContainsKey(name);
    }

    private static FunctionCallContent? Called(AIContent content)
    {
        return content switch
        {
            FunctionCallContent call => call,
            ToolApprovalRequestContent { ToolCall: FunctionCallContent asked } => asked,
            _ => null
        };
    }
}

public sealed class DomainFunction : AIFunction
{
    private readonly IAgentDomain _domain;

    private readonly string _workId;

    private readonly IDomainHost _host;

    private readonly DomainSink _sink;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    private readonly AgentDispatch? _dispatch;

    private readonly JsonElement _schema;

    public DomainFunction(
        IAgentDomain domain,
        string workId,
        IDomainHost host,
        DomainSink sink,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger,
        AgentDispatch? dispatch = null)
    {
        _domain = domain;
        _workId = workId;
        _host = host;
        _sink = sink;
        _domains = domains;
        _directives = directives;
        _logger = logger;
        _dispatch = dispatch;
        _schema = domain.InputSchema;
    }

    public override string Name => _domain.Key;

    public override string Description => _domain.DisplayName;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        if (_dispatch is not null && !_dispatch.TryLead(out IReadOnlyList<string> order))
        {
            _logger.LogWarning("主对话一次回复里叫了不止一次域工具，{DomainKey} 这一次没有执行", _domain.Key);

            string detail = order.Count > 1 ? _directives.Serial(_domain.Key, order) : _directives.Repeated(_domain.Key);
            _sink.Diagnose(new GenerationDiagnostic(GenerationCause.Prerequisite) { Tool = _domain.Key, Detail = detail });

            return detail;
        }

        FunctionInvocationContext? invoking = FunctionInvokingChatClient.CurrentContext;
        bool reported = AgentFinals.Read(arguments);

        JsonElement packed = AgentFinals.Strip(AgentTools.Pack(arguments));

        AgentStepResult result = await DomainStep.TryRunAsync(
            _domain,
            _workId,
            packed,
            AgentTools.Text(arguments, AgentTools.ScopeArgument),
            _host,
            _sink,
            _domains,
            _directives,
            _logger,
            _dispatch,
            planned: false,
            reruns: false,
            cancellationToken,
            invoking?.CallContent?.CallId ?? string.Empty);

        if (reported && Settles(result))
        {
            Settled(invoking);
        }

        return result.Reply;
    }

    private static bool Settles(AgentStepResult result)
    {
        return result.Outcome is { } outcome
            && outcome.Produced >= outcome.Asked
            && result.Answer.Length == 0
            && result.Diagnostic is null;
    }

    private void Settled(FunctionInvocationContext? invoking)
    {
        if (invoking is not { FunctionCount: 1 })
        {
            _logger.LogInformation(
                "域 {DomainKey} 报了做完，但这一轮还有同批的其它调用，照旧交回主对话收尾",
                _domain.Key);

            return;
        }

        invoking.Terminate = true;

        _logger.LogInformation("域 {DomainKey} 报了做完且产出够数，这一轮不再叫主对话收尾", _domain.Key);
    }
}

public sealed record AgentStepResult(AgentDomainOutcome? Outcome, string Answer)
{
    public static AgentStepResult Spent { get; } = new(null, string.Empty);

    public string Cause { get; init; } = string.Empty;

    public GenerationDiagnostic? Diagnostic { get; init; }

    public string? Blocked => Answer.Length > 0 ? Answer : null;

    public object? Reply => Outcome is { } done
        ? Answer.Length > 0 ? done with { Fault = Answer } : done
        : Answer;
}

public sealed class AgentStepTally
{
    private readonly object _gate = new();

    private readonly List<AgentEntryRef> _landed = [];

    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    private int _wrote;

    public bool Wrote => Volatile.Read(ref _wrote) == 1;

    public int Asked { get; set; }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _landed.Count;
            }
        }
    }

    public IReadOnlyList<AgentEntryRef> Landed
    {
        get
        {
            lock (_gate)
            {
                return [.. _landed];
            }
        }
    }

    public void Mark()
    {
        Volatile.Write(ref _wrote, 1);
    }

    public void Land(IReadOnlyList<AgentEntryRef> entries)
    {
        lock (_gate)
        {
            foreach (AgentEntryRef entry in entries)
            {
                if (_seen.Add(string.Concat(entry.DomainKey, "/", entry.EntryId)))
                {
                    _landed.Add(entry);
                }
            }
        }
    }
}

public static class DomainStep
{
    public static async ValueTask<object?> RunAsync(
        IAgentDomain domain,
        string workId,
        JsonElement arguments,
        string? scope,
        IDomainHost host,
        DomainSink sink,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger,
        AgentDispatch? dispatch,
        CancellationToken token)
    {
        AgentStepResult result = await TryRunAsync(
            domain,
            workId,
            arguments,
            scope,
            host,
            sink,
            domains,
            directives,
            logger,
            dispatch,
            planned: false,
            reruns: true,
            token);

        return result.Reply;
    }

    public const int MaxReasonLength = 300;

    public const int PlanAttempts = 2;

    public static async ValueTask<AgentStepResult> TryRunAsync(
        IAgentDomain domain,
        string workId,
        JsonElement arguments,
        string? scope,
        IDomainHost host,
        DomainSink sink,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger,
        AgentDispatch? dispatch,
        bool planned,
        bool reruns,
        CancellationToken token,
        string callId = "",
        AgentStepTally? counted = null)
    {
        AgentStepTally tally = counted ?? new AgentStepTally();

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                AgentStepResult result = await GuardedAsync(
                    domain,
                    workId,
                    arguments,
                    scope,
                    host,
                    sink,
                    domains,
                    directives,
                    logger,
                    dispatch,
                    planned,
                    tally,
                    token,
                    callId);

                if (result.Diagnostic is { } diagnostic)
                {
                    sink.Diagnose(diagnostic);
                }

                return result;
            }
            catch (Exception error) when (error is not OperationCanceledException || !token.IsCancellationRequested)
            {
                if (!Retries(attempt, reruns, tally, error))
                {
                    logger.LogWarning(
                        "域 {DomainKey} 的子 agent 调用出错，这一步没有做完，出错前已经落盘 {Landed} 条，类型 {Type}",
                        domain.Key,
                        tally.Count,
                        error.GetType().Name);

                    AgentStepResult failed = Faulted(domain, directives, tally, error, attempt);
                    sink.Diagnose(GenerationDiagnostics.FromException(error) with { Tool = domain.Key });

                    return failed;
                }

                logger.LogWarning(
                    "域 {DomainKey} 这一步遇到瞬时故障且还没有落盘，自动重跑一次：{Reason}，类型 {Type}",
                    domain.Key,
                    Reason(error, directives),
                    error.GetType().Name);
            }
        }
    }

    private static AgentStepResult Faulted(
        IAgentDomain domain,
        IAgentDirectives directives,
        AgentStepTally tally,
        Exception error,
        int attempt)
    {
        string reason = Reason(error, directives);
        IReadOnlyList<AgentEntryRef> landed = tally.Landed;

        if (landed.Count > 0)
        {
            int asked = Math.Max(tally.Asked, landed.Count);

            return new AgentStepResult(
                new AgentDomainOutcome(domain.Key, asked, landed.Count, domain.Batch, landed),
                directives.PartlyFaulted(domain.Key, landed.Count, asked, reason))
            {
                Cause = reason
            };
        }

        return new AgentStepResult(
            null,
            attempt > 1 ? directives.Refaulted(domain.Key, reason) : directives.Faulted(domain.Key, reason))
        {
            Cause = reason
        };
    }

    private static bool Retries(int attempt, bool reruns, AgentStepTally tally, Exception error)
    {
        return attempt < PlanAttempts && reruns && !tally.Wrote && ModelFaults.Worth(error);
    }

    public static string Reason(Exception error, IAgentDirectives directives)
    {
        if (error is OperationCanceledException)
        {
            return string.Empty;
        }

        string spoken = directives.Feedback(GenerationDiagnostics.FromException(error));

        return spoken.Length <= MaxReasonLength ? spoken : string.Concat(spoken[..MaxReasonLength], "…");
    }

    private static async ValueTask<AgentStepResult> GuardedAsync(
        IAgentDomain domain,
        string workId,
        JsonElement arguments,
        string? scope,
        IDomainHost host,
        DomainSink sink,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger,
        AgentDispatch? dispatch,
        bool planned,
        AgentStepTally tally,
        CancellationToken token,
        string callId)
    {
        if (!planned && dispatch is not null && !dispatch.TryAdmit(domain.Key, out string claimed))
        {
            logger.LogWarning(
                "这一轮已经调用了域 {Claimed}，每轮只调一个业务域，{DomainKey} 这一次没有执行",
                claimed,
                domain.Key);

            string detail = directives.Serial(domain.Key, dispatch.Ordered(claimed, domain.Key));
            return new AgentStepResult(null, detail)
            {
                Diagnostic = new(GenerationCause.Prerequisite) { Tool = domain.Key, Detail = detail }
            };
        }

        IReadOnlyList<string> missing = AgentArguments.Missing(domain.InputSchema, arguments);

        if (missing.Count > 0)
        {
            logger.LogWarning("域 {DomainKey} 的必填字段没给齐：{Missing}", domain.Key, string.Join(",", missing));

            if (!planned)
            {
                dispatch?.Release(domain.Key);
            }

            return new AgentStepResult(null, directives.Missing(domain.Key, missing))
            {
                Diagnostic = new(GenerationCause.InvalidArguments)
                {
                    Tool = domain.Key,
                    Detail = directives.Missing(domain.Key, missing)
                }
            };
        }

        AgentDomainCall call = new(workId, domain.Key)
        {
            ScopeId = scope,
            Arguments = arguments,
            Batch = domain.Batch,
            Attachments = dispatch?.Attachments ?? []
        };

        AgentPreparation prepared = await domain.PrepareAsync(call, token);

        call = prepared.Call;

        if (planned && call.Batch <= 0)
        {
            logger.LogInformation("域 {DomainKey} 在 {ScopeId} 下已经没有空位，计划换下一处", domain.Key, scope);

            return AgentStepResult.Spent;
        }

        if (AgentNotices.Read(call.Arguments) is { Length: > 0 } notice)
        {
            logger.LogInformation("域 {DomainKey} 的前置检查拦下了这一次生成", domain.Key);

            if (!planned)
            {
                dispatch?.Release(domain.Key);
            }

            return new AgentStepResult(null, notice)
            {
                Cause = directives.Held,
                Diagnostic = new(GenerationCause.Prerequisite) { Tool = domain.Key, Detail = notice }
            };
        }

        tally.Asked = Math.Max(1, call.Batch);
        GenerationDiagnostic? reportedFailure = null;

        AgentAttempt? attempt = await AgentRewrites.RunAsync(
            domain,
            prepared,
            host,
            null,
            owed =>
            {
                sink.Report(owed.Call.DomainKey, owed.Review.Issues);

                if (owed.Call.Revises)
                {
                    logger.LogInformation(
                        "前置的对齐与补齐先跑完了域 {DomainKey}，改了已有的 {Count} 条",
                        owed.Call.DomainKey,
                        owed.Call.Entries.Count);

                    return ValueTask.CompletedTask;
                }

                if (owed.Call.Entries.Count > 0)
                {
                    sink.Land(owed.Call, domain.Key, callId);
                }

                logger.LogInformation(
                    "前置调用先跑完了域 {DomainKey} 的 {ScopeId}",
                    owed.Call.DomainKey,
                    owed.Call.ScopeId);

                return ValueTask.CompletedTask;
            },
            token,
            beat =>
            {
                reportedFailure = beat.Diagnostic ?? reportedFailure;
                sink.Beat(beat with { DomainKey = domain.Key, CallId = callId });
            },
            tally.Mark,
            domains,
            logger,
            saved =>
            {
                tally.Land(saved.Entries);

                if (saved.Entries.Count > 0)
                {
                    sink.Land(saved, domain.Key, callId);
                }
            });

        if (attempt is null)
        {
            logger.LogWarning("域 {DomainKey} 的子 agent 没有交出结果", domain.Key);

            return new AgentStepResult(null, reportedFailure is null
                ? directives.Unfinished(domain.Key, [])
                : directives.Feedback(reportedFailure))
            {
                Diagnostic = reportedFailure ?? new(GenerationCause.NoResult) { Tool = domain.Key }
            };
        }

        if (!attempt.Review.Passed)
        {
            logger.LogWarning(
                "域 {DomainKey} 重写 {Rounds} 轮之后仍然没过校验：{Rules}",
                domain.Key,
                attempt.Rounds,
                string.Join("，", attempt.Review.Issues.Select(issue => issue.RuleKey)));

            if (domain.DiscardsOnFailedReview)
            {
                IReadOnlyList<AgentIssue> refused = Refused(attempt.Review.Issues);

                sink.Report(domain.Key, refused);

                return new AgentStepResult(null, directives.Unfinished(domain.Key, refused))
                {
                    Diagnostic = new(GenerationCause.ValidationFailed)
                    {
                        Tool = domain.Key,
                        Detail = directives.Unfinished(domain.Key, refused)
                    }
                };
            }
        }

        sink.Report(domain.Key, attempt.Review.Issues);

        AgentDomainCall written = attempt.Settled
            ? attempt.Call
            : await domain.WriteAsync(attempt.Call, CancellationToken.None);

        tally.Mark();

        if (!attempt.Settled)
        {
            tally.Land(written.Entries);

            if (written.Entries.Count > 0)
            {
                sink.Land(written, domain.Key, callId);
            }
        }

        if (written.Entries.Count == 0)
        {
            logger.LogWarning("域 {DomainKey} 这一次没有产出可落盘的条目，不记卡片", domain.Key);

            sink.Report(domain.Key, written.Issues);

            return new AgentStepResult(
                null,
                directives.Unfinished(domain.Key, [.. attempt.Review.Issues, .. written.Issues]))
            {
                Diagnostic = new(GenerationCause.NoResult) { Tool = domain.Key }
            };
        }

        int asked = attempt.Asked > 0 ? attempt.Asked : written.Entries.Count;

        if (asked != written.Entries.Count)
        {
            logger.LogInformation(
                "域 {DomainKey} 这一次要 {Asked} 条，实际产出 {Produced} 条",
                domain.Key,
                asked,
                written.Entries.Count);
        }

        return new AgentStepResult(
            new AgentDomainOutcome(
                domain.Key,
                asked,
                written.Entries.Count,
                domain.Batch,
                written.Entries)
            {
                Fault = reportedFailure is null ? null : directives.Feedback(reportedFailure)
            },
            string.Empty)
        {
            Diagnostic = reportedFailure
        };
    }

    private static IReadOnlyList<AgentIssue> Refused(IReadOnlyList<AgentIssue> issues)
    {
        return [.. issues.Where(issue => issue.Severity == AgentIssueSeverity.Error)];
    }
}

[JsonSourceGenerationOptions]
[JsonSerializable(typeof(GenerationAttachment[]))]
internal sealed partial class AgentDispatchJson : JsonSerializerContext
{
}
