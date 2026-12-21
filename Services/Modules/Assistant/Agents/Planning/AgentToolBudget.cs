using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentToolBudget
{
    public const int CallThreshold = 16;

    public const int RepeatThreshold = 3;

    private readonly object _gate = new();

    private readonly Dictionary<string, int> _repeats = new(StringComparer.Ordinal);

    private readonly HashSet<string> _handled = new(StringComparer.Ordinal);

    public bool Handled(string callId)
    {
        lock (_gate)
        {
            return _handled.Contains(callId);
        }
    }

    private int _calls;

    private int _iteration;

    private IList<ChatMessage>? _batch;

    public GenerationDiagnostic? Stopped { get; private set; }

    public void Begin()
    {
        lock (_gate)
        {
            _calls = 0;
            _repeats.Clear();
            _handled.Clear();
            Stopped = null;
            _batch = null;
            _iteration = 0;
        }
    }

    public GenerationDiagnostic? Admit(string name, AIFunctionArguments arguments)
    {
        lock (_gate)
        {
            FunctionInvocationContext? context = FunctionInvokingChatClient.CurrentContext;

            if (context?.CallContent?.CallId is { Length: > 0 } callId)
            {
                _handled.Add(callId);
            }

            if (Stopped is not null)
            {
                if (context is not null
                    && (!ReferenceEquals(context.Messages, _batch) || context.Iteration != _iteration))
                {
                    context.Terminate = true;
                }

                return Stopped;
            }

            string signature = string.Concat(name, "\u0001", Canonical(AgentTools.Pack(arguments)));
            int same = _repeats[signature] = _repeats.GetValueOrDefault(signature) + 1;
            _calls++;

            if (same < RepeatThreshold && _calls < CallThreshold)
            {
                return null;
            }

            Stopped = new GenerationDiagnostic(same >= RepeatThreshold
                ? GenerationCause.RepeatedToolCall
                : GenerationCause.ToolCallLimit)
            {
                Count = same >= RepeatThreshold ? same : _calls,
                Limit = same >= RepeatThreshold ? RepeatThreshold : CallThreshold,
                Tool = name
            };

            _batch = context?.Messages;
            _iteration = context?.Iteration ?? 0;

            if (context?.Options is { } options)
            {
                options.ToolMode = ChatToolMode.None;
            }

            return Stopped;
        }
    }

    private static string Canonical(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject()
                .OrderBy(property => property.Name, StringComparer.Ordinal)
                .Select(property => JsonSerializer.Serialize(property.Name)
                    + ":" + Canonical(property.Value))) + "}",
            JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
            _ => value.GetRawText()
        };
    }
}

internal sealed class AgentGuardedFunction : DelegatingAIFunction
{
    private readonly DomainSink _sink;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    public AgentGuardedFunction(AIFunction inner, DomainSink sink, IAgentDirectives directives, ILogger logger)
        : base(inner)
    {
        _sink = sink;
        _directives = directives;
        _logger = logger;
    }

    protected override async ValueTask<object?> InvokeCoreAsync(
        AIFunctionArguments arguments,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (_sink.Budget.Admit(Name, arguments) is { } blocked)
        {
            _sink.Diagnose(blocked);

            return _directives.Feedback(blocked);
        }

        try
        {
            object? result = await base.InvokeCoreAsync(arguments, cancellationToken);

            if (result is GenerationDiagnostic diagnostic)
            {
                _sink.Diagnose(diagnostic);

                return _directives.Feedback(diagnostic);
            }

            return result;
        }
        catch (Exception failure) when (!cancellationToken.IsCancellationRequested && failure is not OutOfMemoryException)
        {
            GenerationDiagnostic diagnostic = GenerationDiagnostics.FromException(failure);
            diagnostic = diagnostic with
            {
                Cause = diagnostic.Cause == GenerationCause.Unknown ? GenerationCause.ToolFailed : diagnostic.Cause,
                Tool = Name
            };
            _sink.Diagnose(diagnostic);
            _logger.LogWarning("工具 {Tool} 执行失败，类型 {Type}，原因 {Cause}",
                Name, failure.GetType().Name, diagnostic.Cause);

            return _directives.Feedback(diagnostic);
        }
    }
}
