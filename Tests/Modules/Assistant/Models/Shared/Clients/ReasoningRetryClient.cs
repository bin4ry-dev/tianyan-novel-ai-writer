using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ReasoningRetryClient : IChatClient
{
    public List<ChatOptions?> Options { get; } = [];

    public int StreamCalls => _streamCalls;

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        throw new NotSupportedException();
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Options.Add(options);

        return Stream(cancellationToken);
    }

    private async IAsyncEnumerable<ChatResponseUpdate> Stream(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Interlocked.Increment(ref _streamCalls) == 1)
        {
            throw new InvalidOperationException("reasoning_effort is not supported");
        }

        await Task.CompletedTask;
        cancellationToken.ThrowIfCancellationRequested();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "pong");
    }

    private int _streamCalls;

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}
