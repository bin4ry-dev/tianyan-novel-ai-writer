using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Platform.Network;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public sealed class ModelsRetryEvidenceTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(400, 1)]
    [InlineData(401, 1)]
    [InlineData(403, 1)]
    [InlineData(404, 1)]
    [InlineData(422, 1)]
    [InlineData(429, 3)]
    [InlineData(500, 9)]
    [InlineData(503, 9)]
    public async Task ActualSdkTransportAndModelRetriesRespectHttpStatus(int status, int calls)
    {
        using ModelsFixture fixture = new();
        FailingTransport transport = new((HttpStatusCode)status);
        using HttpClient http = new(new RetryHandler(2, RetryBackoff.Fixed, 0, NullLogger.Instance) { InnerHandler = transport });
        IChatClient sdk = new OpenAIChatSource(NullLogger<OpenAIChatSource>.Instance).CreateChat(
            new ModelEndpoint("probe", ModelProtocols.OpenAI, "https://example.invalid/v1", string.Empty, "test"),
            http);
        using PurposeFailoverChatClient client = new(ModelPurpose.Chat, sdk, null, fixture.Failover);
        Exception? failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("完整输入", cancellationToken: Token))
            {
                Assert.Fail("错误响应不应产出流式内容");
            }
        });
        Assert.NotNull(failure);
        Assert.Equal(calls, transport.Calls);
        Assert.All(transport.Bodies, body => Assert.Equal(transport.Bodies[0], body));
        Assert.Equal(status == 429 ? 0 : 1, fixture.Failover.CooldownStep(ModelPurpose.Chat));
        Assert.Equal(TimeSpan.FromSeconds(status == 429 ? 20 : 900), fixture.Failover.Pending(ModelPurpose.Chat));
        output.WriteLine($"B8 HTTP {status}：传输 {transport.Calls} 次，冷却 {fixture.Failover.Pending(ModelPurpose.Chat).TotalSeconds} 秒。外层页面重试另由既有完整场景验证。");
    }

    [Theory]
    [InlineData("text")]
    [InlineData("reasoning")]
    [InlineData("tool")]
    public async Task AnyDeliveredUpdateCommitsTheStreamAndPreventsFailoverReplay(string kind)
    {
        using ModelsFixture fixture = new();
        PartialClient primary = new(kind);
        ScriptedFailoverClient fallback = new("备选");
        using PurposeFailoverChatClient client = new(ModelPurpose.Chat, primary, fallback, fixture.Failover);
        List<ChatResponseUpdate> updates = [];
        Exception? failure = await Record.ExceptionAsync(async () =>
        {
            await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync("完整输入", cancellationToken: Token))
            {
                updates.Add(update);
            }
        });
        Assert.NotNull(failure);
        Assert.Single(updates);
        Assert.Equal(1, primary.Calls);
        Assert.Equal(0, fallback.Calls);
        Assert.Same(primary.Update, updates[0]);
        output.WriteLine($"B8 已交付{kind}后断流：首选1次、备选0次。");
    }

    private sealed class FailingTransport(HttpStatusCode status) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public List<byte[]> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            Bodies.Add(await request.Content!.ReadAsByteArrayAsync(token));

            return new HttpResponseMessage(status) { Content = new StringContent("{\"error\":{\"message\":\"合成错误\",\"type\":\"server_error\"}}") };
        }
    }

    private sealed class PartialClient : IChatClient
    {
        public PartialClient(string kind)
        {
            AIContent content = kind switch
            {
                "reasoning" => new TextReasoningContent("完整思考"),
                "tool" => new FunctionCallContent("call-1", "tool", new Dictionary<string, object?> { ["value"] = "完整参数" }),
                _ => new TextContent("部分正文")
            };
            Update = new ChatResponseUpdate(ChatRole.Assistant, [content]);
        }

        public ChatResponseUpdate Update { get; }

        public int Calls { get; private set; }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            yield return Update;
            await Task.Yield();
            throw new HttpRequestException("合成断流", null, HttpStatusCode.ServiceUnavailable);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
