using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Services.Modules.Assistant.Agents;

public sealed record AgentDomainRun(JsonElement Generated, long InputTokens, long OutputTokens, int Budget)
{
    public long Tokens => InputTokens + OutputTokens;

    public AgentOutputShape Shape { get; init; } = AgentOutputShape.Parsed;
}

public sealed record DomainBeat(string DomainKey, string CallId, string Delta)
{
    public TimeSpan Waited { get; init; }

    public DomainLanding? Landed { get; init; }

    public GenerationDiagnostic? Diagnostic { get; init; }
}

public sealed class DomainLanding
{
    private AgentDomainCall? _call;

    public DomainLanding(AgentDomainCall call)
    {
        _call = call;
    }

    public AgentDomainCall? Take()
    {
        return Interlocked.Exchange(ref _call, null);
    }
}

public interface IDomainHost
{
    ValueTask<AgentDomainRun?> RunAsync(
        IAgentDomain domain,
        AgentDomainCall call,
        AgentInjection injection,
        CancellationToken token,
        Action<DomainBeat>? beating = null);

    ValueTask ForgetAsync(IAgentDomain domain, AgentDomainCall call, int rounds, CancellationToken token);

    ValueTask DiscardAsync(IAgentDomain domain, AgentDomainCall call, int rounds, CancellationToken token);
}

public static class AgentNotices
{
    public const string Argument = "notice";

    public static string Read(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object ? JsonValues.Word(arguments, Argument) : string.Empty;
    }
}

public static class AgentFinals
{
    public const string Argument = "final";

    public static bool Read(AIFunctionArguments arguments)
    {
        if (!arguments.TryGetValue(Argument, out object? value) || value is null)
        {
            return false;
        }

        return value switch
        {
            bool flag => flag,
            JsonElement element => element.ValueKind == JsonValueKind.True,
            string text => bool.TryParse(text, out bool parsed) && parsed,
            _ => false
        };
    }

    public static JsonElement Strip(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(Argument, out _))
        {
            return arguments;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();

            foreach (JsonProperty property in arguments.EnumerateObject())
            {
                if (string.Equals(property.Name, Argument, StringComparison.Ordinal))
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);
                property.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}

public sealed record DomainIssue(string DomainKey, AgentIssue Detail);

public static class AgentRetries
{
    public const string Argument = "retry";

    public static string Read(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object ? JsonValues.Word(arguments, Argument) : string.Empty;
    }

    public static JsonElement Pack(string prompt)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(Argument, prompt);
            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}

public sealed class DomainSink
{
    private readonly ConcurrentDictionary<GenerationDiagnostic, byte> _diagnosed = new();

    private readonly ConcurrentQueue<GenerationDiagnostic> _diagnostics = new();

    private readonly ConcurrentQueue<GenerationDiagnostic> _notices = new();

    public AgentToolBudget Budget { get; } = new();

    public IReadOnlyList<GenerationDiagnostic> Notices => [.. _notices];

    public void Begin()
    {
        Budget.Begin();
        _diagnosed.Clear();
        _diagnostics.Clear();
        _notices.Clear();
    }

    public bool Diagnose(GenerationDiagnostic diagnostic)
    {
        if (!_diagnosed.TryAdd(diagnostic, 0))
        {
            return false;
        }

        _notices.Enqueue(diagnostic);
        _diagnostics.Enqueue(diagnostic);

        return true;
    }

    public IEnumerable<GenerationDiagnostic> Diagnostics()
    {
        while (_diagnostics.TryDequeue(out GenerationDiagnostic? diagnostic))
        {
            yield return diagnostic;
        }
    }

    private readonly ConcurrentQueue<DomainLanding> _written = new();

    private readonly ConcurrentQueue<DomainIssue> _reviewed = new();

    public event Action<DomainBeat>? Beating;

    public void Beat(DomainBeat beat)
    {
        if (beat.Diagnostic is { } diagnostic)
        {
            Diagnose(diagnostic);
        }

        Beating?.Invoke(beat);
    }

    public void Add(AgentDomainCall call)
    {
        _written.Enqueue(new DomainLanding(call));
    }

    public void Land(AgentDomainCall call, string domainKey, string callId)
    {
        DomainLanding landing = new(call);

        _written.Enqueue(landing);

        Beating?.Invoke(new DomainBeat(domainKey, callId, string.Empty) { Landed = landing });
    }

