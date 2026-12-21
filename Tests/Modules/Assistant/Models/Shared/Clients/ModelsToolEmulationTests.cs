using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsToolEmulationTests
{
    [Fact]
    public void PromptCountingKeepsEveryUtf16WhitespaceDecisionAndSeesMutatedText()
    {
        string all = new(Enumerable.Range(char.MinValue, char.MaxValue + 1).Select(value => (char)value).ToArray());
        ChatMessage message = new(ChatRole.User, all);

        Assert.Equal(all.LongCount(letter => !char.IsWhiteSpace(letter)), PromptDrops.Sent([message], null));
        Assert.Equal(all.LongCount(letter => !char.IsWhiteSpace(letter)), PromptDrops.Sent([], new ChatOptions { Instructions = all }));

        message.Contents.OfType<TextContent>().Single().Text = "新 \t\n\u3000正文😀";
        Assert.Equal(5, PromptDrops.Sent([message], null));
    }

    [Fact(Explicit = true)]
    public void ReportPromptCharacterCounting()
    {
        string body = string.Concat(Enumerable.Repeat("完整中文上下文 \t\n\u3000😀", 20000));
        ChatMessage message = new(ChatRole.User, body);
        global::TY.Tests.Framework.Common.ProbeReport report = new("请求字数统计");

        for (int round = 0; round < report.Repeat + 3; round++)
        {
            report.Warming = round < 3;
            long before = report.Measure("B14 原逐字符统计", () =>
            {
                long count = 0;

                foreach (char letter in body)
                {
                    if (!char.IsWhiteSpace(letter))
                    {
                        count++;
                    }
                }

                return count;
            });
            long after = report.Measure("B14 当前逐字符统计", () => PromptDrops.Sent([message], null));
            Assert.Equal(before, after);
            report.Output("B14 字数", after.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ModelLearningScope Scope => ModelLearningScope.Legacy("provider", "model");

    private static ChatOptions Asked()
    {
        return new ChatOptions
        {
            Tools = [AIFunctionFactory.Create((string url) => "正文", "web_fetch", "抓网页")]
        };
    }

    [Fact]
    public async Task AnEndpointThatCallsTheProbeToolKeepsTheNativePathForever()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Calls("tianyan_probe");
        inner.Calls("web_fetch");

        using IChatClient client = Client(fixture, inner);

        ChatResponse response = await client.GetResponseAsync("抓这个", Asked(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsVerified);
        Assert.False(fixture.Learning.Find(Scope).ToolsRejected);

        Assert.NotNull(inner.Seen[^1]!.Tools);
        Assert.Equal(2, inner.Seen.Count);

        Assert.IsType<FunctionCallContent>(
            Assert.Single(response.Messages.SelectMany(message => message.Contents)));

        await client.GetResponseAsync("再抓", Asked(), Token);

        Assert.Equal(3, inner.Seen.Count);
    }

    [Fact]
    public async Task AnEndpointThatSilentlyDropsToolsIsCaughtAndSwitchedToTheTextProtocol()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Speaks("我没法调用工具");
        inner.Speaks("<tool_call>{\"name\":\"web_fetch\",\"arguments\":{\"url\":\"http://a.test/\"}}</tool_call>");

        using IChatClient client = Client(fixture, inner);

        ChatResponse response = await client.GetResponseAsync("抓这个", Asked(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);

        FunctionCallContent call = Assert.IsType<FunctionCallContent>(
            Assert.Single(response.Messages.SelectMany(message => message.Contents)));

        Assert.Equal("web_fetch", call.Name);
        Assert.Equal("http://a.test/", Assert.IsType<JsonElement>(call.Arguments!["url"]).GetString());

        ChatOptions sent = inner.Seen[^1]!;

        Assert.Null(sent.Tools);
        Assert.Contains(ToolMarkup.ToolsOpen, inner.Prompts[^1], StringComparison.Ordinal);
        Assert.Contains("web_fetch", inner.Prompts[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEndpointThatRefusesToolsOutrightLandsOnTheTextProtocolToo()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Fails(new InvalidOperationException("model does not support tools"));
        inner.Speaks("<tool_call>{\"name\":\"web_fetch\",\"arguments\":{\"url\":\"http://a.test/\"}}</tool_call>");

        using IChatClient client = Client(fixture, inner);

        ChatResponse response = await client.GetResponseAsync("抓这个", Asked(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.IsType<FunctionCallContent>(
            Assert.Single(response.Messages.SelectMany(message => message.Contents)));
    }

    [Fact]
    public async Task ARejectionRaisedOnTheRealCallIsRecoveredInTheSameRound()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Fails(new TimeoutException("网络抖了一下"));
        inner.Fails(new InvalidOperationException("function calling is not supported"));
        inner.Speaks("<tool_call>{\"name\":\"web_fetch\",\"arguments\":{\"url\":\"http://a.test/\"}}</tool_call>");

        using IChatClient client = Client(fixture, inner);

        ChatResponse response = await client.GetResponseAsync("抓这个", Asked(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.IsType<FunctionCallContent>(
            Assert.Single(response.Messages.SelectMany(message => message.Contents)));
    }

    [Fact]
    public async Task AProbeThatCannotConcludeDoesNotStickAndIsRetriedLater()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Fails(new TimeoutException("端点挂了"));
        inner.Speaks("先答一句");
        inner.Calls("tianyan_probe");
        inner.Calls("web_fetch");

        using IChatClient client = Client(fixture, inner);

        await client.GetResponseAsync("抓这个", Asked(), Token);

        Assert.False(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.False(fixture.Learning.Find(Scope).ToolsVerified);

        await client.GetResponseAsync("再抓", Asked(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsVerified);
    }

    [Fact]
    public async Task ARequestWithoutToolsIsNeverProbed()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new();

        inner.Speaks("起个标题");

        using IChatClient client = Client(fixture, inner);

        await client.GetResponseAsync("给这段起个标题", cancellationToken: Token);

        Assert.Single(inner.Seen);
        Assert.False(fixture.Learning.Find(Scope).ToolsVerified);
    }

    [Fact]
    public async Task OnlyOneProbeGoesOutWhenManyRequestsStartTogether()
    {
        using ModelsFixture fixture = new();

        ScriptedToolClient inner = new() { Gate = new TaskCompletionSource() };

        inner.Calls("tianyan_probe");

        for (int index = 0; index < 4; index++)
        {
            inner.Calls("web_fetch");
        }

        using IChatClient client = Client(fixture, inner);

        Task<ChatResponse>[] racing =
        [
            .. Enumerable.Range(0, 4).Select(_ => client.GetResponseAsync("抓这个", Asked(), Token))
        ];

        inner.Gate.SetResult();

        await Task.WhenAll(racing);

        Assert.Equal(1, inner.Probes);
    }

    [Fact]
    public async Task TheEmulatedStreamSplitsNarrationFromTheCall()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.LearnAsync(Scope, RejectedCapability.Tools);

        ScriptedToolClient inner = new();

        inner.Streams("我先抓一下。", "<tool_call>{\"name\":\"web", "_fetch\",\"arguments\":{}}</tool_call>");

        using IChatClient client = Client(fixture, inner);

        List<ChatResponseUpdate> updates = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("抓这个", Asked(), Token))
        {
            updates.Add(update);
        }

        List<AIContent> contents = [.. updates.SelectMany(update => update.Contents)];

        Assert.Equal("我先抓一下。", Assert.Single(contents.OfType<TextContent>()).Text);
        Assert.Equal("web_fetch", Assert.Single(contents.OfType<FunctionCallContent>()).Name);
    }

    [Fact]
    public async Task AnEmulatedScopeFoldsTheSystemPromptIntoTheUserTurn()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.LearnAsync(Scope, RejectedCapability.Tools);

        ScriptedToolClient inner = new();

        inner.Speaks("好");

        using IChatClient client = Client(fixture, inner);

        ChatOptions asked = Asked();

        asked.Instructions = "你是天衍";

        await client.GetResponseAsync([new ChatMessage(ChatRole.User, "你好")], asked, Token);

        Assert.Null(inner.Seen[^1]!.Instructions);
        Assert.Contains("你是天衍", inner.Prompts[^1], StringComparison.Ordinal);
        Assert.DoesNotContain(inner.Roles[^1], role => role == ChatRole.System);
    }

    [Fact]
    public async Task AnApprovalGatedToolSurvivesTheTextProtocolRoundTrip()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.LearnAsync(Scope, RejectedCapability.Tools);

        ScriptedToolClient inner = new();

        inner.Speaks("<tool_call>{\"name\":\"FetchSource\",\"arguments\":{\"url\":\"http://a.test/\"}}</tool_call>");
        inner.Speaks("抓到了");

        List<string> fetched = [];

        AIFunction fetch = AIFunctionFactory.Create(
            (string url) =>
            {
                fetched.Add(url);

                return "原文正文";
            },
            "FetchSource",
            "抓取原文");

        using IChatClient client = new FunctionInvokingChatClient(Client(fixture, inner));

        ChatOptions options = new() { Tools = [new ApprovalRequiredAIFunction(fetch)] };

        List<ChatMessage> history = [new(ChatRole.User, "拆这本书")];

        ChatResponse asked = await client.GetStreamingResponseAsync(history, options, Token).ToChatResponseAsync(Token);

        ToolApprovalRequestContent pending = Assert.Single(
            asked.Messages.SelectMany(message => message.Contents).OfType<ToolApprovalRequestContent>());

        Assert.Empty(fetched);

        history.AddRange(asked.Messages);
        history.Add(new ChatMessage(ChatRole.User, [pending.CreateResponse(true)]));

        ChatResponse answered = await client.GetStreamingResponseAsync(history, options, Token).ToChatResponseAsync(Token);

        Assert.Equal("http://a.test/", Assert.Single(fetched));
        Assert.Contains("抓到了", answered.Text, StringComparison.Ordinal);
        Assert.Contains(ToolMarkupReader.ResponseOpen, inner.Prompts[^1], StringComparison.Ordinal);
        Assert.Contains("原文正文", inner.Prompts[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task ClearingTheCacheMakesEveryModelProbeAgain()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");
        await fixture.Learning.LearnAsync("deepseek", "deepseek-v4-pro", RejectedCapability.Tools);

        Assert.True(fixture.Learning.Find("deepseek", "deepseek-v4-pro").ToolsRejected);

        await new CacheCleaner(fixture.Paths, new RecordingLogger<CacheCleaner>()).CleanAsync(token: Token);

        Assert.False(File.Exists(fixture.Learning.FilePath));

        Assert.True(ModelsFactoryTests.Factory(fixture).TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        client.Dispose();

        Assert.False(fixture.Learning.Find("deepseek", "deepseek-v4-pro").ToolsRejected);
    }

    private const string Called = "<tool_call>{\"name\":\"web_fetch\",\"arguments\":{\"url\":\"http://a.test/\"}}</tool_call>";

    private static ChatOptions Heavy()
    {
        ChatOptions options = Asked();

        options.Instructions = string.Concat(Enumerable.Repeat("你是天衍，一个中文小说创作助手，按域规则拆书与写作。", 200));

        return options;
    }

    [Fact]
    public async Task ARotatedChannelThatDropsThePromptIsCaughtFromTheUsageAndRedoneUnseen()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Speaks("我无法直接访问您提供的网址", input: 22);
        inner.Speaks(Called);

        using IChatClient client = Client(fixture, inner);

        ChatResponse response = await client.GetResponseAsync("拆分这个", Heavy(), Token);

        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.DoesNotContain("无法直接访问", response.Text, StringComparison.Ordinal);
        Assert.Equal("web_fetch", Assert.Single(
            response.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>()).Name);
        Assert.Null(inner.Seen[^1]!.Tools);
    }

    [Fact]
    public async Task AStreamThatReportsUsageUpFrontIsRedoneBeforeTheUserSeesIt()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Reports(22, first: true, "我无法直接访问", "您提供的网址");
        inner.Streams(Called);

        using IChatClient client = Client(fixture, inner);

        List<ChatResponseUpdate> updates = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("拆分这个", Heavy(), Token))
        {
            updates.Add(update);
        }

        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.DoesNotContain(updates, update => update.Text.Contains("无法直接访问", StringComparison.Ordinal));
        Assert.Single(updates.SelectMany(update => update.Contents).OfType<FunctionCallContent>());
    }

    [Fact]
    public async Task AStreamThatReportsUsageOnlyAtTheEndIsCaughtForTheNextTurn()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Reports(22, first: false, "我无法直接访问您提供的网址");
        inner.Streams(Called);

        using IChatClient client = Client(fixture, inner);

        string shown = string.Empty;

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("拆分这个", Heavy(), Token))
        {
            shown += update.Text;
        }

        Assert.Contains("无法直接访问", shown, StringComparison.Ordinal);
        Assert.True(fixture.Learning.Find(Scope).ToolsRejected);

        List<ChatResponseUpdate> next = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("再拆一次", Heavy(), Token))
        {
            next.Add(update);
        }

        Assert.Null(inner.Seen[^1]!.Tools);
        Assert.Single(next.SelectMany(update => update.Contents).OfType<FunctionCallContent>());
    }

    [Fact]
    public async Task AnHonestChannelThatCountsTheWholePromptIsLeftAlone()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Speaks("好", input: 20000);

        using IChatClient client = Client(fixture, inner);

        await client.GetResponseAsync("拆分这个", Heavy(), Token);

        Assert.False(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.Single(inner.Seen);
    }

    [Fact]
    public async Task AnOfficialEndpointIsNeverJudgedByItsUsage()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Speaks("好", input: 22);

        using IChatClient client = Client(fixture, inner, watch: false);

        await client.GetResponseAsync("拆分这个", Heavy(), Token);

        Assert.False(fixture.Learning.Find(Scope).ToolsRejected);
        Assert.Single(inner.Seen);
    }

    [Fact]
    public async Task ASmallRequestIsNeverJudgedBecauseTheGapCannotBeTold()
    {
        using ModelsFixture fixture = new();

        await fixture.Learning.VerifyToolsAsync(Scope);

        ScriptedToolClient inner = new();

        inner.Speaks("好", input: 1);

        using IChatClient client = Client(fixture, inner);

        await client.GetResponseAsync("拆分这个", Asked(), Token);

        Assert.False(fixture.Learning.Find(Scope).ToolsRejected);
    }

    [Fact]
    public void CachedTokensCountTowardWhatTheProviderSaw()
    {
        Assert.Equal(30022, PromptDrops.Reported(new UsageDetails { InputTokenCount = 22, CachedInputTokenCount = 30000 }));
        Assert.Equal(30022, PromptDrops.Reported(new UsageDetails
        {
            InputTokenCount = 22,
            AdditionalCounts = new AdditionalPropertiesDictionary<long> { ["CacheReadInputTokens"] = 30000 }
        }));
        Assert.Null(PromptDrops.Reported(new UsageDetails { OutputTokenCount = 9 }));
        Assert.False(PromptDrops.Dropped(30022, 40000));
        Assert.True(PromptDrops.Dropped(22, 40000));
    }

    [Fact]
    public async Task TheAnthropicBridgeSurfacesCacheReadsSoACachedPromptIsNotMistakenForADrop()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = """
         {"id":"msg_1","type":"message","role":"assistant","model":"m",
          "content":[{"type":"text","text":"好"}],"stop_reason":"end_turn",
          "usage":{"input_tokens":22,"output_tokens":1,"cache_read_input_tokens":30000,"cache_creation_input_tokens":0}}
         """;

        global::TY.Services.Modules.Assistant.Models.AnthropicChatSource source = new(
            fixture.Learning,
            new RecordingLogger<global::TY.Services.Modules.Assistant.Models.AnthropicChatSource>());

        using IChatClient client = source.CreateChat(
            new ModelEndpoint("relay", ModelProtocols.Anthropic, "https://relay.example.com", "k", "claude-opus-4-8"),
            fixture.Http.Create());

        ChatResponse response = await client.GetResponseAsync("好", cancellationToken: Token);

        Assert.True(PromptDrops.Reported(response.Usage) >= 30000);
    }

    [Fact]
    public async Task TheFactoryWatchesARelayAndCatchesItsDropEndToEnd()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync(ModelsFixture.CustomKey, "relay-model", ModelProtocols.OpenAI, "https://relay.example.com/v1");

        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion(
            "\"content\":null,\"tool_calls\":[{\"id\":\"call_p\",\"type\":\"function\",\"function\":{\"name\":\"tianyan_probe\",\"arguments\":\"{}\"}}]",
            50)));
        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion("\"content\":\"我无法直接访问您提供的网址\"", 22)));
        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion(
            "\"content\":\"<tool_call>{\\\"name\\\":\\\"web_fetch\\\",\\\"arguments\\\":{\\\"url\\\":\\\"http://a.test/\\\"}}</tool_call>\"",
            40)));
        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion("\"content\":\"拆好了\"", 40)));

        Assert.True(ModelsFactoryTests.Factory(fixture).TryCreate(
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = "relay-model" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        List<string> fetched = [];
        ChatOptions options = Heavy();

        options.Tools = [AIFunctionFactory.Create((string url) =>
        {
            fetched.Add(url);

            return "正文";
        }, "web_fetch", "抓网页")];

        ChatResponse response = await built.GetResponseAsync("拆分这个", options, Token);

        Assert.Equal("http://a.test/", Assert.Single(fetched));
        Assert.Contains("拆好了", response.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("无法直接访问", response.Text, StringComparison.Ordinal);
        Assert.True(fixture.Learning.Find(ModelsFixture.CustomKey, "relay-model").ToolsRejected);
    }

    [Fact]
    public async Task TheFactoryLeavesAnOfficialEndpointAloneEvenWhenItsUsageLooksSmall()
    {
        using ModelsFixture fixture = new();

        await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion(
            "\"content\":null,\"tool_calls\":[{\"id\":\"call_p\",\"type\":\"function\",\"function\":{\"name\":\"tianyan_probe\",\"arguments\":\"{}\"}}]",
            50)));
        fixture.Http.Responses.Enqueue((System.Net.HttpStatusCode.OK, Completion("\"content\":\"好\"", 22)));

        Assert.True(ModelsFactoryTests.Factory(fixture).TryCreate(
            new ModelReference { ProviderKey = "deepseek", ModelId = "deepseek-v4-pro" },
            out IChatClient? client,
            out _));

        using IChatClient built = client;

        await built.GetResponseAsync("拆分这个", Heavy(), Token);

        Assert.False(fixture.Learning.Find("deepseek", "deepseek-v4-pro").ToolsRejected);
        Assert.Equal(2, fixture.Http.Bodies.Count);
    }

    private static string Completion(string message, int prompt)
    {
        return "{\"id\":\"c\",\"object\":\"chat.completion\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"message\":{\"role\":\"assistant\","
            + message
            + "},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":"
            + prompt
            + ",\"completion_tokens\":5,\"total_tokens\":"
            + (prompt + 5)
            + "}}";
    }

    private static IChatClient Client(ModelsFixture fixture, IChatClient inner, bool watch = true)
    {
        return new ToolEmulationChatClient(
            inner,
            fixture.Learning,
            Scope,
            new ToolProbes(TimeSpan.FromSeconds(5)),
            watch,
            new RecordingLogger<ToolEmulationChatClient>());
    }
}

