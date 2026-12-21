using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsIdleTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly ModelIdlePolicy Quick = new(
        TimeSpan.FromMilliseconds(100),
        TimeSpan.FromMilliseconds(500),
        TimeSpan.FromMilliseconds(500));

    [Fact]
    public async Task AStreamThatNeverStartsIsStoppedAsStuckBeforeAnyOutput()
    {
        ModelIdleChatClient client = new(new PausingClient(), () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance);

        ModelStallException stalled = await Assert.ThrowsAsync<ModelStallException>(
            async () => await Drain(client));

        Assert.False(stalled.Produced);
        Assert.Equal(1, stalled.Seconds);
        Assert.Equal(ModelsText.StatusStalledMessage(1), stalled.Message);
        Assert.Equal(GenerationCause.ModelIdleTimeout, GenerationDiagnostics.FromException(stalled).Cause);
        Assert.Equal(1, GenerationDiagnostics.FromException(stalled).Limit);
    }

    [Fact]
    public async Task AStreamThatStopsHalfwayIsStoppedAndSaysItHadAlreadyProduced()
    {
        ModelIdleChatClient client = new(new PausingClient { Before = ["前半句"] }, () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance);

        ModelStallException stalled = await Assert.ThrowsAsync<ModelStallException>(
            async () => await Drain(client));

        Assert.True(stalled.Produced);
    }

    [Fact]
    public async Task AStreamThatKeepsTalkingPastTheLimitIsNeverStopped()
    {
        PausingClient chatty = new()
        {
            Before = [.. Enumerable.Range(0, 30).Select(index => "字" + index)],
            Gap = TimeSpan.FromMilliseconds(40),
            Ends = true
        };

        ModelIdleChatClient client = new(chatty, () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance);

        Assert.Equal(30, (await Drain(client)).Count);
    }

    [Fact]
    public async Task ANonStreamingCallThatNeverReturnsIsStoppedAtTheDeadline()
    {
        ModelIdleChatClient client = new(new PausingClient(), () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance);

        ModelStallException stalled = await Assert.ThrowsAsync<ModelStallException>(
            () => client.GetResponseAsync([new ChatMessage(ChatRole.User, "写")], null, Token));

        Assert.False(stalled.Produced);
        Assert.Equal(ModelsText.StatusDeadlineMessage(1), stalled.Message);
        Assert.Equal(GenerationCause.RequestTimeout, GenerationDiagnostics.FromException(stalled).Cause);
        Assert.Equal(1, GenerationDiagnostics.FromException(stalled).Limit);
    }

    [Fact]
    public async Task TheCallersOwnStopIsACancelNotAStall()
    {
        ModelIdleChatClient client = new(
            new PausingClient(),
            () => new ModelIdlePolicy(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60)),
            TimeProvider.System,
            NullLogger<ModelIdleChatClient>.Instance);

        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);

        stop.CancelAfter(TimeSpan.FromMilliseconds(100));

        Exception failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (ChatResponseUpdate _ in client.GetStreamingResponseAsync(
                [new ChatMessage(ChatRole.User, "写")],
                null,
                stop.Token))
            {
            }
        });

        Assert.Null(ModelStallException.Find(failure));
    }

    [Fact]
    public async Task APrimaryStuckBeforeAnyOutputSwitchesToTheBackupInsteadOfFailing()
    {
        ModelFailover failover = new(new FixedClock(), new RecordingNotifier(), new RecordingLogger<ModelFailover>())
        {
            RetryDelay = TimeSpan.Zero
        };

        PurposeFailoverChatClient client = new(
            ModelPurpose.Chat,
            new ModelIdleChatClient(new PausingClient(), () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance),
            new ModelIdleChatClient(new PausingClient { Before = ["备选答复"], Ends = true }, () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance),
            failover);

        IReadOnlyList<ChatResponseUpdate> said = await Drain(client);

        Assert.Equal("备选答复", string.Concat(said.Select(update => update.Text)));
    }

    [Fact]
    public async Task AStuckCallIsGivenUpOnAfterOneLimitInsteadOfBeingRetriedIntoThreeTimesTheWait()
    {
        ModelFailover failover = new(new FixedClock(), new RecordingNotifier(), new RecordingLogger<ModelFailover>())
        {
            RetryDelay = TimeSpan.Zero
        };

        PausingClient stuck = new();

        PurposeFailoverChatClient client = new(
            ModelPurpose.Chat,
            new ModelIdleChatClient(stuck, () => Quick, TimeProvider.System, NullLogger<ModelIdleChatClient>.Instance),
            null,
            failover);

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(async () => await Drain(client));

        Assert.Equal(1, stuck.Calls);
        Assert.NotNull(ModelStallException.Find(failure));
        Assert.False(ModelFailover.IsTransient(new ModelStallException("卡住", 1, false, null)));
        Assert.True(ModelFailover.IsTransient(new TimeoutException("连接超时")));
    }

    [Fact]
    public async Task AnImageThatNeverArrivesIsStoppedAtTheDeadlineAndNotRetriedIntoThreeDeadlines()
    {
        ModelFailover failover = new(new FixedClock(), new RecordingNotifier(), new RecordingLogger<ModelFailover>())
        {
            RetryDelay = TimeSpan.Zero
        };

        StuckImageClient stuck = new();

        FailoverImageClient client = new(
            new ModelIdleImageClient(stuck, () => Quick, TimeProvider.System),
            null,
            failover);

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(
            () => client.DrawAsync(new ImageRequest("一座塔"), Token));

        Assert.Equal(1, stuck.Calls);
        Assert.Equal(
            ModelsText.StatusDeadlineMessage(1),
            ModelStallException.Find(failure)?.Message);
    }

    [Fact]
    public void TheSdkBackstopAlwaysSitsBehindOurOwnLimitsSoOurWatchdogSpeaksFirst()
    {
        ModelIdlePolicy policy = ModelIdlePolicy.Default;

        Assert.True(policy.Ceiling > policy.Deadline);
        Assert.True(policy.Ceiling > policy.Limit);
        Assert.Equal(policy.Ceiling, ModelIdlePolicy.Backstop(Timeout.InfiniteTimeSpan));
        Assert.Equal(TimeSpan.FromSeconds(100), ModelIdlePolicy.Backstop(TimeSpan.FromSeconds(100)));
    }

    [Fact]
    public async Task AStreamThatBreaksLeavesBehindHowMuchItHadSaidAndHowLongItHadBeenQuiet()
    {
        RecordingLogger<ModelIdleChatClient> log = new();

        ModelIdleChatClient client = new(
            new BreakingClient(),
            () => Quick,
            TimeProvider.System,
            log);

        await Assert.ThrowsAsync<IOException>(async () => await Drain(client));

        string spoken = Assert.Single(log.Messages);

        Assert.Contains("断在 2 条更新之后", spoken, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), spoken, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDefaultsMatchWhatMainstreamAgentToolsUse()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), ModelIdlePolicy.Default.Patience);
        Assert.Equal(TimeSpan.FromSeconds(300), ModelIdlePolicy.Default.Limit);
        Assert.Equal(TimeSpan.FromSeconds(600), ModelIdlePolicy.Default.Deadline);
        Assert.Equal(TimeSpan.FromSeconds(1), ModelIdlePolicy.Default.Tick);
        Assert.Equal(TimeSpan.FromMilliseconds(25), Quick.Tick);
        Assert.Equal(
            TimeSpan.FromMilliseconds(10),
            new ModelIdlePolicy(TimeSpan.FromMilliseconds(4), TimeSpan.FromMilliseconds(8), TimeSpan.FromSeconds(1)).Tick);
    }

    private static async Task<IReadOnlyList<ChatResponseUpdate>> Drain(IChatClient client)
    {
        List<ChatResponseUpdate> said = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(
            [new ChatMessage(ChatRole.User, "写")],
            null,
            Token))
        {
            said.Add(update);
        }

        return said;
    }

    private sealed class StuckImageClient : IImageClient
    {
        public int Calls { get; private set; }

        public async Task<IReadOnlyList<ImageResult>> DrawAsync(ImageRequest request, CancellationToken cancellationToken)
        {
            Calls++;

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return [];
        }
    }

    private sealed class BreakingClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromException<ChatResponse>(new IOException("连接断了"));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();

            yield return new ChatResponseUpdate(ChatRole.Assistant, "前");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "半");

            throw new IOException("连接断了");
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class PausingClient : IChatClient
    {
        public IReadOnlyList<string> Before { get; init; } = [];

        public TimeSpan Gap { get; init; } = TimeSpan.Zero;

        public bool Ends { get; init; }

        public int Calls { get; private set; }

        public async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "不会到这里"));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Calls++;

            foreach (string text in Before)
            {
                if (Gap > TimeSpan.Zero)
                {
                    await Task.Delay(Gap, cancellationToken);
                }

                yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            }

            if (!Ends)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }
}
