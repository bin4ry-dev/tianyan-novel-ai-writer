using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public sealed class AnthropicPayloadTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly ConstructorInfo Constructor = typeof(AnthropicChatSource).Assembly.GetTypes()
        .Where(type => typeof(DelegatingHandler).IsAssignableFrom(type))
        .Select(type => type.GetConstructor([typeof(ReasoningSpec), typeof(bool), typeof(ModelLearningStore), typeof(ModelLearningScope)]))
        .OfType<ConstructorInfo>()
        .Single();

    private const string Body = """
        {"model":"claude-test","system":"中文<&>系统😀","tools":[{"name":"save","input_schema":{"type":"object"},"cache_control":{"type":"ephemeral"}}],
         "messages":[{"role":"user","content":"问一"},
         {"role":"assistant","content":[{"type":"text","text":"答一"},{"type":"thinking","thinking":"完整思考","signature":"Ab+/=\\u4e2d\r\n"},{"type":"redacted_thinking","data":"AQ+/="}]},
         {"role":"user","content":"问二"}],"output_config":{"format":{"type":"json_schema","schema":{"type":"object"}}}}
        """;

    [Theory]
    [InlineData("utf-8", false, false)]
    [InlineData("utf-8", true, false)]
    [InlineData("utf-16", true, false)]
    [InlineData("utf-32", false, false)]
    [InlineData("utf-16", true, true)]
    [InlineData("utf-8", true, true)]
    public async Task PayloadPatchingPreservesProtectedContentHeadersAndEncoding(string encodingName, bool bom, bool omitCharset)
    {
        using ModelsFixture fixture = new();
        Capture sink = new();
        using HttpMessageInvoker client = Client(sink, fixture.Learning, Budget(), true);
        Encoding encoding = Encoding.GetEncoding(encodingName);
        byte[] bytes = [.. bom ? encoding.GetPreamble() : [], .. encoding.GetBytes(Body)];
        using TrackingStream stream = new(bytes);
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages")
        {
            Content = new StreamContent(stream)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = omitCharset ? null : encoding.WebName
        };
        request.Headers.TryAddWithoutValidation("x-request-id", "unchanged");

        using HttpResponseMessage response = await client.SendAsync(request, Token);

        JsonObject expected = JsonNode.Parse(Body)!.AsObject();
        expected["thinking"] = new JsonObject { ["type"] = "enabled", ["budget_tokens"] = 2048 };
        expected["speed"] = "fast";
        AnthropicCacheMarkup.Mark(expected);
        JsonNode actual = JsonNode.Parse(sink.Bytes)!;

        Assert.True(JsonNode.DeepEquals(expected, actual));
        Assert.Equal(Encoding.UTF8.GetBytes((string)expected["messages"]![1]!["content"]![1]!["signature"]!),
            Encoding.UTF8.GetBytes((string)actual["messages"]![1]!["content"]![1]!["signature"]!));
        Assert.Equal("application/json; charset=utf-8", sink.ContentType);
        Assert.Equal(sink.Bytes.Length, sink.Length);
        Assert.Equal("fast-mode-2026-02-01", sink.Betas);
        Assert.Equal("unchanged", Assert.Single(request.Headers.GetValues("x-request-id")));
        Assert.Equal(1, sink.Calls);
    }

    [Theory]
    [InlineData("不是JSON <&> 😀")]
    [InlineData("[1,2,3]")]
    [InlineData("null")]
    [InlineData("{\"messages\":[]}")]
    public async Task UnchangedAndMalformedNonSeekableContentIsForwardedInFull(string body)
    {
        using ModelsFixture fixture = new();
        Capture sink = new();
        using HttpMessageInvoker client = Client(sink, fixture.Learning, ReasoningSpec.Silent, false);
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        using TrackingStream stream = new(bytes);
        using StreamContent original = new(stream);
        original.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages") { Content = original };

        using HttpResponseMessage response = await client.SendAsync(request, Token);

        Assert.Same(original, request.Content);
        Assert.Equal(bytes, sink.Bytes);
        Assert.True(stream.Disposed);
        Assert.Equal(body, await original.ReadAsStringAsync(Token));
        Assert.Equal(1, sink.Calls);
    }

    [Fact]
    public async Task EffortAndFastBetasStillShareOneRequestAndReplaceOutputConfigAsBefore()
    {
        Capture sink = new();
        ReasoningSpec effort = new() { Enabled = true, Dialect = ReasoningDialect.Effort, Effort = "high" };
        using HttpMessageInvoker client = Client(sink, null, effort, true);
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages")
        {
            Content = new StringContent(Body, Encoding.UTF8, "application/json")
        };

        using HttpResponseMessage response = await client.SendAsync(request, Token);
        JsonNode actual = JsonNode.Parse(sink.Bytes)!;

        Assert.Equal("adaptive", (string?)actual["thinking"]!["type"]);
        Assert.Equal("summarized", (string?)actual["thinking"]!["display"]);
        Assert.Equal("high", (string?)actual["output_config"]!["effort"]);
        Assert.Null(actual["output_config"]!["format"]);
        Assert.Equal("fast-mode-2026-02-01,effort-2025-11-24", sink.Betas);
    }

    [Fact]
    public async Task InvalidUtf8InsideAStringKeepsTheOriginalReplacementDecoding()
    {
        Capture sink = new();
        using HttpMessageInvoker client = Client(sink, null, Budget(), false);
        byte[] bytes = [.. Encoding.UTF8.GetBytes("{\"system\":\"前"), 0xff, .. Encoding.UTF8.GetBytes("后\",\"messages\":[]}")];
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages")
        {
            Content = new ByteArrayContent(bytes)
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        using HttpResponseMessage response = await client.SendAsync(request, Token);
        JsonNode actual = JsonNode.Parse(sink.Bytes)!;

        Assert.Equal("前\uFFFD后", (string?)actual["system"]);
        Assert.Equal(2048, (int?)actual["thinking"]!["budget_tokens"]);
    }

    [Fact]
    public async Task CancellationDuringBufferingNeverSendsAPartialRequest()
    {
        Capture sink = new();
        using HttpMessageInvoker client = Client(sink, null, Budget(), false);
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        using WaitingContent content = new();
        using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages") { Content = content };
        Task<HttpResponseMessage> sending = client.SendAsync(request, stop.Token);

        await content.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sending);
        Assert.Equal(0, sink.Calls);
        Assert.Same(content, request.Content);
    }

    [Fact(Explicit = true)]
    public async Task ReportLargePayloadPatchingWithoutNetwork()
    {
        using ModelsFixture fixture = new();
        Capture sink = new();
        using HttpMessageInvoker client = Client(sink, fixture.Learning, Budget(), true);
        JsonObject payload = JsonNode.Parse(Body)!.AsObject();
        payload["system"] = string.Concat(Enumerable.Repeat("完整上下文中文<&>，保持所有内容。", 10000));
        byte[] input = JsonSerializer.SerializeToUtf8Bytes(payload);
        ProbeReport report = new("Anthropic 请求体改写");

        for (int index = 0; index < report.Repeat + 3; index++)
        {
            report.Warming = index < 3;
            using HttpRequestMessage request = new(HttpMethod.Post, "https://example.invalid/messages")
            {
                Content = new ByteArrayContent(input)
            };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            using HttpResponseMessage response = await report.MeasureAsync("B5 完整请求体改写", () => client.SendAsync(request, Token));
            JsonNode actual = JsonNode.Parse(sink.Bytes)!;
            report.Output("B5 请求结构", actual.ToJsonString());
            report.Output("B5 请求头", sink.ContentType + "|" + sink.Betas);
            report.Count("B5 发送字节", sink.Bytes.Length);
            Assert.Equal(sink.Bytes.Length, sink.Length);
        }

        report.Write(output);
    }

    private static ReasoningSpec Budget() => new() { Enabled = true, Dialect = ReasoningDialect.Budget, Budget = 2048 };

    private static HttpMessageInvoker Client(Capture sink, ModelLearningStore? learning, ReasoningSpec reasoning, bool fast)
    {
        ModelLearningScope scope = ModelLearningScope.Create("sample", "model", ModelProtocols.Anthropic,
            "https://example.invalid", string.Empty, reasoning.Dialect);
        DelegatingHandler handler = (DelegatingHandler)Constructor.Invoke([reasoning, fast, learning, scope]);
        handler.InnerHandler = sink;

        return new HttpMessageInvoker(handler);
    }

    private sealed class Capture : HttpMessageHandler
    {
        public byte[] Bytes { get; private set; } = [];

        public long? Length { get; private set; }

        public string ContentType { get; private set; } = string.Empty;

        public string Betas { get; private set; } = string.Empty;

        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            ContentType = request.Content?.Headers.ContentType?.ToString() ?? string.Empty;
            Length = request.Content?.Headers.ContentLength;
            Betas = request.Headers.TryGetValues("anthropic-beta", out IEnumerable<string>? values) ? string.Join(",", values) : string.Empty;
            using MemoryStream stream = new();

            if (request.Content is not null)
            {
                await request.Content.CopyToAsync(stream, token);
            }

            Bytes = stream.ToArray();

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class TrackingStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool Disposed { get; private set; }

        public override bool CanSeek => false;

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class WaitingContent : HttpContent
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            return SerializeToStreamAsync(stream, context, Token);
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken token)
        {
            Entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;

            return false;
        }
    }
}
