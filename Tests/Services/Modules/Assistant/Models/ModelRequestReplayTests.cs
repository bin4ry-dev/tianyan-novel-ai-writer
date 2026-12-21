using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Platform.Network;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Tests.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public sealed class ModelRequestReplayTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(ModelProtocols.OpenAI, false)]
    [InlineData(ModelProtocols.Responses, false)]
    [InlineData(ModelProtocols.Anthropic, false)]
    [InlineData(ModelProtocols.Gemini, false)]
    [InlineData(ModelProtocols.OpenAI, true)]
    [InlineData(ModelProtocols.Responses, true)]
    [InlineData(ModelProtocols.Anthropic, true)]
    [InlineData(ModelProtocols.Gemini, true)]
    public async Task RealSdkRequestsKeepTheirCompleteBodyAcrossTransportRetries(string protocol, bool streaming)
    {
        using ModelsFixture fixture = new();
        Capture sink = new(protocol, streaming);
        Inspect inspect = new()
        {
            InnerHandler = new RetryHandler(2, RetryBackoff.Fixed, 0, NullLogger.Instance) { InnerHandler = sink }
        };
        using HttpClient http = new(inspect);
        IChatClientSource source = protocol switch
        {
            ModelProtocols.Responses => new ResponsesChatSource(NullLogger<ResponsesChatSource>.Instance),
            ModelProtocols.Anthropic => new AnthropicChatSource(fixture.Learning, NullLogger<AnthropicChatSource>.Instance),
            ModelProtocols.Gemini => new GeminiChatSource(NullLogger<GeminiChatSource>.Instance),
            _ => new OpenAIChatSource(NullLogger<OpenAIChatSource>.Instance)
        };
        ModelEndpoint endpoint = new("probe", protocol, "https://example.invalid/v1", string.Empty, "a-model")
        {
            MaxOutput = 4096,
            Headers = [new ProtocolHeader("X-Probe", "complete")]
        };
        using IChatClient client = source.CreateChat(endpoint, http);
        ChatMessage[] messages = [new ChatMessage(ChatRole.System, "保留完整系统指令"), new ChatMessage(ChatRole.User, "完整请求 <&> 😀")];
        string reply;

        if (streaming)
        {
            StringBuilder text = new();

            await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(messages, cancellationToken: Token))
            {
                text.Append(update.Text);
            }

            reply = text.ToString();
        }
        else
        {
            reply = (await client.GetResponseAsync(messages, cancellationToken: Token)).Text;
        }

        Assert.Contains("pong", reply, StringComparison.Ordinal);
        int expected = inspect.Replayable || inspect.Bufferable ? 3 : 1;
        Assert.Equal(expected, sink.Bodies.Count);
        Assert.All(sink.Bodies, body => Assert.Equal(sink.Bodies[0], body));
        Assert.All(sink.Headers, header => Assert.Contains("X-Probe=complete", header, StringComparison.OrdinalIgnoreCase));
        string decoded = Encoding.UTF8.GetString(sink.Bodies[0]);
        Assert.Contains("a-model", protocol == ModelProtocols.Gemini ? sink.Addresses[0] : decoded, StringComparison.Ordinal);
        Assert.Equal(1, inspect.Calls);
        output.WriteLine($"{protocol} 流式{streaming}：内容类型 {inspect.ContentType}，声明长度 {inspect.Length?.ToString() ?? "未知"}，原可重放 {inspect.Replayable}，可缓冲 {inspect.Bufferable}，实际传输 {sink.Bodies.Count} 次，完整字节一致");
    }

    private sealed class Inspect : DelegatingHandler
    {
        public string ContentType { get; private set; } = string.Empty;

        public long? Length { get; private set; }

        public bool Replayable { get; private set; }

        public bool Bufferable { get; private set; }

        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            ContentType = request.Content?.GetType().FullName ?? string.Empty;
            Length = request.Content?.Headers.ContentLength;
            Replayable = NetworkRetries.CanReplay(request);
            Bufferable = NetworkRetries.CanBuffer(request);

            return base.SendAsync(request, token);
        }
    }

    private sealed class Capture(string protocol, bool streaming) : HttpMessageHandler
    {
        public List<byte[]> Bodies { get; } = [];

        public List<string> Headers { get; } = [];

        public List<string> Addresses { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Addresses.Add(request.RequestUri!.ToString());
            Bodies.Add(await request.Content!.ReadAsByteArrayAsync(token));
            Headers.Add(string.Join(";", request.Headers.Select(header => header.Key + "=" + string.Join(",", header.Value))));
            bool retryable = NetworkRetries.CanReplay(request) || NetworkRetries.CanBuffer(request);

            if (retryable && Bodies.Count < 3)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"临时失败\"}}", Encoding.UTF8, "application/json")
                };
            }

            string body = protocol switch
            {
                ModelProtocols.Responses => """
                    {"id":"resp_1","object":"response","created_at":1,"status":"completed","model":"a-model",
                    "output":[{"type":"message","id":"msg_1","status":"completed","role":"assistant","content":[{"type":"output_text","text":"pong","annotations":[]}]}],
                    "parallel_tool_calls":false,"tool_choice":"auto","tools":[],"usage":{"input_tokens":1,"output_tokens":1,"total_tokens":2}}
                    """,
                ModelProtocols.Anthropic => """
                    {"id":"msg_1","type":"message","role":"assistant","model":"a-model","content":[{"type":"text","text":"pong"}],"stop_reason":"end_turn","usage":{"input_tokens":1,"output_tokens":1}}
                    """,
                ModelProtocols.Gemini => """
                    {"candidates":[{"content":{"parts":[{"text":"pong"}],"role":"model"},"finishReason":"STOP"}],"usageMetadata":{"promptTokenCount":1,"candidatesTokenCount":1,"totalTokenCount":2}}
                    """,
                _ => """
                    {"id":"1","object":"chat.completion","created":1,"model":"a-model","choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}],"usage":{"prompt_tokens":1,"completion_tokens":1,"total_tokens":2}}
                    """
            };

            if (streaming)
            {
                body = protocol switch
                {
                    ModelProtocols.Anthropic => """
                        event: message_start
                        data: {"type":"message_start","message":{"id":"msg_1","type":"message","role":"assistant","model":"a-model","content":[],"stop_reason":null,"usage":{"input_tokens":1,"output_tokens":0}}}

                        event: content_block_start
                        data: {"type":"content_block_start","index":0,"content_block":{"type":"text","text":""}}

                        event: content_block_delta
                        data: {"type":"content_block_delta","index":0,"delta":{"type":"text_delta","text":"pong"}}

                        event: content_block_stop
                        data: {"type":"content_block_stop","index":0}

                        event: message_delta
                        data: {"type":"message_delta","delta":{"stop_reason":"end_turn"},"usage":{"output_tokens":1}}

                        event: message_stop
                        data: {"type":"message_stop"}

                        """ + "\n",
                    ModelProtocols.Responses => """
                        event: response.created
                        data: {"type":"response.created","sequence_number":0,"response":{"id":"resp_1","object":"response","created_at":1,"status":"in_progress","model":"a-model","output":[]}}

                        event: response.output_item.added
                        data: {"type":"response.output_item.added","sequence_number":1,"output_index":0,"item":{"type":"message","id":"msg_1","role":"assistant","status":"in_progress","content":[]}}

                        event: response.content_part.added
                        data: {"type":"response.content_part.added","sequence_number":2,"item_id":"msg_1","output_index":0,"content_index":0,"part":{"type":"output_text","text":"","annotations":[]}}

                        event: response.output_text.delta
                        data: {"type":"response.output_text.delta","sequence_number":3,"item_id":"msg_1","output_index":0,"content_index":0,"delta":"pong"}

                        event: response.completed
                        """ + "\ndata: {\"type\":\"response.completed\",\"sequence_number\":4,\"response\":" + body.Replace("\r", "").Replace("\n", "") + "}\n\n",
                    ModelProtocols.Gemini => "data: " + body.Replace("\r", "").Replace("\n", "") + "\n\n",
                    _ => """
                        data: {"id":"1","object":"chat.completion.chunk","created":1,"model":"a-model","choices":[{"index":0,"delta":{"role":"assistant","content":"pong"},"finish_reason":null}]}

                        data: {"id":"1","object":"chat.completion.chunk","created":1,"model":"a-model","choices":[{"index":0,"delta":{},"finish_reason":"stop"}]}

                        data: [DONE]

                        """ + "\n"
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, streaming ? "text/event-stream" : "application/json") };
        }
    }
}
