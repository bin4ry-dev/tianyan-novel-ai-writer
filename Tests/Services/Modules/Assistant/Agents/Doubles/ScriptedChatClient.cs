using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class ScriptedChatClient : IChatClient
{
    private static readonly GenerationScope Ambient = new();

    private readonly Queue<IReadOnlyList<AIContent>> _script = new();

    private readonly List<AIContent> _pending = [];

    public List<ChatOptions?> Options { get; } = [];

    public List<string> Prompts { get; } = [];

    public List<int> Sizes { get; } = [];

    public List<string> Tails { get; } = [];

    public List<IReadOnlyList<string>> Sent { get; } = [];

    public List<string> Operations { get; } = [];

    public int Calls { get; private set; }

    public int FailStreamingTimes { get; set; }

    public int HoldCall { get; set; }

    public bool HoldBeforeOutput { get; set; }

    public Action? Holding { get; set; }

    public bool Networked { get; set; }

    public Queue<ChatFinishReason> Finishes { get; } = new();

    public ScriptedChatClient Says(string body)
    {
        _pending.Add(new TextContent(body));

        return this;
    }

    public ScriptedChatClient Thinks(string body)
    {
        _pending.Add(new TextReasoningContent(body));

        return this;
    }

    public ScriptedChatClient Calling(string callId, string name, IDictionary<string, object?> arguments)
    {
        _pending.Add(new FunctionCallContent(callId, name, arguments));

        return this;
    }

    public ScriptedChatClient Returned(string callId, string result)
    {
        _pending.Add(new FunctionResultContent(callId, result));

        return this;
    }

    public ScriptedChatClient Searching(string callId, params string[] queries)
    {
        _pending.Add(new WebSearchToolCallContent(callId) { Queries = [.. queries] });

        return this;
    }

    public ScriptedChatClient Found(string callId, string title, string address)
    {
        UriContent page = new(address, "text/html")
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { ["title"] = title }
        };

        _pending.Add(new WebSearchToolResultContent(callId) { Outputs = [page] });

        return this;
    }

    public ScriptedChatClient Reports(long input, long output)
    {
        _pending.Add(new UsageContent(new UsageDetails
        {
            InputTokenCount = input,
            OutputTokenCount = output
        }));

        return this;
    }

    public ScriptedChatClient Turn()
    {
        Flush();

        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<AIContent> contents = Next(messages, options);
        ChatFinishReason finish = Finishes.Count > 0 ? Finishes.Dequeue() : ChatFinishReason.Stop;

        ChatResponse response = new(new ChatMessage(ChatRole.Assistant, [.. contents]))
        {
            FinishReason = finish
        };

        foreach (AIContent content in contents)
        {
            if (content is UsageContent spent)
            {
                response.Usage = spent.Details;
            }
        }

        return Task.FromResult(response);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (FailStreamingTimes > 0)
        {
            FailStreamingTimes--;

            throw new InvalidOperationException("流式通道不可用");
        }

        IReadOnlyList<AIContent> contents = Next(messages, options);
        ChatFinishReason finish = Finishes.Count > 0 ? Finishes.Dequeue() : ChatFinishReason.Stop;
        bool held = HoldCall > 0 && Calls == HoldCall;

        if (held && HoldBeforeOutput)
        {
            Holding?.Invoke();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        foreach (AIContent content in contents)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Networked)
            {
                await Task.Delay(1, cancellationToken).ConfigureAwait(false);
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, [content]);
        }

        if (held)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, string.Empty)
        {
            FinishReason = finish
        };

        await Task.CompletedTask;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return null;
    }

    public void Dispose()
    {
    }

    private IReadOnlyList<AIContent> Next(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        ChatMessage[] all = [.. messages];

        Calls++;
        Operations.Add(Ambient.Current);
        Options.Add(options);
        Sizes.Add(all.Length);
        Tails.Add(all.Length == 0 ? string.Empty : Flatten(all[^1]));
        Sent.Add([.. all.Select(message => string.Concat(message.Role.Value, ":", Flatten(message)))]);
        Prompts.Add(string.Join(
            Environment.NewLine,
            [options?.Instructions ?? string.Empty, .. all.Select(Flatten)]));

        if (_script.Count == 0)
        {
            Flush();
        }

        return _script.Count > 0 ? _script.Dequeue() : [new TextContent(string.Empty)];
    }

    private static string Flatten(ChatMessage message)
    {
        return string.Join(
            Environment.NewLine,
            message.Contents.Select(content => content switch
            {
                TextContent text => text.Text,
                FunctionResultContent result => result.Result?.ToString() ?? string.Empty,
                FunctionCallContent call => call.Name,
                _ => string.Empty
            }));
    }

    private void Flush()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        _script.Enqueue([.. _pending]);
        _pending.Clear();
    }
}
