using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class StructuredTierClient : IChatClient
{
    public List<ChatOptions?> Options { get; } = [];

    public Queue<string> Refusals { get; } = new();

    public Queue<string> Replies { get; } = new();

    public string Fallback { get; set; } = "{\"ok\":true}";

    public int Calls => Options.Count;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Options.Add(options);

        if (Refusals.Count > 0)
        {
            throw new InvalidOperationException(Refusals.Dequeue());
        }

        string body = Replies.Count > 0 ? Replies.Dequeue() : Fallback;

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, body)));
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException();
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}
