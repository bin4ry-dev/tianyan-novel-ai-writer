using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Text;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentHistory
{
    internal const string ThoughtKey = "ty.thoughtSeconds";

    internal const string DirectiveKey = "ty.directive";

    private const string ModeNoticePrefix = "[Mode changed:";

    private const string ModeNoticeSuffix = "mode.]";

    private readonly IAgentDirectives _directives;

    public AgentHistory(IAgentDirectives directives)
    {
        _directives = directives;
    }

    public IReadOnlyList<GenerationMessage> Project(AgentSession session)
    {
        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages) || messages is null)
        {
            return [];
        }

        List<MessageDraft> drafts = new(messages.Count);
        Dictionary<string, StepFill> awaiting = new(StringComparer.Ordinal);
        Dictionary<string, StepFill> gated = new(StringComparer.Ordinal);

        foreach (ChatMessage message in messages)
        {
            string role = Role(message.Role);

            Verdicts(message, gated);

            if (AgentFeedback.Read(message) is { } diagnostic)
            {
                drafts.Add(new MessageDraft
                {
                    Role = GenerationRoles.System,
                    Id = message.MessageId ?? string.Empty,
                    Created = message.CreatedAt ?? default,
                    Diagnostic = diagnostic
                });
                continue;
            }

            if (Injected(message))
            {
                continue;
            }

            if (role == GenerationRoles.Tool)
            {
                Filled(message, awaiting);

                continue;
            }

            MessageDraft draft = new()
            {
                Role = role,
                Body = message.Text,
                Reasoning = Reasoning(message),
                Id = message.MessageId ?? string.Empty,
                Created = message.CreatedAt ?? default
            };

            if (role == GenerationRoles.User)
            {
                draft.Body = AgentReferences.Strip(draft.Body, out IReadOnlyList<string> mentions);
                draft.Mentions = mentions;
            }
            else if (role == GenerationRoles.Assistant)
            {
                Called(message, draft.Steps, awaiting, gated);
                draft.Thought = Thought(message);

                if (ReasoningMarkup.Contains(draft.Body))
                {
                    ReasoningMarkup.Parts parts = ReasoningMarkup.Split(draft.Body);

                    draft.Body = parts.Content;

                    if (parts.Reasoning.Length > 0)
                    {
                        draft.Reasoning = draft.Reasoning.Length > 0
                            ? string.Concat(draft.Reasoning, parts.Reasoning)
                            : parts.Reasoning;
                    }
                }
            }

            if (draft.Body.Length == 0
                && draft.Reasoning.Length == 0
                && draft.Steps.Count == 0
                && draft.Mentions.Count == 0)
            {
                continue;
            }

            drafts.Add(draft);
        }

        List<GenerationMessage> history = new(drafts.Count);

        foreach (MessageDraft draft in drafts)
        {
            history.Add(new GenerationMessage(draft.Role, draft.Body)
            {
                Id = draft.Id,
                Reasoning = draft.Reasoning,
                CreatedAt = draft.Created,
                Mentions = draft.Mentions,
                Steps = Frozen(draft.Steps),
                ThoughtSeconds = draft.Thought,
                Diagnostic = draft.Diagnostic
            });
        }

        return history;
    }

    public bool Boundary(ChatMessage message)
    {
        return message.Role == ChatRole.User && !Injected(message);
    }

    public static ChatMessage Directed(string text)
    {
        return new ChatMessage(ChatRole.User, [new TextContent(text)])
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { [DirectiveKey] = true }
        };
    }

    public bool Injected(ChatMessage message)
    {
        if (message.Role != ChatRole.User)
        {
            return false;
        }

        if (message.AdditionalProperties?.ContainsKey(DirectiveKey) == true)
        {
            return true;
        }

        bool approval = false;
        bool spoken = false;

        foreach (AIContent content in message.Contents)
        {
            switch (content)
            {
                case ToolApprovalResponseContent:
                    approval = true;

                    break;

                case TextContent { Text.Length: > 0 }:
                    spoken = true;

                    break;
            }
        }

        if (approval)
        {
            return !spoken;
        }

        string text = message.Text;

        return Switched(text) || Spelled(text);
    }

    public int Mark(List<ChatMessage> messages)
    {
        int marked = 0;

        foreach (ChatMessage message in messages)
        {
            if (message.Role != ChatRole.User
                || message.AdditionalProperties?.ContainsKey(DirectiveKey) == true
                || !Spelled(message.Text))
            {
                continue;
            }

            message.AdditionalProperties ??= new AdditionalPropertiesDictionary();
            message.AdditionalProperties[DirectiveKey] = true;

            marked++;
        }

        return marked;
    }

    private bool Spelled(string text)
    {
        return (_directives.Resume is { Length: > 0 } nudge && string.Equals(text, nudge, StringComparison.Ordinal))
            || (_directives.Recap is { Length: > 0 } recap && string.Equals(text, recap, StringComparison.Ordinal));
    }

    public static bool Switched(string text)
    {
        string trimmed = text.Trim();

        return trimmed.StartsWith(ModeNoticePrefix, StringComparison.Ordinal)
            && trimmed.EndsWith(ModeNoticeSuffix, StringComparison.Ordinal);
    }

    private static void Called(
        ChatMessage message,
        List<StepFill> steps,
        Dictionary<string, StepFill> awaiting,
        Dictionary<string, StepFill> gated)
    {
        foreach (AIContent content in message.Contents)
        {
            switch (content)
            {
                case FunctionCallContent call when call.CallId is { Length: > 0 } settled && gated.ContainsKey(settled):

                    break;

                case FunctionCallContent call:
                    Record(call, steps, awaiting);

                    break;

                case ToolApprovalRequestContent request when request.ToolCall is FunctionCallContent approved:
                    StepFill step = Make(approved);

                    steps.Add(step);
                    Await(awaiting, approved.CallId, step);

                    if (approved.CallId is { Length: > 0 } asked)
                    {
                        gated[asked] = step;
                    }

                    break;

                case WebSearchToolCallContent searching:
                    StepFill native = new()
                    {
                        Kind = GenerationStepKind.Search,
                        Keywords = AgentContents.Keywords(searching)
                    };

                    steps.Add(native);
                    Await(awaiting, searching.CallId, native);

                    break;
            }
        }
    }

    private static void Verdicts(ChatMessage message, Dictionary<string, StepFill> gated)
    {
        foreach (AIContent content in message.Contents)
        {
            if (content is ToolApprovalResponseContent response
                && response.ToolCall.CallId is { Length: > 0 } settled
                && gated.TryGetValue(settled, out StepFill? step))
            {
                step.Verdict = response.Approved;
            }
        }
    }

    private static StepFill Make(FunctionCallContent call)
    {
        return call.Name == WebTools.Search
            ? new StepFill { Kind = GenerationStepKind.Search, Keywords = AgentContents.Query(call) }
            : new StepFill
            {
                Kind = GenerationStepKind.Tool,
                Name = call.Name,
                Arguments = AgentUpdates.Spelled(call)
            };
    }

    private static void Record(
        FunctionCallContent call,
        List<StepFill> steps,
        Dictionary<string, StepFill> awaiting)
    {
        StepFill step = Make(call);

        steps.Add(step);
        Await(awaiting, call.CallId, step);
    }

    private static void Filled(ChatMessage message, Dictionary<string, StepFill> awaiting)
    {
        foreach (AIContent content in message.Contents)
        {
            switch (content)
            {
                case FunctionResultContent result when awaiting.TryGetValue(result.CallId, out StepFill? draft):
                    draft.Body = draft.Kind == GenerationStepKind.Search
                        ? string.Join(Environment.NewLine, AgentContents.Lines(result))
                        : AgentContents.Returned(result);
                    draft.Entries = Entries(result.Result);

                    awaiting.Remove(result.CallId);

                    break;

                case WebSearchToolResultContent found when awaiting.TryGetValue(found.CallId, out StepFill? draft):
                    draft.Body = string.Join(Environment.NewLine, AgentContents.Outputs(found));

                    awaiting.Remove(found.CallId);

                    break;
            }
        }
    }

    private static void Await(Dictionary<string, StepFill> awaiting, string? callId, StepFill step)
    {
        if (callId is { Length: > 0 })
        {
            awaiting[callId] = step;
        }
    }

    private static IReadOnlyList<GenerationStep> Frozen(List<StepFill> steps)
    {
        if (steps.Count == 0)
        {
            return [];
        }

        List<GenerationStep> frozen = new(steps.Count);

        foreach (StepFill step in steps)
        {
            if (step.Verdict == false)
            {
                continue;
            }

            frozen.Add(new GenerationStep(step.Kind, step.Name, step.Body)
            {
                Keywords = step.Keywords,
                Entries = step.Entries,
                Arguments = step.Arguments
            });
        }

        return frozen;
    }

    private static IReadOnlyList<AgentEntryRef> Entries(object? result)
    {
        switch (result)
        {
            case IEnumerable<AgentEntryRef> typed:
                return [.. typed];

            case JsonElement { ValueKind: JsonValueKind.Array } array:
                List<AgentEntryRef> refs = [];

                foreach (JsonElement item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    string entryId = Field(item, "EntryId");
                    string domainKey = Field(item, "DomainKey");

                    if (entryId.Length > 0 && domainKey.Length > 0)
                    {
                        refs.Add(new AgentEntryRef(domainKey, entryId, Field(item, "Title")));
                    }
                }

                return refs;

            default:
                return [];
        }
    }

    private static string Field(JsonElement item, string name)
    {
        foreach (JsonProperty property in item.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

    private static int Thought(ChatMessage message)
    {
        if (message.AdditionalProperties?.TryGetValue(ThoughtKey, out object? value) != true)
        {
            return 0;
        }

        return value switch
        {
            int seconds => seconds,
            long seconds => (int)seconds,
            JsonElement element when element.TryGetInt32(out int seconds) => seconds,
            _ => 0
        };
    }

    private static string Reasoning(ChatMessage message)
    {
        StringBuilder? builder = null;

        foreach (AIContent content in message.Contents)
        {
            if (content is TextReasoningContent thinking && thinking.Text.Length > 0)
            {
                builder ??= new StringBuilder();

                builder.Append(thinking.Text);
            }
        }

        return builder?.ToString() ?? string.Empty;
    }

    private static string Role(ChatRole role)
    {
        if (role == ChatRole.User)
        {
            return GenerationRoles.User;
        }

        if (role == ChatRole.System)
        {
            return GenerationRoles.System;
        }

        return role == ChatRole.Tool ? GenerationRoles.Tool : GenerationRoles.Assistant;
    }

    private sealed class MessageDraft
    {
        public GenerationDiagnostic? Diagnostic;

        public string Role = string.Empty;

        public string Body = string.Empty;

        public string Reasoning = string.Empty;

        public string Id = string.Empty;

        public DateTimeOffset Created;

        public int Thought;

        public IReadOnlyList<string> Mentions = [];

        public List<StepFill> Steps { get; } = [];
    }

    private sealed class StepFill
    {
        public GenerationStepKind Kind;

        public string Name = string.Empty;

        public IReadOnlyList<string> Keywords = [];

        public string Body = string.Empty;

        public string Arguments = string.Empty;

        public IReadOnlyList<AgentEntryRef> Entries = [];

        public bool? Verdict;
    }
}