    public void Report(string domainKey, IReadOnlyList<AgentIssue> issues)
    {
        foreach (AgentIssue issue in issues)
        {
            _reviewed.Enqueue(new DomainIssue(domainKey, issue));
        }
    }

    public IReadOnlyList<AgentDomainCall> Drain()
    {
        if (_written.IsEmpty)
        {
            return [];
        }

        List<AgentDomainCall> taken = [];

        while (_written.TryDequeue(out DomainLanding? landing))
        {
            if (landing.Take() is { } call)
            {
                taken.Add(call);
            }
        }

        return taken;
    }

    public IReadOnlyList<DomainIssue> Reported()
    {
        if (_reviewed.IsEmpty)
        {
            return [];
        }

        List<DomainIssue> taken = [];

        while (_reviewed.TryDequeue(out DomainIssue? issue))
        {
            taken.Add(issue);
        }

        return taken;
    }
}

public sealed class AgentDomains : IAgentDomainSource
{
    private readonly Dictionary<string, IAgentDomain> _byKey;

    public AgentDomains(IEnumerable<IAgentDomain> domains, ILogger<AgentDomains> logger)
    {
        All = [.. domains];
        _byKey = All.ToDictionary(domain => domain.Key, StringComparer.Ordinal);
        Faults = [.. Verify(All, _byKey)];

        if (Faults.Count > 0)
        {
            logger.LogWarning("域依赖图有问题，这些域拿不到上游：{Faults}", string.Join("，", Faults));
        }
    }

    public IReadOnlyList<IAgentDomain> All { get; }

    public IReadOnlyList<string> Faults { get; }

    public IAgentDomain? Find(string? key)
    {
        return key is not null && _byKey.TryGetValue(key, out IAgentDomain? domain) ? domain : null;
    }

    private static IEnumerable<string> Verify(
        IReadOnlyList<IAgentDomain> domains,
        Dictionary<string, IAgentDomain> byKey)
    {
        foreach (IAgentDomain domain in domains)
        {
            foreach (string required in domain.Requires)
            {
                if (!byKey.ContainsKey(required))
                {
                    yield return string.Concat(domain.Key, "->", required);
                }
            }

            if (Cycles(domain.Key, byKey, []))
            {
                yield return domain.Key;
            }
        }
    }

    private static bool Cycles(
        string key,
        Dictionary<string, IAgentDomain> byKey,
        HashSet<string> walking)
    {
        if (!walking.Add(key))
        {
            return true;
        }

        if (byKey.TryGetValue(key, out IAgentDomain? domain))
        {
            foreach (string required in domain.Requires)
            {
                if (Cycles(required, byKey, walking))
                {
                    return true;
                }
            }
        }

        walking.Remove(key);

        return false;
    }
}

public sealed class AgentTools
{
    public const string DomainArgument = "domainKey";

    public const string ScopeArgument = "scopeId";

    public const string EntryArgument = "entryId";

    public const string CategoryArgument = "category";

    public const string OffsetArgument = "offset";

    public const string QueryArgument = "query";

    public const string LimitArgument = "limit";

    public const int ListPageSize = 50;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly IAgentBrief _brief;

    private readonly IReadOnlyList<IAgentTool> _tools;

    private readonly HashSet<string> _readOnlyTools;

    private readonly ILogger<AgentTools> _logger;

    public AgentTools(
        IAgentDomainSource domains,
        IEnumerable<IAgentTool> tools,
        IAgentDirectives directives,
        IAgentBrief brief,
        ILogger<AgentTools> logger)
    {
        _domains = domains;
        _directives = directives;
        _brief = brief;
        _tools = [.. tools];
        _readOnlyTools = new HashSet<string>(
            _tools.Where(tool => tool.IsReadOnly).Select(tool => tool.Name),
            StringComparer.Ordinal);
        _logger = logger;
    }

    public IList<AITool> Main(string workId, IDomainHost host, DomainSink sink, AgentDispatch? dispatch = null)
    {
        List<AITool> tools = [];

        AIFunction Guard(AIFunction function) => new AgentGuardedFunction(function, sink, _directives, _logger);

        foreach (IAgentDomain domain in _domains.All.Where(domain => domain.Callable))
        {
            tools.Add(new ApprovalRequiredAIFunction(Guard(
                new DomainFunction(domain, workId, host, sink, _domains, _directives, _logger, dispatch))));
        }

        tools.AddRange(Readers(workId).OfType<AIFunction>().Select(Guard));

        tools.Add(new ApprovalRequiredAIFunction(Guard(
            new ComposeFunction(workId, host, sink, _domains, _directives, _logger, dispatch))));

        foreach (IAgentTool tool in _tools)
        {
            AIFunction function = Guard(new AgentToolFunction(tool, workId, dispatch));

            tools.Add(tool.AsksApproval ? new ApprovalRequiredAIFunction(function) : function);
        }

        return tools;
    }

