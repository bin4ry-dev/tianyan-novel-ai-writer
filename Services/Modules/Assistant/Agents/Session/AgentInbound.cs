using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Services.Modules.Assistant.Agents;

internal sealed class AgentInbound
{
    private readonly IAgentDomainSource _domains;

    private readonly IAgentDirectives _directives;

    private readonly ILogger _logger;

    public AgentInbound(IAgentDomainSource domains, IAgentDirectives directives, ILogger logger)
    {
        _domains = domains;
        _directives = directives;
        _logger = logger;
    }

    public ChatMessage Diagnosed(GenerationDiagnostic diagnostic)
    {
        return AgentFeedback.Message(diagnostic, _directives);
    }

    public ChatMessage? Compose(AgentHandle handle, GenerationRequest request)
    {
        Mended(handle);

        switch (request.Turn)
        {
            case GenerationTurn.Message spoken:
            {
                string text = Composed(request, spoken);
                List<AIContent> contents = [.. Expirations(handle)];

                handle.Pending.Clear();

                if (text.Length > 0)
                {
                    contents.Add(new TextContent(text));
                }

                if (contents.Count == 0)
                {
                    return null;
                }

                return new ChatMessage(ChatRole.User, contents)
                {
                    MessageId = spoken.Id.Length > 0 ? spoken.Id : Guid.NewGuid().ToString("N")
                };
            }

            case GenerationTurn.Approval answered:
            {
                if (!handle.Pending.TryRemove(answered.CallId, out ToolApprovalRequestContent? pending))
                {
                    pending = Awaiting(handle, answered.CallId);
                }

                if (pending is null)
                {
                    _logger.LogWarning("没有等着这个确认的调用：{CallId}", answered.CallId);

                    return null;
                }

                if (answered.Approved)
                {
                    switch (answered.Scope)
                    {
                        case GenerationApprovalScope.Current:
                            handle.Approval.Current = true;

                            break;

                        case GenerationApprovalScope.Global:
                            handle.Approval.Global = true;

                            break;

                        case GenerationApprovalScope.Permanent:
                            handle.Approval.Remember();

                            break;
                    }
                }

                return new ChatMessage(
                    ChatRole.User,
                    [pending.CreateResponse(answered.Approved, answered.Reason)]);
            }

            case GenerationTurn.Resume { Previous: { } previous }:
                return Diagnosed(previous);

            default:
            {
                return _directives.Resume is { Length: > 0 } nudge
                    ? AgentHistory.Directed(nudge)
                    : null;
            }
        }
    }

    private void Mended(AgentHandle handle)
    {
        if (!handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history) || history is null)
        {
            return;
        }

        AgentRepairReport report = AgentRepair.Mend(history, AgentRepairMode.Keep);

        if (!report.Mended)
        {
            return;
        }

        handle.Session.SetInMemoryChatHistory(history);

        _logger.LogWarning(
            "这一轮发出去之前修掉了不配对的工具调用（孤立结果 {Orphaned} 个，缺结果 {Dangling} 个）：{SessionKey}",
            report.Orphaned,
            report.Dangling,
            handle.SessionKey);
    }

    private static ToolApprovalRequestContent? Awaiting(AgentHandle handle, string callId)
    {
        if (callId.Length == 0
            || !handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history)
            || history is null)
        {
            return null;
        }

        ToolApprovalRequestContent? asked = null;

        foreach (ChatMessage message in history)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case ToolApprovalRequestContent request
                        when string.Equals(request.ToolCall.CallId, callId, StringComparison.Ordinal):
                        asked = request;

                        break;

                    case ToolApprovalResponseContent settled
                        when string.Equals(settled.ToolCall.CallId, callId, StringComparison.Ordinal):
                        return null;
                }
            }
        }

        return asked;
    }

    public static IReadOnlyList<ToolApprovalRequestContent> Unanswered(AgentHandle handle)
    {
        if (!handle.Session.TryGetInMemoryChatHistory(out List<ChatMessage>? history) || history is null)
        {
            return [];
        }

        Dictionary<string, ToolApprovalRequestContent> requests = new(StringComparer.Ordinal);
        HashSet<string> answered = new(StringComparer.Ordinal);

        foreach (ChatMessage message in history)
        {
            foreach (AIContent content in message.Contents)
            {
                switch (content)
                {
                    case ToolApprovalRequestContent request when request.ToolCall.CallId is { Length: > 0 } asked:
                        requests[asked] = request;

                        break;

                    case ToolApprovalResponseContent response when response.ToolCall.CallId is { Length: > 0 } settled:
                        answered.Add(settled);

                        break;

                    case FunctionResultContent result when result.CallId is { Length: > 0 } ran:
                        answered.Add(ran);

                        break;
                }
            }
        }

        if (requests.Count == 0)
        {
            return [];
        }

        List<ToolApprovalRequestContent> standing = [];

        foreach ((string callId, ToolApprovalRequestContent request) in requests)
        {
            if (!answered.Contains(callId))
            {
                standing.Add(request);
            }
        }

        return standing;
    }

    public IReadOnlyList<AIContent> Expirations(AgentHandle handle)
    {
        IReadOnlyList<ToolApprovalRequestContent> standing = Unanswered(handle);

        if (standing.Count == 0)
        {
            return [];
        }

        List<AIContent> expired = [];

        foreach (ToolApprovalRequestContent request in standing)
        {
            expired.Add(request.CreateResponse(false, _directives.Expired));
        }

        _logger.LogInformation(
            "作者换了话题，{Count} 个没答复的调用确认按过期处理（已告知模型这不是拒绝）",
            expired.Count);

        return expired;
    }

    private string Composed(GenerationRequest request, GenerationTurn.Message spoken)
    {
        return Spelled(request.References, spoken.Body, spoken.Attachments);
    }

    public string Spelled(
        IReadOnlyList<GenerationReference> references,
        string spoken,
        IReadOnlyList<GenerationAttachment> attachments)
    {
        StringBuilder builder = new();

        if (references.Count > 0)
        {
            builder.Append(AgentReferences.Block(
            [
                .. references.Select(reference => (
                    _domains.Find(reference.DomainKey)?.DisplayName ?? reference.DomainKey,
                    reference.Title,
                    reference.EntryId))
            ]));

            builder.AppendLine();
            builder.AppendLine();
        }

        string body = spoken.Trim();

        if (body.Length > 0)
        {
            builder.Append(body);
        }

        foreach (GenerationAttachment attachment in attachments)
        {
            string text = attachment.Text.Trim();

            if (text.Length == 0)
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
                builder.AppendLine();
            }

            builder.Append("[Attachment: ");
            builder.Append(attachment.Name);
            builder.AppendLine("]");
            builder.Append(text);
        }

        return builder.ToString().Trim();
    }
}
