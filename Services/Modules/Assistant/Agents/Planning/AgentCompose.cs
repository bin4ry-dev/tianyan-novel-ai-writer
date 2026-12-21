using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class ComposeFunction : AIFunction
{
    public const string ToolName = GenerationTools.Compose;

    public const string ResumeArgument = "resume";

    public const string ReplaceArgument = "replace";

    private readonly string _workId;

    private readonly IDomainHost _host;

    private readonly DomainSink _sink;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    private readonly AgentDispatch? _dispatch;

    private readonly JsonElement _schema;

    private readonly string _description;

    public ComposeFunction(
        string workId,
        IDomainHost host,
        DomainSink sink,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        ILogger logger,
        AgentDispatch? dispatch = null)
    {
        _workId = workId;
        _host = host;
        _sink = sink;
        _domains = domains;
        _directives = directives;
        _logger = logger;
        _dispatch = dispatch;
        _description = directives.Compose;
        _schema = BuildSchema(domains);
    }

    public override string Name => ToolName;

    public override string Description => _description;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        if (_dispatch is not null && !_dispatch.TryLead(out IReadOnlyList<string> order))
        {
            _logger.LogWarning("主对话一次回复里叫了不止一次域工具，连续构建这一次没有执行");

            return order.Count > 1 ? _directives.Serial(ToolName, order) : _directives.Repeated(ToolName);
        }

        JsonElement packed = AgentTools.Pack(arguments);
        bool resume = Flag(packed, ResumeArgument);
        bool replace = Flag(packed, ReplaceArgument);

        if (_dispatch is { } holding && (resume || !replace) && holding.Pending is { } pending)
        {
            if (resume)
            {
                return Resumed(holding, Patched(pending, packed));
            }

            _logger.LogWarning(
                "还有一份停在第 {Ordinal} 步的计划没做完，新计划没有接，交回模型问清是接着做还是换掉",
                pending.Ordinal);

            return _directives.PlanPending(pending.Ordinal, pending.Remaining);
        }

        if (resume)
        {
            _logger.LogInformation("要接着做的计划已经不在了，没有可以接着做的");

            return _directives.PlanNothing;
        }

        if (!packed.TryGetProperty("steps", out JsonElement steps)
            || steps.ValueKind != JsonValueKind.Array
            || steps.GetArrayLength() == 0)
        {
            _logger.LogWarning("连续构建没有收到任何步骤");

            return _directives.Unfinished(ToolName, []);
        }

        if (_dispatch is { Planning: true } planning)
        {
            object? scheduled = Schedule(planning, packed);

            if (replace && planning.Scheduled)
            {
                Dropped(planning);
            }

            return scheduled;
        }

        if (replace && _dispatch is { } dropping)
        {
            Dropped(dropping);
        }

        List<AgentDomainOutcome> done = [];

        IEnumerable<JsonElement> planned = _dispatch is { } ranking
            ? steps.EnumerateArray().OrderBy(step => ranking.Rank(Keyed(step)))
            : steps.EnumerateArray();

        foreach (JsonElement step in planned)
        {
            if (step.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string key = Keyed(step);

            IAgentDomain? domain = _domains.Find(key);

            if (domain is null || !domain.Callable)
            {
                _logger.LogWarning("连续构建里有个用不了的域：{Domain}", key);

                return _directives.Missing(ToolName, [key]);
            }

            JsonElement args = step.TryGetProperty("arguments", out JsonElement given) && given.ValueKind == JsonValueKind.Object
                ? given
                : Empty();

            string? scope = args.TryGetProperty(AgentTools.ScopeArgument, out JsonElement scoped)
                && scoped.ValueKind == JsonValueKind.String
                ? scoped.GetString()
                : null;

            object? result = await DomainStep.RunAsync(
                domain,
                _workId,
                args,
                scope,
                _host,
                _sink,
                _domains,
                _directives,
                _logger,
                _dispatch,
                cancellationToken);

            if (result is AgentDomainOutcome outcome)
            {
                done.Add(outcome);

                continue;
            }

            _logger.LogInformation("连续构建停在域 {Domain}，把原因交回主对话", key);

            return result;
        }

        _logger.LogInformation("连续构建按计划完成 {Count} 个域", done.Count);

        return done;
    }

    public static string Keyed(JsonElement step)
    {
        return step.ValueKind == JsonValueKind.Object
            && step.TryGetProperty("domain", out JsonElement named)
            && named.ValueKind == JsonValueKind.String
                ? named.GetString() ?? string.Empty
                : string.Empty;
    }

    public static IReadOnlyList<AgentPlanStep> Steps(JsonElement packed, IAgentDomainSource domains)
    {
        if (!packed.TryGetProperty("steps", out JsonElement steps) || steps.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        Dictionary<string, int> ranks = new(StringComparer.Ordinal);

        for (int index = 0; index < domains.All.Count; index++)
        {
            ranks.TryAdd(domains.All[index].Key, index);
        }

        List<AgentPlanStep> planned = [];

        foreach (JsonElement step in steps.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            JsonElement args = step.TryGetProperty("arguments", out JsonElement given)
                && given.ValueKind == JsonValueKind.Object
                    ? given.Clone()
                    : Empty();

            planned.Add(new AgentPlanStep(Keyed(step), args));
        }

        return
        [
            .. planned.OrderBy(step => ranks.TryGetValue(step.DomainKey, out int rank) ? rank : int.MaxValue)
        ];
    }

    public static IReadOnlyList<AgentPlanStep> Fitted(
        IReadOnlyList<AgentPlanStep> steps,
        IAgentDomainSource domains,
        string workId,
        int done = 0)
    {
        List<AgentPlanStep> fitted = [];

        foreach (AgentPlanStep step in steps)
        {
            fitted.Add(domains.Find(step.DomainKey) is { } domain
                ? domain.Fit(workId, step, fitted, fitted.Count == 0 ? done : 0)
                : step);
        }

        return fitted;
    }

    private object? Schedule(AgentDispatch dispatch, JsonElement packed)
    {
        if (dispatch.Scheduled)
        {
            _logger.LogWarning("这一轮已经排好了一份计划，第二份连续构建没有接");

            return _directives.Repeated(ToolName);
        }

        IReadOnlyList<AgentPlanStep> steps = Fitted(Steps(packed, _domains), _domains, _workId);

        foreach (AgentPlanStep step in steps)
        {
            if (AgentNotices.Read(step.Arguments) is { Length: > 0 } notice)
            {
                return notice;
            }

            IAgentDomain? domain = _domains.Find(step.DomainKey);

            if (domain is null || !domain.Callable)
            {
                _logger.LogWarning("计划里有个用不了的域：{Domain}", step.DomainKey);

                return _directives.Missing(ToolName, [step.DomainKey]);
            }

            string[] missing =
            [
                .. AgentArguments.Missing(domain.InputSchema, step.Arguments)
                    .Where(field => field != AgentTools.ScopeArgument)
            ];

            if (missing.Length > 0)
            {
                _logger.LogWarning(
                    "计划里域 {DomainKey} 的必填字段没给齐：{Missing}",
                    domain.Key,
                    string.Join(",", missing));

                return _directives.Missing(domain.Key, missing);
            }
        }

        if (steps.Count == 0)
        {
            return _directives.Unfinished(ToolName, []);
        }

        FunctionInvocationContext? invoking = FunctionInvokingChatClient.CurrentContext;

        dispatch.Schedule(new AgentPlanOrder(invoking?.CallContent?.CallId ?? string.Empty, steps));

        if (invoking is not null && invoking.FunctionCallIndex == invoking.FunctionCount - 1)
        {
            invoking.Terminate = true;
        }

        _logger.LogInformation("计划模式排好了 {Count} 步，这一轮由编排按顺序执行", steps.Count);

        return _directives.Planned(steps);
    }

    private object? Resumed(AgentDispatch dispatch, AgentPlanPending pending)
    {
        if (dispatch.Scheduled)
        {
            _logger.LogWarning("这一轮已经排好了一份计划，接着做的那一份没有接");

            return _directives.Repeated(ToolName);
        }

        pending = pending.Fitted(_domains, _workId);
        FunctionInvocationContext? invoking = FunctionInvokingChatClient.CurrentContext;

        dispatch.Schedule(AgentPlanOrder.Resuming(invoking?.CallContent?.CallId ?? string.Empty, pending));

        if (invoking is not null && invoking.FunctionCallIndex == invoking.FunctionCount - 1)
        {
            invoking.Terminate = true;
        }

        _logger.LogInformation(
            "接着上一次停下的计划往下做，从第 {Ordinal} 步开始，还剩 {Count} 步",
            pending.Ordinal,
            pending.Remaining.Count);

        return _directives.Planned(pending.Remaining);
    }

    private AgentPlanPending Patched(AgentPlanPending pending, JsonElement packed)
    {
        IReadOnlyList<AgentPlanStep> patches = Steps(packed, _domains);

        if (patches.Count == 0)
        {
            return pending;
        }

        AgentPlanPending patched = pending.Patched(patches, out int applied);

        _logger.LogInformation(
            "接着做时补了 {Applied} 步的参数，另有 {Ignored} 步对不上还没做的步骤，没有用",
            applied,
            patches.Count - applied);

        return patched;
    }

    private void Dropped(AgentDispatch dispatch)
    {
        if (dispatch.Pending is not { } pending)
        {
            return;
        }

        dispatch.Pending = null;

        _logger.LogInformation("作者换了一份新计划，停在第 {Ordinal} 步的那一份作废", pending.Ordinal);
    }

    public static bool Flag(JsonElement packed, string name)
    {
        return packed.ValueKind == JsonValueKind.Object
            && packed.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }

    private static JsonElement Empty()
    {
        using JsonDocument document = JsonDocument.Parse("{}");

        return document.RootElement.Clone();
    }

    private static JsonElement BuildSchema(IAgentDomainSource domains)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            writer.WriteStartObject("steps");
            writer.WriteString("type", "array");
            writer.WriteStartObject("items");
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            writer.WriteStartObject("domain");
            writer.WriteString("type", "string");
            writer.WriteStartArray("enum");

            foreach (IAgentDomain domain in domains.All)
            {
                if (domain.Callable)
                {
                    writer.WriteStringValue(domain.Key);
                }
            }

            writer.WriteEndArray();
            writer.WriteEndObject();

            writer.WriteStartObject("arguments");
            writer.WriteString("type", "object");
            writer.WriteBoolean("additionalProperties", true);
            writer.WriteEndObject();

            writer.WriteEndObject();

            writer.WriteStartArray("required");
            writer.WriteStringValue("domain");
            writer.WriteStringValue("arguments");
            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
            writer.WriteEndObject();

            writer.WriteStartObject(ResumeArgument);
            writer.WriteString("type", "boolean");
            writer.WriteEndObject();

            writer.WriteStartObject(ReplaceArgument);
            writer.WriteString("type", "boolean");
            writer.WriteEndObject();

            writer.WriteEndObject();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        using JsonDocument parsed = JsonDocument.Parse(buffer.ToArray());

        return parsed.RootElement.Clone();
    }
}