    public IList<AITool> Readers(string workId)
    {
        List<AITool> readers =
        [
            new ReaderFunction(_domains, _directives, workId, GenerationTools.List, false),
            new ReaderFunction(_domains, _directives, workId, GenerationTools.Read, true),
            new BriefFunction(_brief, _directives, workId)
        ];

        if (_domains.All.Any(domain => domain.Searchable))
        {
            readers.Add(new SearchFunction(_domains, _directives, workId));
        }

        return readers;
    }

    public AITool Submit(JsonElement schema, DomainSubmission submission)
    {
        return new SubmitFunction(
            schema,
            _directives.Tool(GenerationTools.Submit),
            _directives.Submitted,
            submission);
    }

    public static bool IsReadOnly(string? name)
    {
        return name == GenerationTools.List
            || name == GenerationTools.Read
            || name == GenerationTools.Search
            || name == GenerationTools.Brief;
    }

    public bool ReadOnly(string? name)
    {
        return IsReadOnly(name) || (name is not null && _readOnlyTools.Contains(name));
    }

    public static JsonElement Pack(AIFunctionArguments arguments)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();

            foreach (KeyValuePair<string, object?> pair in arguments)
            {
                writer.WritePropertyName(pair.Key);

                WriteValue(writer, pair.Value);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return AgentJson.Clean(document.RootElement.Clone());
    }

    public static string? Text(AIFunctionArguments arguments, string key)
    {
        if (!arguments.TryGetValue(key, out object? value) || value is null)
        {
            return null;
        }

        string? text = value is JsonElement element
            ? element.ValueKind == JsonValueKind.String ? element.GetString() : null
            : value.ToString();

        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static JsonElement Schema(IReadOnlyList<string> keys, bool withScope, bool withEntry, bool paged = false)
    {
        return AgentToolSchema.Build(schema =>
        {
            schema.Choice(DomainArgument, keys);

            if (withScope)
            {
                schema.Text(ScopeArgument, required: false);
            }

            if (withEntry)
            {
                schema.Text(EntryArgument);
            }

            if (paged)
            {
                schema.Text(CategoryArgument, required: false);
                schema.Text(OffsetArgument, required: false);
            }
        }).Json;
    }

    public static JsonElement SearchSchema(IReadOnlyList<string> keys)
    {
        return AgentToolSchema.Build(schema =>
        {
            schema.Choice(DomainArgument, keys);
            schema.Text(QueryArgument);
            schema.Text(LimitArgument, required: false);
        }).Json;
    }

    public static JsonElement BriefSchema()
    {
        return AgentToolSchema.Build(schema => schema.Text(LimitArgument, required: false)).Json;
    }

    private static void WriteValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonElement element:
                element.WriteTo(writer);
                break;
            case JsonDocument document:
                document.WriteTo(writer);
                break;
            case string text:
                writer.WriteStringValue(text);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case double number:
                writer.WriteNumberValue(number);
                break;
            case decimal number:
                writer.WriteNumberValue(number);
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }
}

public sealed class AgentToolFunction : AIFunction
{
    private readonly IAgentTool _tool;

    private readonly string _workId;

    private readonly AgentDispatch? _dispatch;

    private readonly JsonElement _schema;

    public AgentToolFunction(IAgentTool tool, string workId, AgentDispatch? dispatch = null)
    {
        _tool = tool;
        _workId = workId;
        _dispatch = dispatch;
        _schema = tool.JsonSchema;
    }

    public override string Name => _tool.Name;

    public override string Description => _tool.Description;

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        object? result = await _tool.InvokeAsync(
            new AgentToolCall(_workId, AgentTools.Pack(arguments)),
            cancellationToken);

        if (result is not AgentToolReply reply)
        {
            return result;
        }

        if (_dispatch is not null && AgentContext.Asked(reply.ModeKey))
        {
            await _dispatch.SetModeAsync(reply.ModeKey, cancellationToken);
        }

