using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class UsageTally
{
    public long Input { get; private set; }

    public long Output { get; private set; }

    public string Reason { get; set; } = string.Empty;

    public void Add(UsageDetails details)
    {
        Add(details.InputTokenCount ?? 0, details.OutputTokenCount ?? 0);
    }

    public void Add(long input, long output)
    {
        Input = Math.Max(Input, input);
        Output += output;
    }
}

internal sealed class AgentUpdates
{
    private readonly IReadOnlyDictionary<string, IAgentTool> _tools;

    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    public AgentUpdates(
        IReadOnlyDictionary<string, IAgentTool> tools,
        IAgentDomainSource domains,
        IAgentDirectives directives)
    {
        _tools = tools;
        _domains = domains;
        _directives = directives;
    }

    public static IEnumerable<GenerationUpdate> Beat(DomainBeat beat)
    {
        if (beat.Landed?.Take() is { } landed)
        {
            yield return Carded(landed);

            yield break;
        }

        if (beat.Delta.Length == 0)
        {
            yield break;
        }

        yield return new GenerationUpdate.Working(beat.DomainKey, beat.CallId, beat.Delta);
    }

    private static GenerationUpdate.Domain Carded(AgentDomainCall written)
    {
        return new GenerationUpdate.Domain(written.DomainKey, written.Entries)
        {
            Tokens = written.Tokens
        };
    }

    public static IEnumerable<GenerationUpdate> Drained(DomainSink sink)
    {
        foreach (GenerationDiagnostic diagnostic in sink.Diagnostics())
        {
            yield return new GenerationUpdate.Diagnostic(diagnostic);
        }

        foreach (AgentDomainCall written in sink.Drain())
        {
            yield return Carded(written);
        }

        foreach (DomainIssue reported in sink.Reported())
        {
            yield return new GenerationUpdate.Issue(reported.DomainKey, reported.Detail);
        }
    }

    public IEnumerable<GenerationUpdate> Map(
        AgentHandle handle,
        string workId,
        AgentResponseUpdate update,
        UsageTally tally)
    {
        if (update.FinishReason is not null)
        {
            tally.Reason = update.FinishReason.Value.Value;
        }

        foreach (AIContent content in update.Contents)
        {
            switch (content)
            {
                case TextReasoningContent thinking when thinking.Text.Length > 0:
                    yield return new GenerationUpdate.Reasoning(thinking.Text)
                    {
                        MessageId = update.MessageId ?? string.Empty
                    };

                    break;

                case TextContent body when body.Text.Length > 0:
                    yield return new GenerationUpdate.Text(body.Text)
                    {
                        MessageId = update.MessageId ?? string.Empty
                    };

                    break;

                case ToolApprovalRequestContent pending:
                    handle.Pending[pending.ToolCall.CallId] = pending;

                    yield return new GenerationUpdate.Approval(
                        pending.ToolCall.CallId,
                        Named(pending.ToolCall),
                        Intended(workId, pending.ToolCall, handle.Dispatch));

                    break;

                case FunctionCallContent call when call.Name == WebTools.Search:
                    IReadOnlyList<string> terms = AgentContents.Query(call);

                    handle.Searches[call.CallId] = terms;

                    yield return new GenerationUpdate.Search(terms, []);

                    break;

                case FunctionCallContent call:
                    JsonElement packed = Pack(call.Arguments);

                    yield return new GenerationUpdate.Tool(call.CallId, call.Name, Narrate(workId, call, packed, handle.Dispatch))
                    {
                        Arguments = Spelled(call, packed)
                    };

                    break;

                case FunctionResultContent result
                    when handle.Searches.TryRemove(result.CallId, out IReadOnlyList<string>? searched):
                    yield return new GenerationUpdate.Search(searched, AgentContents.Lines(result));

                    break;

                case FunctionResultContent result:
                    yield return new GenerationUpdate.Tool(result.CallId, string.Empty, AgentContents.Returned(result));

                    break;

                case WebSearchToolCallContent searching:
                    IReadOnlyList<string> asked = AgentContents.Keywords(searching);

                    handle.Searches[searching.CallId] = asked;

                    yield return new GenerationUpdate.Search(asked, []);

                    break;

                case WebSearchToolResultContent found:
                    yield return new GenerationUpdate.Search(
                        handle.Searches.TryRemove(found.CallId, out IReadOnlyList<string>? issued)
                            ? issued
                            : [],
                        AgentContents.Outputs(found));

                    break;

                case UsageContent usage:
                    tally.Add(usage.Details);

                    break;
            }
        }
    }

