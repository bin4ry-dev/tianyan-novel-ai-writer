using System;
using System.ClientModel;
using System.ClientModel.Primitives;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ScriptedFailoverClient : IChatClient
{
    private readonly Queue<Exception?> _script = new();

    public ScriptedFailoverClient(string name)
    {
        Name = name;
    }

    public string Name { get; }

    public int Calls { get; private set; }

    public ScriptedFailoverClient Fails(Exception failure, int times = 1)
    {
        for (int index = 0; index < times; index++)
        {
            _script.Enqueue(failure);
        }

        return this;
    }

    public ScriptedFailoverClient Answers(int times = 1)
    {
        for (int index = 0; index < times; index++)
        {
            _script.Enqueue(null);
        }

        return this;
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Calls++;

        if (Next() is { } failure)
        {
            return Task.FromException<ChatResponse>(failure);
        }

        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, Name)));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Calls++;

        Exception? failure = Next();

        await Task.Yield();

        if (failure is not null)
        {
            throw failure;
        }

        yield return new ChatResponseUpdate(ChatRole.Assistant, Name);
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }

    private Exception? Next()
    {
        return _script.Count > 0 ? _script.Dequeue() : null;
    }
}

public class ModelsFailoverTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Exception Transient => new HttpRequestException(
        "端点暂时不可用",
        null,
        HttpStatusCode.ServiceUnavailable);

    private static Exception Throttled => new ClientResultException(
        "Service request failed.",
        new RateLimitedResponse());

    [Fact]
    public async Task OneStumbleIsRetriedOnTheSameModelBeforeAnythingIsCalledFailed()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient).Answers();

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        ChatResponse response = await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.Equal("首选", response.Text);
        Assert.Equal(2, primary.Calls);
        Assert.Equal(0, fallback.Calls);
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task WhenTheRetriesRunOutTheFallbackAnswersAndThePrimaryGoesQuietFifteenMinutes()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        ChatResponse response = await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.Equal("备选", response.Text);
        Assert.Equal(ModelFailover.DefaultAttempts, primary.Calls);
        Assert.Equal(1, fallback.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        fixture.Clock.Advance(TimeSpan.FromMinutes(14));

        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        fixture.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task WhileThePrimaryIsCoolingEveryCallGoesStraightToTheFallback()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await client.GetResponseAsync("第一次", cancellationToken: Token);

        int spent = primary.Calls;

        await client.GetResponseAsync("第二次", cancellationToken: Token);
        await client.GetResponseAsync("第三次", cancellationToken: Token);

        Assert.Equal(spent, primary.Calls);
        Assert.Equal(3, fallback.Calls);
    }

    [Fact]
    public async Task TheCooldownClimbsFifteenThirtySixtyAndStopsThere()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        foreach (int minutes in new[] { 15, 30, 60, 60 })
        {
            primary.Fails(Transient, ModelFailover.DefaultAttempts);

            await client.GetResponseAsync("写一段", cancellationToken: Token);

            fixture.Clock.Advance(TimeSpan.FromMinutes(minutes - 1));

            Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

            fixture.Clock.Advance(TimeSpan.FromMinutes(1));

            Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        }

        Assert.Equal(ModelFailover.Cooldowns.Count, fixture.Failover.CooldownStep(ModelPurpose.Chat));
    }

    [Fact]
    public async Task OneGoodAnswerFromThePrimaryPutsTheLadderBackToTheBottom()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        await client.GetResponseAsync("写一段", cancellationToken: Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(15));

        Assert.Equal("首选", (await client.GetResponseAsync("再写一段", cancellationToken: Token)).Text);
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        await client.GetResponseAsync("又写一段", cancellationToken: Token);

        fixture.Clock.Advance(TimeSpan.FromMinutes(15));

        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task WhenBothSidesFailTheUserGetsOnePopupNotOnePerCall()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient, 32);
        fallback.Fails(Transient, 32);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("写一段", cancellationToken: Token));
        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("写一段", cancellationToken: Token));

        NotificationEntry shown = Assert.Single(fixture.Notifier.Shown);

        Assert.Equal(NotificationLevel.Error, shown.Level);
        Assert.Contains(ModelsText.PurposeChat, shown.Message, StringComparison.Ordinal);

        fixture.Clock.Advance(TimeSpan.FromSeconds(ModelFailover.AlertDebounceSeconds));

        await Assert.ThrowsAnyAsync<Exception>(() => client.GetResponseAsync("写一段", cancellationToken: Token));

        Assert.Equal(2, fixture.Notifier.Shown.Count);
    }

    [Fact]
    public async Task APurposeWithNoFallbackSaysSoInsteadOfBlamingAFallbackThatWasNeverConfigured()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Structured, primary, null, fixture.Failover);

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(
            () => client.GetResponseAsync("写一段", cancellationToken: Token));

        Assert.Equal(
            ModelsText.StatusPrimaryOnlyFailedCause(
                ModelsText.PurposeStructured,
                ModelsText.StatusFaultServer(503)),
            failure.Message);

        NotificationEntry shown = Assert.Single(fixture.Notifier.Shown);

        Assert.Equal(ModelsText.StatusPrimaryOnlyFailedTitle, shown.Title);
    }

    [Fact]
    public async Task ATierWithNoFallbackKeepsTryingItsOnlyModelInsteadOfFailingInstantlyForever()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");

        primary.Fails(Throttled);

        PurposeFailoverChatClient client = new(ModelPurpose.Structured, primary, null, fixture.Failover);

        await Assert.ThrowsAsync<ModelCallException>(
            () => client.GetResponseAsync("第一次", cancellationToken: Token));

        int spent = primary.Calls;

        Assert.Equal(1, spent);

        primary.Answers();

        ChatResponse response = await client.GetResponseAsync("继续", cancellationToken: Token);

        Assert.Equal("首选", response.Text);
        Assert.Equal(spent + 1, primary.Calls);
    }

    [Fact]
    public async Task ThrottlingPacesTheOnlyModelInsteadOfHammeringTheEndpoint()
    {
        Fixture fixture = new(TimeSpan.FromMilliseconds(400));

        ScriptedFailoverClient primary = new("首选");

        primary.Fails(Throttled);

        PurposeFailoverChatClient client = new(ModelPurpose.Structured, primary, null, fixture.Failover);

        await Assert.ThrowsAsync<ModelCallException>(
            () => client.GetResponseAsync("第一次", cancellationToken: Token));

        primary.Answers();

        long started = Stopwatch.GetTimestamp();

        await client.GetResponseAsync("继续", cancellationToken: Token);

        Assert.True(
            Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(200),
            "没有备选的那一档被限流后，续跑应当先等一会儿再打过去");
    }

    [Fact]
    public async Task BeingRateLimitedIsAShortPauseInsteadOfAFifteenMinuteOutage()
    {
        Fixture fixture = new(TimeSpan.FromSeconds(ModelFailover.DefaultThrottleCooldownSeconds));

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Throttled);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        Assert.Equal("备选", (await client.GetResponseAsync("写一段", cancellationToken: Token)).Text);
        Assert.Equal(1, primary.Calls);

        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        fixture.Clock.Advance(TimeSpan.FromSeconds(ModelFailover.DefaultThrottleCooldownSeconds));

        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task AGenuineOutageStillClimbsTheLadderWhileRateLimitingNeverDoes()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        primary.Fails(Throttled);

        await client.GetResponseAsync("限流那次", cancellationToken: Token);

        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));

        fixture.Clock.Advance(TimeSpan.FromSeconds(ModelFailover.DefaultThrottleCooldownSeconds));

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        await client.GetResponseAsync("真失效那次", cancellationToken: Token);

        Assert.Equal(1, fixture.Failover.CooldownStep(ModelPurpose.Chat));
    }

    [Fact]
    public void RateLimitingIsRecognisedThroughBothClientShapesAndNothingElseIs()
    {
        Assert.True(ModelFailover.IsThrottled(
            new HttpRequestException("限流", null, HttpStatusCode.TooManyRequests)));
        Assert.True(ModelFailover.IsThrottled(new ClientResultException(
            "限流",
            new RateLimitedResponse())));
        Assert.True(ModelFailover.IsThrottled(new InvalidOperationException(
            "外层",
            new HttpRequestException("限流", null, HttpStatusCode.TooManyRequests))));
        Assert.False(ModelFailover.IsThrottled(
            new HttpRequestException("网关挂了", null, HttpStatusCode.BadGateway)));
        Assert.False(ModelFailover.IsThrottled(new TaskCanceledException("超时")));
        Assert.False(ModelFailover.IsThrottled(new InvalidOperationException("参数不对")));
    }

    [Fact]
    public async Task ARefusalThatWillNeverPassIsNotRetriedAndNotTreatedAsAnOutage()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(new InvalidOperationException("参数不对"), 4);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        ChatResponse response = await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.Equal("备选", response.Text);
        Assert.Equal(1, primary.Calls);
    }

    [Fact]
    public async Task CancellingDuringGenerationNeverCountsAgainstTheModel()
    {
        Fixture fixture = new();

        using CancellationTokenSource source = new();

        await source.CancelAsync();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(new OperationCanceledException(source.Token));

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.GetResponseAsync("写一段", cancellationToken: source.Token));

        Assert.Equal(0, fallback.Calls);
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.Empty(fixture.Notifier.Shown);
    }

    [Fact]
    public async Task AStreamThatBreaksBeforeTheFirstWordIsRetriedThenHandedToTheFallback()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        List<string> seen = [];

        await foreach (ChatResponseUpdate update in
            client.GetStreamingResponseAsync("写一段", cancellationToken: Token))
        {
            seen.Add(update.Text);
        }

        Assert.Equal(["备选"], seen);
        Assert.Equal(ModelFailover.DefaultAttempts, primary.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task AStreamThatBreaksMidSentenceThrowsInsteadOfWritingTheOpeningTwice()
    {
        Fixture fixture = new();

        HalfWayClient primary = new();
        ScriptedFailoverClient fallback = new("备选");

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        List<string> seen = [];

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(async () =>
        {
            await foreach (ChatResponseUpdate update in
                client.GetStreamingResponseAsync("写一段", cancellationToken: Token))
            {
                seen.Add(update.Text);
            }
        });

        Assert.Equal(ModelsText.StatusFaultServer(502), failure.Message);
        Assert.IsType<HttpRequestException>(failure.InnerException);
        Assert.Equal(["开头"], seen);
        Assert.Equal(0, fallback.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        Assert.False(failure.Spent);
        Assert.True(ModelFaults.Worth(failure));
    }

    [Fact]
    public async Task AFailureThatUsedUpEveryModelAttemptSaysSoSoNobodyRetriesOnTopOfIt()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Structured, primary, null, fixture.Failover);

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(
            () => client.GetResponseAsync("写一段", cancellationToken: Token));

        Assert.Equal(ModelFailover.DefaultAttempts, primary.Calls);
        Assert.True(failure.Spent);
        Assert.False(ModelFaults.Worth(failure));
    }

    [Fact]
    public async Task AFaultInOurOwnCodeKeepsItsOriginalUnderneathAndNeverCoolsThePrimary()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");

        primary.Fails(new ArgumentException("An item with the same key has already been added."));

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, null, fixture.Failover);

        ModelCallException streamed = await Assert.ThrowsAsync<ModelCallException>(async () =>
        {
            await foreach (ChatResponseUpdate _ in
                client.GetStreamingResponseAsync("写一段", cancellationToken: Token))
            {
            }
        });

        Assert.Equal(ModelsText.StatusFaultUnknown, streamed.Message);
        Assert.IsType<ArgumentException>(streamed.InnerException);

        ModelCallException plain = await Assert.ThrowsAsync<ModelCallException>(
            () => fixture.Failover.RunAsync<string>(
                ModelPurpose.Chat,
                _ => throw new ArgumentException("同一个键加了两次"),
                null,
                Token));

        Assert.IsType<ArgumentException>(plain.InnerException);

        Assert.Equal(1, primary.Calls);
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.Empty(fixture.Notifier.Shown);
    }

    [Fact]
    public async Task WithAFallbackOnHandAFaultInOurOwnCodeStillGetsAnAnswerWithoutCoolingThePrimary()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(new KeyNotFoundException("回包里少了一格"));

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        List<string> seen = [];

        await foreach (ChatResponseUpdate update in
            client.GetStreamingResponseAsync("写一段", cancellationToken: Token))
        {
            seen.Add(update.Text);
        }

        Assert.Equal(["备选"], seen);
        Assert.Equal(1, primary.Calls);
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.Empty(fixture.Notifier.Shown);
    }

    [Fact]
    public async Task AToolThatKeepsFailingInsideTheLoopIsNotBlamedOnTheModel()
    {
        Fixture fixture = new();

        using IChatClient looping = new ChatClientBuilder(new ToolCallingClient("FetchSource"))
            .UseFunctionInvocation(configure: invoking =>
            {
                invoking.MaximumConsecutiveErrorsPerRequest = 0;
                invoking.FunctionInvoker = ModelFailover.InvokeToolAsync;
            })
            .Build();

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, looping, null, fixture.Failover);

        ChatOptions options = new()
        {
            Tools =
            [
                AIFunctionFactory.Create(
                    new Func<string>(() => throw new HttpRequestException("书源站点连不上")),
                    "FetchSource")
            ]
        };

        ModelCallException failure = await Assert.ThrowsAsync<ModelCallException>(async () =>
        {
            await foreach (ChatResponseUpdate _ in client.GetStreamingResponseAsync("拆书", options, Token))
            {
            }
        });

        Assert.Equal(ModelsText.StatusFaultTool, failure.Message);
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.Empty(fixture.Notifier.Shown);
    }

    [Fact]
    public void OnlyFaultsFromOurOwnCodeAreKeptOutOfTheCooldown()
    {
        Assert.True(ModelFailover.IsClientFault(new ArgumentException("同一个键加了两次")));
        Assert.True(ModelFailover.IsClientFault(new KeyNotFoundException("少了一格")));
        Assert.True(ModelFailover.IsClientFault(new NullReferenceException()));
        Assert.True(ModelFailover.IsClientFault(new AggregateException(
            new ArgumentException("甲"),
            new InvalidCastException("乙"))));
        Assert.False(ModelFailover.IsClientFault(new AggregateException(
            new ArgumentException("甲"),
            new HttpRequestException("乙"))));
        Assert.False(ModelFailover.IsClientFault(new HttpRequestException("连不上")));
        Assert.False(ModelFailover.IsClientFault(new InvalidOperationException("reasoning_effort is not supported")));
        Assert.False(ModelFailover.IsClientFault(Throttled));
    }

    [Fact]
    public async Task TheEmbeddingSlotFailsOverTheSameWayTheChatSlotDoes()
    {
        Fixture fixture = new();

        StubEmbeddingGenerator primary = new(Transient);
        StubEmbeddingGenerator fallback = new(null);

        FailoverEmbeddingGenerator generator = new(primary, fallback, fixture.Failover);

        GeneratedEmbeddings<Embedding<float>> generated =
            await generator.GenerateAsync(["一段话"], cancellationToken: Token);

        Assert.Single(generated);
        Assert.Equal(1, fallback.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Embedding));
    }

    [Fact]
    public async Task TheImageSlotFailsOverTheSameWayTheChatSlotDoes()
    {
        Fixture fixture = new();

        StubImageClient primary = new(Transient);
        StubImageClient fallback = new(null);

        FailoverImageClient client = new(primary, fallback, fixture.Failover);

        Assert.Single(await client.DrawAsync(new ImageRequest("一张图"), Token));
        Assert.Equal(1, fallback.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Image));
    }

    [Fact]
    public async Task TheRerankSlotFailsOverTheSameWayTheChatSlotDoes()
    {
        Fixture fixture = new();

        StubRerankClient primary = new(Transient);
        StubRerankClient fallback = new(null);

        FailoverRerankClient client = new(primary, fallback, fixture.Failover);

        Assert.Single(await client.RankAsync(new RerankRequest("问题", ["一条"]), Token));
        Assert.Equal(1, fallback.Calls);
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Rerank));
    }

    [Fact]
    public async Task ChangingTheModelConfigurationLetsTheNewPrimaryBeTriedRightAway()
    {
        Fixture fixture = new();

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(Transient, ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        fixture.Failover.Reset();

        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
        Assert.Equal(0, fixture.Failover.CooldownStep(ModelPurpose.Chat));
    }

    [Fact]
    public async Task SavingTheModelConfigurationIsWhatClearsTheCooldown()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsFactoryTests.Factory(fixture);

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(
            new HttpRequestException("端点暂时不可用", null, HttpStatusCode.ServiceUnavailable),
            ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        ModelsOptions edited = fixture.Options.Current;

        edited.Providers[0].ConcurrencyLimit = 4;

        Assert.True(await fixture.Options.SaveAsync(edited));
        Assert.True(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public async Task SavingTheSameConfigurationAgainLeavesTheCooldownRunning()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsFactoryTests.Factory(fixture);

        ScriptedFailoverClient primary = new("首选");
        ScriptedFailoverClient fallback = new("备选");

        primary.Fails(
            new HttpRequestException("端点暂时不可用", null, HttpStatusCode.ServiceUnavailable),
            ModelFailover.DefaultAttempts);

        PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);

        await client.GetResponseAsync("写一段", cancellationToken: Token);

        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));

        Assert.False(await fixture.Options.SaveAsync(fixture.Options.Current));
        Assert.False(fixture.Failover.UsePrimary(ModelPurpose.Chat));
    }

    [Fact]
    public void EveryCooldownStepIsLongerThanTheOneBeforeIt()
    {
        Assert.Equal(3, ModelFailover.Cooldowns.Count);
        Assert.Equal(
            [TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30), TimeSpan.FromMinutes(60)],
            ModelFailover.Cooldowns);
        Assert.Equal(
            ModelFailover.Cooldowns.OrderBy(span => span),
            ModelFailover.Cooldowns);
    }

    [Fact]
    public async Task RateLimitingOneTierRestsTheSharedEndpointForEveryTierThatUsesIt()
    {
        Fixture fixture = new(TimeSpan.FromSeconds(ModelFailover.DefaultThrottleCooldownSeconds));

        ScriptedFailoverClient structuredPrimary = new("结构首选");
        ScriptedFailoverClient structuredFallback = new("结构备选");
        ScriptedFailoverClient chatPrimary = new("对话首选");
        ScriptedFailoverClient chatFallback = new("对话备选");

        structuredPrimary.Fails(Throttled);

        PurposeFailoverChatClient structured = new(
            ModelPurpose.Structured,
            structuredPrimary,
            structuredFallback,
            fixture.Failover,
            "relay");

        PurposeFailoverChatClient chat = new(
            ModelPurpose.Chat,
            chatPrimary,
            chatFallback,
            fixture.Failover,
            "relay");

        Assert.Equal("结构备选", (await structured.GetResponseAsync("写一段", cancellationToken: Token)).Text);
        Assert.Equal(1, structuredPrimary.Calls);

        Assert.Equal("对话备选", (await chat.GetResponseAsync("说一句", cancellationToken: Token)).Text);
        Assert.Equal(0, chatPrimary.Calls);

        fixture.Clock.Advance(TimeSpan.FromSeconds(ModelFailover.DefaultThrottleCooldownSeconds));

        Assert.Equal("对话首选", (await chat.GetResponseAsync("再说一句", cancellationToken: Token)).Text);
        Assert.Equal(1, chatPrimary.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASharedFallbackCannotBypassARecentThrottle(bool streaming)
    {
        Fixture fixture = new(TimeSpan.FromSeconds(20));
        ScriptedFailoverClient primary = new ScriptedFailoverClient("首选").Fails(Throttled);
        ScriptedFailoverClient fallback = new("备选");
        using PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover, "same", "same");
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        stop.CancelAfter(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            if (streaming)
            {
                await foreach (var _ in client.GetStreamingResponseAsync("写", cancellationToken: stop.Token))
                {
                }
            }
            else
            {
                await client.GetResponseAsync("写", cancellationToken: stop.Token);
            }
        });
        Assert.Equal(1, primary.Calls);
        Assert.Equal(0, fallback.Calls);
    }

    [Fact]
    public async Task FallbackThrottleRegistersItsOwnEndpointAndKeepsRetryAfter()
    {
        Fixture fixture = new(TimeSpan.FromSeconds(20));
        DateTimeOffset until = fixture.Clock.GetUtcNow().AddSeconds(120);
        ModelEndpointException failure = new(HttpStatusCode.TooManyRequests, "", new Exception("拒绝")) { RetryAt = until };
        ScriptedFailoverClient fallback = new ScriptedFailoverClient("备选").Fails(failure);
        using PurposeFailoverChatClient client = new(ModelPurpose.Chat, null, fallback, fixture.Failover, "", "relay");
        await Assert.ThrowsAsync<ModelCallException>(() => client.GetResponseAsync("写", cancellationToken: Token));
        Assert.Equal(TimeSpan.FromSeconds(120), fixture.Failover.Resting("relay"));
        ScriptedFailoverClient other = new("结构首选");
        using PurposeFailoverChatClient structured = new(ModelPurpose.Structured, other, null, fixture.Failover, "relay");
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        stop.CancelAfter(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => structured.GetResponseAsync("写", cancellationToken: stop.Token));
        Assert.Equal(0, other.Calls);
        fixture.Failover.PrimaryRecovered(ModelPurpose.Structured, "relay");
        Assert.Equal(TimeSpan.FromSeconds(120), fixture.Failover.Resting("relay"));
    }

    [Fact]
    public void ATimeoutCountsAsAnOutageAndABadRequestDoesNot()
    {
        Assert.True(ModelFailover.IsTransient(new HttpRequestException("连不上")));
        Assert.True(ModelFailover.IsTransient(new TaskCanceledException("超时")));
        Assert.True(ModelFailover.IsTransient(
            new InvalidOperationException("外层", new HttpRequestException("里层"))));
        Assert.True(ModelFailover.IsTransient(
            new HttpRequestException("限流", null, HttpStatusCode.TooManyRequests)));
        Assert.False(ModelFailover.IsTransient(
            new HttpRequestException("密钥被拒", null, HttpStatusCode.Unauthorized)));
        Assert.False(ModelFailover.IsTransient(new InvalidOperationException("参数不对")));
        Assert.True(ModelFailover.IsTransient(new ClientResultException("限流")));
        Assert.True(ModelFailover.IsTransient(
            new InvalidOperationException("外层", new ClientResultException("网关超时"))));
    }

    [Fact]
    public async Task TheFactoryHandsOutOneClientThatAlreadyKnowsBothModels()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        ModelsOptions options = fixture.Options.Current;

        options.Models.Add(new ModelRow
        {
            ProviderKey = "deepseek",
            Id = "deepseek-v4-air",
            Kind = ModelKind.Chat,
            IsEnabled = true,
            Context = 200_000,
            MaxOutput = 8_192
        });

        options.Assignments =
        [
            new ModelAssignment
            {
                Purpose = ModelPurpose.Chat,
                Primary = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
                Fallback = new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-air" }
            }
        ];

        await fixture.Options.SaveAsync(options);

        ModelClientFactory factory = ModelsFactoryTests.Factory(fixture);

        Assert.True(factory.TryCreateFor(ModelPurpose.Chat, out IChatClient? client, out ModelProfile? profile));

        using IChatClient held = client;

        Assert.Equal("deepseek-v4-pro", profile!.Id);
        Assert.NotNull(client.GetService(typeof(PurposeFailoverChatClient)));
        Assert.Equal(2, fixture.Http.StreamingCreated);
    }

    private sealed class Fixture
    {
        public Fixture()
            : this(TimeSpan.Zero)
        {
        }

        public Fixture(TimeSpan throttleCooldown)
        {
            Clock = new FixedClock();
            Notifier = new RecordingNotifier();
            Failover = new ModelFailover(Clock, Notifier, new RecordingLogger<ModelFailover>())
            {
                RetryDelay = TimeSpan.Zero,
                ThrottleCooldown = throttleCooldown
            };
        }

        public FixedClock Clock { get; }

        public RecordingNotifier Notifier { get; }

        public ModelFailover Failover { get; }
    }

    private sealed class RateLimitedResponse : PipelineResponse
    {
        public override int Status => (int)HttpStatusCode.TooManyRequests;

        public override string ReasonPhrase => "Too Many Requests";

        public override Stream? ContentStream { get; set; }

        public override BinaryData Content => BinaryData.FromString(string.Empty);

        protected override PipelineResponseHeaders HeadersCore { get; } = new EmptyHeaders();

        public override BinaryData BufferContent(CancellationToken cancellationToken = default)
        {
            return Content;
        }

        public override ValueTask<BinaryData> BufferContentAsync(CancellationToken cancellationToken = default)
        {
            return ValueTask.FromResult(Content);
        }

        public override void Dispose()
        {
        }

        private sealed class EmptyHeaders : PipelineResponseHeaders
        {
            public override IEnumerator<KeyValuePair<string, string>> GetEnumerator()
            {
                return Enumerable.Empty<KeyValuePair<string, string>>().GetEnumerator();
            }

            public override bool TryGetValue(string name, out string? value)
            {
                value = null;

                return false;
            }

            public override bool TryGetValues(string name, out IEnumerable<string>? values)
            {
                values = null;

                return false;
            }
        }
    }

    private sealed class HalfWayClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "开头")));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();

            yield return new ChatResponseUpdate(ChatRole.Assistant, "开头");

            throw new HttpRequestException("中途断流", null, HttpStatusCode.BadGateway);
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class ToolCallingClient : IChatClient
    {
        private readonly string _tool;

        public ToolCallingClient(string tool)
        {
            _tool = tool;
        }

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new ChatResponse(
                new ChatMessage(ChatRole.Assistant, [new FunctionCallContent("call-1", _tool)])));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();

            yield return new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call-1", _tool)]);
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class StubEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        private readonly Exception? _failure;

        public StubEmbeddingGenerator(Exception? failure)
        {
            _failure = failure;
        }

        public int Calls { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            Calls++;

            if (_failure is not null)
            {
                return Task.FromException<GeneratedEmbeddings<Embedding<float>>>(_failure);
            }

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                [new Embedding<float>(new float[] { 0.1f, 0.2f })]));
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }

    private sealed class StubImageClient : IImageClient
    {
        private readonly Exception? _failure;

        public StubImageClient(Exception? failure)
        {
            _failure = failure;
        }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<ImageResult>> DrawAsync(
            ImageRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;

            if (_failure is not null)
            {
                return Task.FromException<IReadOnlyList<ImageResult>>(_failure);
            }

            return Task.FromResult<IReadOnlyList<ImageResult>>(
                [new ImageResult("image/png", ReadOnlyMemory<byte>.Empty, "https://example.com/a.png")]);
        }
    }

    private sealed class StubRerankClient : IRerankClient
    {
        private readonly Exception? _failure;

        public StubRerankClient(Exception? failure)
        {
            _failure = failure;
        }

        public int Calls { get; private set; }

        public Task<IReadOnlyList<RerankMatch>> RankAsync(
            RerankRequest request,
            CancellationToken cancellationToken)
        {
            Calls++;

            if (_failure is not null)
            {
                return Task.FromException<IReadOnlyList<RerankMatch>>(_failure);
            }

            return Task.FromResult<IReadOnlyList<RerankMatch>>([new RerankMatch(0, 0.9d)]);
        }
    }
}