        return reply.Text;
    }
}

public sealed class ReaderFunction : AIFunction
{
    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly string _workId;

    private readonly string _name;

    private readonly bool _withEntry;

    private readonly JsonElement _schema;

    public ReaderFunction(
        IAgentDomainSource domains,
        IAgentDirectives directives,
        string workId,
        string name,
        bool withEntry)
    {
        _domains = domains;
        _directives = directives;
        _workId = workId;
        _name = name;
        _withEntry = withEntry;
        _schema = AgentTools.Schema(
            [.. domains.All.Where(domain => domain.Callable).Select(domain => domain.Key)],
            !withEntry,
            withEntry,
            paged: !withEntry);
    }

    public override string Name => _name;

    public override string Description => _directives.Tool(_name);

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        IAgentDomain? domain = _domains.Find(AgentTools.Text(arguments, AgentTools.DomainArgument));

        if (domain is null)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name };
        }

        if (!_withEntry)
        {
            IReadOnlyList<AgentEntryRef> listed = await domain.ListAsync(
                _workId,
                AgentTools.Text(arguments, AgentTools.ScopeArgument),
                cancellationToken);

            IEnumerable<AgentEntryRef> rows = AgentTools.Text(arguments, AgentTools.CategoryArgument) is { } category
                ? listed.Where(entry => string.Equals(entry.Category, category, StringComparison.OrdinalIgnoreCase))
                : listed;

            int offset = int.TryParse(AgentTools.Text(arguments, AgentTools.OffsetArgument), out int parsed) && parsed > 0
                ? parsed
                : 0;

            return rows.Skip(offset).Take(AgentTools.ListPageSize).ToArray();
        }

        if (AgentTools.Text(arguments, AgentTools.EntryArgument) is not { } entryId)
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name };
        }

        JsonElement? result = await domain.ReadAsync(_workId, entryId, cancellationToken);
        return result is { } found ? found : new GenerationDiagnostic(GenerationCause.EntryUnavailable) { Tool = Name };
    }
}

public sealed class SearchFunction : AIFunction
{
    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly string _workId;

    private readonly JsonElement _schema;

    public SearchFunction(IAgentDomainSource domains, IAgentDirectives directives, string workId)
    {
        _domains = domains;
        _directives = directives;
        _workId = workId;
        _schema = AgentTools.SearchSchema(
            [.. domains.All.Where(domain => domain.Searchable).Select(domain => domain.Key)]);
    }

    public override string Name => GenerationTools.Search;

    public override string Description => _directives.Tool(GenerationTools.Search);

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        IAgentDomain? domain = _domains.Find(AgentTools.Text(arguments, AgentTools.DomainArgument));

        if (domain is null
            || !domain.Searchable
            || AgentTools.Text(arguments, AgentTools.QueryArgument) is not { } query
            || string.IsNullOrWhiteSpace(query))
        {
            return new GenerationDiagnostic(GenerationCause.InvalidArguments) { Tool = Name };
        }

        int limit = int.TryParse(AgentTools.Text(arguments, AgentTools.LimitArgument), out int parsed) && parsed > 0
            ? Math.Min(parsed, AgentTools.ListPageSize)
            : AgentTools.ListPageSize;

        AgentSearchResult result = await domain.SearchDetailedAsync(_workId, query, limit, cancellationToken);
        return result.Diagnostic is { } diagnostic ? diagnostic : result.Entries.ToArray();
    }
}

public sealed class BriefFunction : AIFunction
{
    private readonly IAgentBrief _brief;

    private readonly IAgentDirectives _directives;

    private readonly string _workId;

    private readonly JsonElement _schema;

    public BriefFunction(IAgentBrief brief, IAgentDirectives directives, string workId)
    {
        _brief = brief;
        _directives = directives;
        _workId = workId;
        _schema = AgentTools.BriefSchema();
    }

    public override string Name => GenerationTools.Brief;

    public override string Description => _directives.Tool(GenerationTools.Brief);

    public override JsonElement JsonSchema => _schema;

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        int limit = int.TryParse(AgentTools.Text(arguments, AgentTools.LimitArgument), out int parsed) && parsed > 0
            ? Math.Min(parsed, AgentTools.ListPageSize)
            : 0;

        return (await _brief.RecentAsync(_workId, limit, cancellationToken)).ToArray();
    }
}