    public static bool Reasoned(AgentResponseUpdate update)
    {
        foreach (AIContent content in update.Contents)
        {
            if (content is TextReasoningContent reasoning && !string.IsNullOrWhiteSpace(reasoning.Text))
            {
                return true;
            }
        }

        return false;
    }

    public static bool Acted(AgentResponseUpdate update)
    {
        foreach (AIContent content in update.Contents)
        {
            if (content is FunctionCallContent or WebSearchToolCallContent or TextContent { Text.Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    public static bool Settled(AgentResponseUpdate update)
    {
        foreach (AIContent content in update.Contents)
        {
            if (content is FunctionResultContent or WebSearchToolResultContent)
            {
                return true;
            }
        }

        return false;
    }

    public static string Named(ToolCallContent call)
    {
        return call is FunctionCallContent function ? function.Name : call.CallId;
    }

    public static string Arguments(ToolCallContent call)
    {
        if (call is not FunctionCallContent function || function.Arguments is null)
        {
            return string.Empty;
        }

        return string.Join(", ", function.Arguments.Keys);
    }

    public static string Spelled(FunctionCallContent call)
    {
        if (call.Arguments is not { Count: > 0 })
        {
            return string.Empty;
        }

        return JsonText.Readable(Pack(call.Arguments));
    }

    private static string Spelled(FunctionCallContent call, JsonElement packed)
    {
        return call.Arguments is not { Count: > 0 } ? string.Empty : JsonText.Readable(packed);
    }

    public string Narrate(string workId, FunctionCallContent call, AgentDispatch? dispatch = null)
    {
        return Narrate(workId, call, Pack(call.Arguments), dispatch);
    }

    private string Narrate(string workId, FunctionCallContent call, JsonElement packed, AgentDispatch? dispatch)
    {
        if (call.Name == ComposeFunction.ToolName && Planned(workId, packed, dispatch) is { Length: > 0 } planned)
        {
            return planned;
        }

        if (_domains.Find(call.Name)?.Preview(workId, packed) is { Length: > 0 } told)
        {
            return told;
        }

        if (_tools.TryGetValue(call.Name, out IAgentTool? tool)
            && tool.Preview(packed) is { Length: > 0 } spoken)
        {
            return spoken;
        }

        return Arguments(call);
    }

    private string Planned(string workId, JsonElement packed, AgentDispatch? dispatch)
    {
        if (ComposeFunction.Flag(packed, ComposeFunction.ResumeArgument)
            && dispatch?.Pending is { } pending)
        {
            IReadOnlyList<AgentPlanStep> patches = ComposeFunction.Steps(packed, _domains);
            AgentPlanPending changed = patches.Count == 0 ? pending : pending.Patched(patches, out _);
            return _directives.Planned(changed.Fitted(_domains, workId).Remaining);
        }

        IReadOnlyList<AgentPlanStep> steps = ComposeFunction.Fitted(
            ComposeFunction.Steps(packed, _domains),
            _domains,
            workId);

        string? notice = steps.Select(step => AgentNotices.Read(step.Arguments)).FirstOrDefault(value => value.Length > 0);
        return notice ?? (steps.Count == 0 ? string.Empty : _directives.Planned(steps));
    }

    public static string Signature(FunctionCallContent call)
    {
        if (call.Arguments is null || call.Arguments.Count == 0)
        {
            return call.Name;
        }

        return string.Concat(
            call.Name,
            "\u0001",
            string.Join(
                "\u0001",
                call.Arguments
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Select(pair => string.Concat(pair.Key, "=", pair.Value))));
    }

    public string Intended(string workId, ToolCallContent call, AgentDispatch? dispatch = null)
    {
        if (call is not FunctionCallContent function)
        {
            return string.Empty;
        }

        JsonElement packed = Pack(function.Arguments);

        if (function.Name == ComposeFunction.ToolName && Planned(workId, packed, dispatch) is { Length: > 0 } planned)
        {
            return planned;
        }

        if (_domains.Find(function.Name)?.Preview(workId, packed) is { Length: > 0 } spoken)
        {
            return spoken;
        }

        if (_tools.TryGetValue(function.Name, out IAgentTool? tool)
            && tool.Preview(packed) is { Length: > 0 } told)
        {
            return told;
        }

        return Arguments(call);
    }

    public static JsonElement Pack(IDictionary<string, object?>? arguments)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();

            if (arguments is not null)
            {
                foreach ((string key, object? value) in arguments)
                {
                    writer.WritePropertyName(key);

                    Written(writer, value);
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return AgentJson.Clean(document.RootElement.Clone());
    }

    private static void Written(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();

                break;

            case JsonElement element:
                element.WriteTo(writer);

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

            default:
                writer.WriteStringValue(value.ToString());

                break;
        }
    }
}