public sealed class ScriptedToolClient : IChatClient
{
    private readonly Queue<Func<ChatResponse>> _turns = new();

    private readonly Queue<List<ChatResponseUpdate>> _streams = new();

    public List<ChatOptions?> Seen { get; } = [];

    public List<string> Prompts { get; } = [];

    public List<List<ChatRole>> Roles { get; } = [];

    public int Probes { get; private set; }

    public TaskCompletionSource? Gate { get; init; }

    public void Calls(string name)
    {
        _turns.Enqueue(() => new ChatResponse(new ChatMessage(
            ChatRole.Assistant,
            [new FunctionCallContent("call_" + Guid.NewGuid().ToString("N")[..8], name, new Dictionary<string, object?>())])));
    }

    public void Speaks(string text, long? input = null)
    {
        _turns.Enqueue(() => new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
        {
            Usage = input is null ? null : new UsageDetails { InputTokenCount = input }
        });
    }

    public void Fails(Exception failure)
    {
        _turns.Enqueue(() => throw failure);
    }

    public void Streams(params string[] deltas)
    {
        _streams.Enqueue([.. deltas.Select(Delta)]);
    }

    public void Reports(long input, bool first, params string[] deltas)
    {
        ChatResponseUpdate usage = new(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = input })])
        {
            MessageId = "m1"
        };

        List<ChatResponseUpdate> updates = [.. deltas.Select(Delta)];

        if (first)
        {
            updates[0].Contents.Add(usage.Contents[0]);
        }
        else
        {
            updates.Add(usage);
        }

        _streams.Enqueue(updates);
    }

    private static ChatResponseUpdate Delta(string delta)
    {
        return new ChatResponseUpdate(ChatRole.Assistant, delta) { MessageId = "m1" };
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        Record(messages, options);

        if (Gate is not null)
        {
            await Gate.Task.WaitAsync(cancellationToken);
        }

        return _turns.Count > 0
            ? _turns.Dequeue()()
            : new ChatResponse(new ChatMessage(ChatRole.Assistant, "没剧本了"));
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        Record(messages, options);

        if (_streams.Count == 0)
        {
            ChatResponse response = _turns.Count > 0
                ? _turns.Dequeue()()
                : new ChatResponse(new ChatMessage(ChatRole.Assistant, "没剧本了"));

            foreach (ChatResponseUpdate update in response.ToChatResponseUpdates())
            {
                await Task.Yield();

                yield return update;
            }

            yield break;
        }

        foreach (ChatResponseUpdate update in _streams.Dequeue())
        {
            await Task.Yield();

            yield return update;
        }
    }

    private void Record(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        List<ChatMessage> carried = [.. messages];

        Seen.Add(options);
        Prompts.Add(string.Join("\n", carried.Select(message => message.Text)));
        Roles.Add([.. carried.Select(message => message.Role)]);

        if (options?.Tools?.Any(tool => tool.Name == ToolEmulationChatClient.ProbeTool) == true)
        {
            Probes++;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        return serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;
    }

    public void Dispose()
    {
    }
}
