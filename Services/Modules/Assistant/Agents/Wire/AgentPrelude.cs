using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentPrelude
{
    private string _text = string.Empty;

    public void Set(string text)
    {
        Volatile.Write(ref _text, text);
    }

    public string Take()
    {
        return Interlocked.Exchange(ref _text, string.Empty);
    }
}

public sealed class AgentPreludeChatClient : DelegatingChatClient
{
    private readonly AgentPrelude _prelude;

    public AgentPreludeChatClient(IChatClient inner, AgentPrelude prelude)
        : base(inner)
    {
        _prelude = prelude;
    }

    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetResponseAsync(Prefixed(messages, _prelude.Take()), options, cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        return base.GetStreamingResponseAsync(Prefixed(messages, _prelude.Take()), options, cancellationToken);
    }

    public static IEnumerable<ChatMessage> Prefixed(IEnumerable<ChatMessage> messages, string prelude)
    {
        if (prelude.Length == 0)
        {
            return messages;
        }

        List<ChatMessage> sent = [.. messages];

        for (int index = sent.Count - 1; index >= 0; index--)
        {
            if (sent[index].Role != ChatRole.User)
            {
                continue;
            }

            sent[index] = Led(sent[index], prelude);

            return sent;
        }

        sent.Add(new ChatMessage(ChatRole.User, prelude));

        return sent;
    }

    private static ChatMessage Led(ChatMessage message, string prelude)
    {
        ChatMessage led = message.Clone();
        List<AIContent> contents = [.. message.Contents];

        int first = contents.FindIndex(content => content is TextContent);

        if (first < 0)
        {
            contents.Insert(0, new TextContent(prelude));
        }
        else
        {
            TextContent original = (TextContent)contents[first];

            contents[first] = new TextContent(string.Concat(prelude, "\n", original.Text))
            {
                AdditionalProperties = original.AdditionalProperties,
                RawRepresentation = original.RawRepresentation
            };
        }

        led.Contents = contents;

        return led;
    }
}
