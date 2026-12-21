using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentRebuild
{
    private const string CallPrefix = "rebuilt-";

    private readonly AgentInbound _inbound;

    public AgentRebuild(AgentInbound inbound)
    {
        _inbound = inbound;
    }

    public IReadOnlyList<ChatMessage> Composed(IReadOnlyList<GenerationMessage> messages)
    {
        List<ChatMessage> rebuilt = [];
        int call = 0;

        foreach (GenerationMessage message in messages)
        {
            if (message.Diagnostic is { } diagnostic)
            {
                rebuilt.Add(Stamped(_inbound.Diagnosed(diagnostic), message));
                continue;
            }

            switch (message.Role)
            {
                case GenerationRoles.User:
                    Spoken(rebuilt, message);

                    break;

                case GenerationRoles.Assistant:
                    Answered(rebuilt, message, ref call);

                    break;
            }
        }

        return rebuilt;
    }

    private void Spoken(List<ChatMessage> rebuilt, GenerationMessage message)
    {
        string body = _inbound.Spelled(message.References, message.Body, message.Attachments);

        if (body.Length == 0)
        {
            return;
        }

        rebuilt.Add(Stamped(new ChatMessage(ChatRole.User, body), message));
    }

    private static void Answered(List<ChatMessage> rebuilt, GenerationMessage message, ref int call)
    {
        List<AIContent> contents = [];
        List<AIContent> results = [];

        foreach (GenerationStep step in message.Steps)
        {
            if (step.Kind != GenerationStepKind.Tool || step.Name.Length == 0)
            {
                continue;
            }

            string callId = string.Concat(CallPrefix, ++call);

            contents.Add(new FunctionCallContent(callId, step.Name, Unpacked(step.Arguments)));
            results.Add(new FunctionResultContent(callId, step.Body));
        }

        if (message.Body.Length > 0)
        {
            contents.Add(new TextContent(message.Body));
        }

        if (contents.Count == 0)
        {
            return;
        }

        if (message.Reasoning.Length > 0)
        {
            contents.Insert(0, new TextReasoningContent(message.Reasoning));
        }

        rebuilt.Add(Stamped(new ChatMessage(ChatRole.Assistant, contents), message));

        if (results.Count > 0)
        {
            rebuilt.Add(new ChatMessage(ChatRole.Tool, results));
        }
    }

    private static ChatMessage Stamped(ChatMessage rebuilt, GenerationMessage message)
    {
        if (message.Id.Length > 0)
        {
            rebuilt.MessageId = message.Id;
        }

        if (message.CreatedAt != default)
        {
            rebuilt.CreatedAt = message.CreatedAt;
        }

        return rebuilt;
    }

    private static IDictionary<string, object?>? Unpacked(string arguments)
    {
        if (arguments.Length == 0)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(arguments);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            Dictionary<string, object?> packed = new(StringComparer.Ordinal);

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                packed[property.Name] = property.Value.Clone();
            }

            return packed.Count > 0 ? packed : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
