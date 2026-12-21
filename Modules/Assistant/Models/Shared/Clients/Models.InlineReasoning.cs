using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using TY.Framework.Common.Helpers.Text;

namespace TY.Modules.Assistant.Models;

internal sealed class InlineReasoningChatClient : DelegatingChatClient
{
    private readonly bool _active;

    public InlineReasoningChatClient(IChatClient inner, bool active)
        : base(inner)
    {
        _active = active;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ChatResponse response = await base.GetResponseAsync(messages, options, cancellationToken);

        if (!_active)
        {
            return response;
        }

        foreach (ChatMessage message in response.Messages)
        {
            if (message.Role == ChatRole.Assistant)
            {
                message.Contents = Rewrite(message.Contents, new ReasoningMarkupReader(), flush: true);
            }
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!_active)
        {
            await foreach (ChatResponseUpdate update in
                base.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                yield return update;
            }

            yield break;
        }

        ReasoningMarkupReader reader = new();
        string? messageId = null;

        await foreach (ChatResponseUpdate update in
            base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            if (update.MessageId is { Length: > 0 } seen)
            {
                messageId = seen;
            }

            update.Contents = Rewrite(update.Contents, reader, flush: false);

            yield return update;
        }

        List<AIContent> tail = Drain(reader.Flush());

        if (tail.Count > 0)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, tail) { MessageId = messageId };
        }
    }

    private static IList<AIContent> Rewrite(IList<AIContent> contents, ReasoningMarkupReader reader, bool flush)
    {
        List<AIContent> rewritten = [];

        foreach (AIContent content in contents)
        {
            if (content is TextContent text)
            {
                rewritten.AddRange(Drain(reader.Read(text.Text)));

                continue;
            }

            rewritten.Add(content);
        }

        if (flush)
        {
            rewritten.AddRange(Drain(reader.Flush()));
        }

        return rewritten;
    }

    private static List<AIContent> Drain(IReadOnlyList<ReasoningMarkupReader.ReasoningSegment> segments)
    {
        List<AIContent> drained = [];

        foreach (ReasoningMarkupReader.ReasoningSegment segment in segments)
        {
            if (segment.Text.Length == 0)
            {
                continue;
            }

            drained.Add(segment.IsReasoning
                ? new TextReasoningContent(segment.Text)
                : new TextContent(segment.Text));
        }

        return drained;
    }
}
