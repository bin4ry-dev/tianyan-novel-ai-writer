using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public sealed class AgentOwnershipTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("release")]
    [InlineData("single")]
    [InlineData("forget")]
    [InlineData("replace")]
    public async Task EveryRemovalReturnsBothOwnedClientsExactlyOnce(string action)
    {
        using AgentsFixture fixture = new();
        List<Tracked> clients = Track(fixture);
        AgentHandle first = (await fixture.Group.MainAsync(Ask("one"), Token))!;
        await fixture.Group.SaveAsync(first, Token);
        Assert.Equal(2, clients.Count);

        if (action == "release")
        {
            fixture.Group.Release("Work-0001");
        }

        if (action == "single")
        {
            fixture.Group.Release("Work-0001", "one");
        }

        if (action == "forget")
        {
            fixture.Group.Forget();
        }

        if (action == "replace")
        {
            fixture.Clients.Revision++;
            await fixture.Group.MainAsync(Ask("one"), Token);
        }

        Assert.All(clients.Take(2), client => Assert.Equal(1, client.Disposals));
        fixture.Group.Forget();
        fixture.Group.Forget();
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task RetiredClientsWaitForTheLastWorkLeaseWhileNewHandlesStayUsable()
    {
        using AgentsFixture fixture = new();
        List<Tracked> clients = Track(fixture);
        AgentHandle old = (await fixture.Group.MainAsync(Ask("one"), Token))!;
        await fixture.Group.SaveAsync(old, Token);

        using (fixture.Group.Hold("Work-0001"))
        {
            fixture.Clients.Revision++;
            await fixture.Group.MainAsync(Ask("one"), Token);
            Assert.All(clients, client => Assert.Equal(0, client.Disposals));
        }

        Assert.All(clients.Take(2), client => Assert.Equal(1, client.Disposals));
        Assert.All(clients.Skip(2), client => Assert.Equal(0, client.Disposals));
        fixture.Group.Forget();
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task CancellingConstructionReleasesClientsThatNeverReachedTheCache()
    {
        using AgentsFixture fixture = new();
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        List<Tracked> clients = Track(fixture, count =>
        {
            if (count == 2)
            {
                stop.Cancel();
            }
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Group.MainAsync(Ask("cancelled"), stop.Token).AsTask());
        Assert.Equal(0, fixture.Group.CachedHandles);
        Assert.Equal(2, clients.Count);
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task ClearingDuringConstructionCannotPublishTheOldGeneration()
    {
        using ManualResetEventSlim entered = new();
        using ManualResetEventSlim release = new();
        using AgentsFixture fixture = new(entered, release);
        List<Tracked> clients = Track(fixture);
        Task<AgentHandle?> pending = fixture.Group.MainAsync(Ask("late"), Token).AsTask();

        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5), Token));
            fixture.Group.Forget();
        }
        finally
        {
            release.Set();
        }

        await pending;
        Assert.Equal(0, fixture.Group.CachedHandles);
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task TwentySavedSessionsEvictOnlySafeHandlesAndReturnAllResourcesWhenReleased()
    {
        using AgentsFixture fixture = new();
        List<Tracked> clients = Track(fixture);

        for (int index = 0; index < 20; index++)
        {
            AgentHandle handle = (await fixture.Group.MainAsync(Ask("session-" + index), Token))!;
            await fixture.Group.SaveAsync(handle, Token);
        }

        Assert.Equal(17, fixture.Group.CachedHandles);
        Assert.Equal(40, clients.Count);
        Assert.Equal(6, clients.Sum(client => client.Disposals));
        fixture.Group.Release("Work-0001");
        Assert.Equal(0, fixture.Group.CachedHandles);
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task RealFactoryPipelinesReturnTheirHttpClientsAfterEvictionAndClose()
    {
        using global::TY.Tests.Modules.Assistant.Models.ModelsFixture models = new();
        await models.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        var options = models.Options.Current;
        options.Providers[0].ConcurrencyLimit = 1;
        await models.Options.SaveAsync(options);
        var factory = global::TY.Tests.Modules.Assistant.Models.ModelsFactoryTests.Factory(models);
        using AgentsFixture fixture = new(factory);

        for (int index = 0; index < 20; index++)
        {
            AgentHandle handle = (await fixture.Group.MainAsync(Ask("real-" + index), Token))!;
            await fixture.Group.SaveAsync(handle, Token);
        }

        Assert.Equal(17, fixture.Group.CachedHandles);
        Assert.Equal(40, models.Http.StreamingCreated);
        Assert.Equal(6, models.Http.Disposed);
        Assert.Equal(1, LimiterGroups(factory));
        await fixture.Group.CloseAsync(Token);
        Assert.Equal(40, models.Http.Disposed);
        Assert.Equal(0, LimiterGroups(factory));
        Assert.Empty(models.Http.Requests);
        Assert.Throws<ObjectDisposedException>(() => fixture.Group.Hold("Work-0001"));
    }

    [Fact]
    public async Task ClosingWaitsForAnActiveLeaseAndDisposesEvenUnsavedHandles()
    {
        using AgentsFixture fixture = new();
        List<Tracked> clients = Track(fixture);
        await fixture.Group.MainAsync(Ask("unsaved"), Token);
        IDisposable hold = fixture.Group.Hold("Work-0001");
        Task closing = fixture.Group.CloseAsync(Token);

        try
        {
            Assert.False(closing.IsCompleted);
            Assert.All(clients, client => Assert.Equal(0, client.Disposals));
        }
        finally
        {
            hold.Dispose();
        }

        await closing.WaitAsync(TimeSpan.FromSeconds(5), Token);
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
        fixture.Group.Dispose();
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task FailedDisposalStillReleasesTheOtherPipeline()
    {
        using AgentsFixture fixture = new();
        List<Tracked> clients = Track(fixture);
        await fixture.Group.MainAsync(Ask("failure"), Token);
        clients[1].Fails = true;
        fixture.Group.Forget();
        Assert.All(clients, client => Assert.Equal(1, client.Disposals));
    }

    [Fact]
    public async Task ReplacingAHandleDuringARealRequestKeepsItsPipelineAliveUntilTheLeaseEnds()
    {
        using global::TY.Tests.Modules.Assistant.Models.ModelsFixture models = new();
        await models.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        models.Http.Body = "{\"id\":\"audit\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"deepseek-v4-pro\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\",\"content\":\"完整答复\"},\"finish_reason\":\"stop\"}]}";
        models.Http.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var factory = global::TY.Tests.Modules.Assistant.Models.ModelsFactoryTests.Factory(models);
        using AgentsFixture fixture = new(factory);
        IDisposable hold = fixture.Group.Hold("Work-0001");
        AgentHandle old = (await fixture.Group.MainAsync(Ask("request"), Token))!;
        Task<Microsoft.Agents.AI.AgentResponse> running = old.Agent.RunAsync("问一段", old.Session, cancellationToken: Token);

        try
        {
            await models.Http.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            ModelsOptions changed = models.Options.Current;
            changed.Providers[0].ConcurrencyLimit = changed.Providers[0].ConcurrencyLimit == 1 ? 2 : 1;
            await models.Options.SaveAsync(changed);
            AgentHandle current = (await fixture.Group.MainAsync(Ask("request"), Token))!;
            Assert.NotSame(old, current);
            Assert.Equal(0, models.Http.Disposed);
            models.Http.Gate.TrySetResult();
            Assert.Equal("完整答复", (await running.WaitAsync(TimeSpan.FromSeconds(5), Token)).Text);
            Assert.Equal(0, models.Http.Disposed);
        }
        finally
        {
            models.Http.Gate.TrySetResult();
            await running.WaitAsync(TimeSpan.FromSeconds(5), Token);
            hold.Dispose();
        }

        Assert.Equal(2, models.Http.Disposed);
        fixture.Group.Forget();
        Assert.Equal(models.Http.StreamingCreated, models.Http.Disposed);
        Assert.Equal(2, models.Http.Requests.Count);
        Assert.Contains(ToolEmulationChatClient.ProbeTool, models.Http.Bodies[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task EvictingTheLastHandleActuallyReleasesTheRetiredNetworkTransport()
    {
        using global::TY.Tests.Modules.Assistant.Models.ModelsFixture models = new();
        await models.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        using PipelineAccess network = new();
        var factory = global::TY.Tests.Modules.Assistant.Models.ModelsFactoryTests.Factory(models, http: network);
        using AgentsFixture fixture = new(factory);
        AgentHandle handle = (await fixture.Group.MainAsync(Ask("network"), Token))!;
        await fixture.Group.SaveAsync(handle, Token);
        network.Dispose();
        Assert.Equal(0, network.Transport.Disposals);
        fixture.Group.Release("Work-0001");
        Assert.Equal(1, network.Transport.Disposals);
        fixture.Group.Dispose();
        Assert.Equal(1, network.Transport.Disposals);
    }

    private sealed class PipelineAccess : IHttpAccess, IDisposable
    {
        private readonly object _pipeline;
        private readonly System.Reflection.MethodInfo _lease;
        private readonly System.Reflection.MethodInfo _retire;

        public RejectingTransport Transport { get; } = new();

        public PipelineAccess()
        {
            var constructor = typeof(global::TY.Framework.Platform.Network.NetworkClient).Assembly.GetTypes()
                .SelectMany(type => type.GetConstructors(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance))
                .Single(ctor => ctor.GetParameters().Select(parameter => parameter.ParameterType)
                    .SequenceEqual([typeof(System.Net.Http.HttpMessageHandler), typeof(TimeSpan), typeof(Version)]));
            _pipeline = constructor.Invoke([Transport, TimeSpan.FromSeconds(30), new Version(2, 0)]);
            _lease = _pipeline.GetType().GetMethods().Single(method => method.ReturnType == typeof(System.Net.Http.HttpMessageHandler) && method.GetParameters().Length == 0);
            _retire = _pipeline.GetType().GetMethods().Single(method => method.ReturnType == typeof(void) && method.GetParameters().Length == 0);
        }

        public System.Net.Http.HttpClient Create() => new((System.Net.Http.HttpMessageHandler)_lease.Invoke(_pipeline, null)!, true);

        public System.Net.Http.HttpClient CreateStreaming() => Create();

        public System.Net.Http.HttpClient CreateNonRedirecting() => Create();

        public System.Net.Http.HttpClient CreateTrusted() => Create();

        public void Dispose()
        {
            _retire.Invoke(_pipeline, null);
        }
    }

    private sealed class RejectingTransport : System.Net.Http.HttpMessageHandler
    {
        public int Disposals { get; private set; }

        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken token)
            => throw new InvalidOperationException("资源释放测试禁止发出网络请求");

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposals++;
            }

            base.Dispose(disposing);
        }
    }

    [Fact]
    public void ResourceDisposalFailureIsLoggedWithoutBlockingOtherResources()
    {
        global::TY.Tests.Framework.Common.RecordingLogger<AgentResources> log = new();
        using AgentResources resources = new(log);
        using ScriptedChatClient script = new();
        Tracked one = resources.Own(new Tracked(script));
        Tracked two = resources.Own(new Tracked(script) { Fails = true });
        resources.Dispose();
        resources.Dispose();
        Assert.Equal(1, one.Disposals);
        Assert.Equal(1, two.Disposals);
        Assert.Contains(log.Messages, message => message.Contains("释放失败", StringComparison.Ordinal));
    }

    private static int LimiterGroups(ModelClientFactory factory)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        object concurrency = typeof(ModelClientFactory).GetFields(flags).Single(field => field.FieldType == typeof(ModelConcurrency)).GetValue(factory)!;
        var limits = (System.Collections.IDictionary)typeof(ModelConcurrency).GetFields(flags)
            .Single(field => typeof(System.Collections.IDictionary).IsAssignableFrom(field.FieldType)).GetValue(concurrency)!;
        return limits.Count;
    }

    private static List<Tracked> Track(AgentsFixture fixture, Action<int>? created = null)
    {
        List<Tracked> clients = [];
        fixture.Clients.Wrap = inner =>
        {
            Tracked tracked = new(inner);
            clients.Add(tracked);
            created?.Invoke(clients.Count);

            return tracked;
        };

        return clients;
    }

    private static GenerationRequest Ask(string session) => new("Work-0001", session, new GenerationTurn.Message("问一段")) { OperationId = GenerationOperation.Create() };

    private sealed class Tracked(IChatClient inner) : DelegatingChatClient(inner)
    {
        public int Disposals { get; private set; }

        public bool Fails { get; set; }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Disposals++;
            }

            base.Dispose(disposing);

            if (disposing && Fails)
            {
                throw new InvalidOperationException("测试处置失败");
            }
        }
    }
}
