using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using global::TY.Services.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public class GeminiPartsTests
{
    private const string Call =
        "{\"functionCall\":{\"name\":\"LocateBook\",\"args\":{\"url\":\"x\"}},\"thoughtSignature\":\"U0lH\"}";

    private const string TextField = "text";

    private static readonly string[] DataFields =
    [
        TextField,
        "inlineData",
        "fileData",
        "functionCall",
        "functionResponse",
        "executableCode",
        "codeExecutionResult",
        "toolCall",
        "toolResponse"
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("[" + Call + "]", "[{\"thoughtSignature\":\"U0lH\"}]")]
    [InlineData("[{\"thought\":true,\"thoughtSignature\":\"U0lH\"}]", "[" + Call + "]")]
    [InlineData("[" + Call + "]", "[{\"text\":\"\"}]")]
    [InlineData("[" + Call + "]", "[{\"text\":\"\",\"thoughtSignature\":\"U0lH\"}]")]
    public async Task APartWithNoDataFromAToolTurnIsNeverSentBackOnTheNextRound(string first, string last)
    {
        JsonArray contents = await SecondRoundAsync(Chunk(first), Chunk(last, true));

        foreach (JsonNode? content in contents)
        {
            foreach (JsonNode? part in content!["parts"]!.AsArray())
            {
                JsonObject shaped = part!.AsObject();

                Assert.True(
                    Initialized(shaped),
                    "这一段没有任何数据格，服务端会按 oneof 拒收整次请求：" + shaped.ToJsonString());
            }
        }
    }

    [Fact]
    public async Task TextWithWordsInItStillGoesBackOnTheNextRound()
    {
        JsonArray contents = await SecondRoundAsync(
            Chunk("[" + Call + "]"),
            Chunk("[{\"text\":\"\\u5728\\u627e\",\"thoughtSignature\":\"U0lH\"}]", true));

        Assert.Contains(
            contents.SelectMany(content => content!["parts"]!.AsArray()),
            part => Spoken(part!.AsObject()) == "在找");
    }

    [Fact]
    public async Task TheToolCallKeepsItsOwnSignatureWhenTheEmptyTailIsDropped()
    {
        JsonArray contents = await SecondRoundAsync(
            Chunk("[" + Call + "]"),
            Chunk("[{\"thoughtSignature\":\"U0lH\"}]", true));

        JsonObject called = Assert.Single(
            contents.SelectMany(content => content!["parts"]!.AsArray()),
            part => part!.AsObject().ContainsKey("functionCall"))!.AsObject();

        Assert.True(called.ContainsKey("thoughtSignature"), "工具调用那一段自己的签名不能跟着丢");
    }

    private static async Task<JsonArray> SecondRoundAsync(params string[] firstRound)
    {
        ReplayHandler handler = new();

        handler.Queue(firstRound);
        handler.Queue(Chunk("[{\"text\":\"好\"}]", true));

        using HttpClient http = new(handler);

        GeminiChatSource source = new(new RecordingLogger<GeminiChatSource>());

        using IChatClient client = source.CreateChat(
            new ModelEndpoint("sample", ModelProtocols.Gemini, "https://gemini.example/v1beta", "k", "gemini-3-pro"),
            http);

        ChatMessage user = new(ChatRole.User, "拆这本书");

        List<ChatResponseUpdate> updates = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync([user], cancellationToken: Token))
        {
            updates.Add(update);
        }

        ChatResponse answered = updates.ToChatResponse();

        FunctionCallContent call = Assert.Single(
            answered.Messages.SelectMany(message => message.Contents).OfType<FunctionCallContent>());

        List<ChatMessage> history =
        [
            user,
            .. answered.Messages,
            new ChatMessage(ChatRole.Tool, [new FunctionResultContent(call.CallId, "found")])
        ];

        await foreach (ChatResponseUpdate _ in client.GetStreamingResponseAsync(history, cancellationToken: Token))
        {
        }

        return JsonNode.Parse(handler.Bodies[^1])!["contents"]!.AsArray();
    }

    private static string Chunk(string parts, bool last = false)
    {
        return "{\"candidates\":[{\"content\":{\"role\":\"model\",\"parts\":" + parts + "},\"index\":0"
            + (last ? ",\"finishReason\":\"STOP\"" : string.Empty)
            + "}]}";
    }

    private static bool Initialized(JsonObject part)
    {
        return DataFields.Any(field => field == TextField ? Spoken(part)?.Length > 0 : part.ContainsKey(field));
    }

    private static string? Spoken(JsonObject part)
    {
        return part.TryGetPropertyValue(TextField, out JsonNode? text) ? text?.GetValue<string>() : null;
    }

    private sealed class ReplayHandler : HttpMessageHandler
    {
        private readonly Queue<string[]> _replies = new();

        public List<string> Bodies { get; } = [];

        public void Queue(params string[] chunks)
        {
            _replies.Enqueue(chunks);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Bodies.Add(request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));

            StringBuilder stream = new();

            foreach (string chunk in _replies.Dequeue())
            {
                stream.Append("data: ").Append(chunk).Append("\r\n\r\n");
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(stream.ToString(), Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
