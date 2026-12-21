using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public class OpenAIReasoningReplayTests
{
    private const string Field = "reasoning_content";

    private const string Model = "deepseek-v4.1-flash";

    private const string Pong = """
        {"id":"1","object":"chat.completion","created":1,"model":"m",
         "choices":[{"index":0,"message":{"role":"assistant","content":"pong"},"finish_reason":"stop"}]}
        """;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EveryAssistantTurnCarriesItsThoughtBackOnceTheConversationHasAny()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = Pong;

        using IChatClient client = await ClientAsync(fixture);

        await client.GetResponseAsync(Thoughtful(), cancellationToken: Token);

        JsonObject[] assistants = Assistants(Assert.Single(fixture.Http.Bodies));

        Assert.Equal(2, assistants.Length);
        Assert.Equal("先定位这本书", (string?)assistants[0][Field]);
        Assert.Equal(string.Empty, (string?)assistants[1][Field]);
        Assert.Equal("我先定位一下", (string?)assistants[0]["content"]);
        Assert.NotNull(assistants[0]["tool_calls"]);
    }

    [Fact]
    public async Task AConversationWithoutAnyThoughtLeavesTheFieldOffTheWire()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = Pong;

        using IChatClient client = await ClientAsync(fixture);

        await client.GetResponseAsync(
            [
                new ChatMessage(ChatRole.User, "问"),
                new ChatMessage(ChatRole.Assistant, "答"),
                new ChatMessage(ChatRole.User, "再问")
            ],
            cancellationToken: Token);

        Assert.DoesNotContain(Field, Assert.Single(fixture.Http.Bodies), System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEndpointThatRefusesTheFieldIsRetriedWithoutItAndRemembered()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue((
            HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"Unrecognized request argument supplied: messages[1].reasoning_content\"}}"));
        fixture.Http.Body = Pong;

        using IChatClient client = await ClientAsync(fixture);

        ChatResponse response = await client.GetResponseAsync(Thoughtful(), cancellationToken: Token);

        Assert.Equal("pong", response.Text);
        Assert.Equal(2, fixture.Http.Bodies.Count);
        Assert.Contains(Field, fixture.Http.Bodies[0], System.StringComparison.Ordinal);
        Assert.DoesNotContain(Field, fixture.Http.Bodies[1], System.StringComparison.Ordinal);

        await client.GetResponseAsync(Thoughtful(), cancellationToken: Token);

        Assert.Equal(3, fixture.Http.Bodies.Count);
        Assert.DoesNotContain(Field, fixture.Http.Bodies[2], System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEndpointThatDemandsTheFieldGetsItOnEveryAssistantTurnEvenWithoutAKeptThought()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue((
            HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"The reasoning_content in the thinking mode must be passed back to the API.\"}}"));
        fixture.Http.Body = Pong;

        using IChatClient client = await ClientAsync(fixture);

        List<ChatMessage> plain =
        [
            new(ChatRole.User, "问"),
            new(ChatRole.Assistant, "答"),
            new(ChatRole.User, "再问")
        ];

        ChatResponse response = await client.GetResponseAsync(plain, cancellationToken: Token);

        Assert.Equal("pong", response.Text);
        Assert.Equal(2, fixture.Http.Bodies.Count);
        Assert.DoesNotContain(Field, fixture.Http.Bodies[0], System.StringComparison.Ordinal);
        Assert.Equal(string.Empty, (string?)Assert.Single(Assistants(fixture.Http.Bodies[1]))[Field]);

        await client.GetResponseAsync(plain, cancellationToken: Token);

        Assert.Equal(string.Empty, (string?)Assert.Single(Assistants(fixture.Http.Bodies[2]))[Field]);
    }

    [Fact]
    public async Task AStreamedTurnCarriesTheThoughtBackAndReadsTheNewOneIn()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Body = string.Join(
            "\n\n",
            Chunk("{\"role\":\"assistant\",\"reasoning_content\":\"流里的思考\"}"),
            Chunk("{\"content\":\"正文\"}"),
            "data: [DONE]",
            string.Empty);

        using IChatClient client = await ClientAsync(fixture);

        List<AIContent> received = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(Thoughtful(), cancellationToken: Token))
        {
            received.AddRange(update.Contents);
        }

        Assert.Equal("先定位这本书", (string?)Assistants(Assert.Single(fixture.Http.Bodies))[0][Field]);
        Assert.Contains(received, content => content is TextReasoningContent { Text: "流里的思考" });
        Assert.Contains(received, content => content is TextContent { Text: "正文" });
    }

    [Fact]
    public async Task AStreamThatIsRefusedUpFrontIsRetriedBeforeAnythingIsShown()
    {
        using ModelsFixture fixture = new();

        fixture.Http.Responses.Enqueue((
            HttpStatusCode.BadRequest,
            "{\"error\":{\"message\":\"Unrecognized request argument supplied: messages[1].reasoning_content\"}}"));
        fixture.Http.Body = string.Join(
            "\n\n",
            Chunk("{\"role\":\"assistant\",\"content\":\"重试后的正文\"}"),
            "data: [DONE]",
            string.Empty);

        using IChatClient client = await ClientAsync(fixture);

        List<string> texts = [];

        await foreach (ChatResponseUpdate update in client.GetStreamingResponseAsync(Thoughtful(), cancellationToken: Token))
        {
            texts.AddRange(update.Contents.OfType<TextContent>().Select(text => text.Text));
        }

        Assert.Equal(["重试后的正文"], texts);
        Assert.Equal(2, fixture.Http.Bodies.Count);
        Assert.DoesNotContain(Field, fixture.Http.Bodies[1], System.StringComparison.Ordinal);
    }

    [Fact]
    public async Task MutatingTheSameHistoryObjectsNeverReusesAnEarlierWireMessage()
    {
        using ModelsFixture fixture = new();
        fixture.Http.Body = Pong;
        using IChatClient client = await ClientAsync(fixture);
        List<ChatMessage> history = Thoughtful();
        ChatMessage assistant = history[1];
        object raw = new();
        assistant.RawRepresentation = raw;
        await client.GetResponseAsync(history, cancellationToken: Token);

        assistant.Contents.OfType<TextReasoningContent>().Single().Text = "改后的完整思考+/=😀";
        assistant.Contents.OfType<TextContent>().Single().Text = "改后的正文";
        assistant.Contents.OfType<FunctionCallContent>().Single().Arguments!["title"] = "更新后的书";
        await client.GetResponseAsync(history, cancellationToken: Token);

        JsonObject changed = Assistants(fixture.Http.Bodies[^1])[0];
        Assert.Equal("改后的完整思考+/=😀", (string?)changed[Field]);
        Assert.Equal("改后的正文", (string?)changed["content"]);
        Assert.Equal("更新后的书", (string?)JsonNode.Parse((string)changed["tool_calls"]![0]!["function"]!["arguments"]!)!["title"]);
        Assert.Same(raw, assistant.RawRepresentation);

        assistant.Contents.Remove(assistant.Contents.OfType<TextReasoningContent>().Single());
        await client.GetResponseAsync(history, cancellationToken: Token);
        Assert.DoesNotContain(Field, fixture.Http.Bodies[^1], System.StringComparison.Ordinal);
    }

    [Fact(Explicit = true)]
    public async Task ReportLongReasoningHistoryConversion()
    {
        using ModelsFixture fixture = new();
        fixture.Http.Body = Pong;
        using IChatClient client = await ClientAsync(fixture);
        List<ChatMessage> messages = [];

        for (int index = 0; index < 40; index++)
        {
            messages.Add(new ChatMessage(ChatRole.User, "继续"));
            messages.Add(new ChatMessage(ChatRole.Assistant,
            [
                new TextReasoningContent(new string('思', 1000) + "+/=😀"),
                new TextContent(new string('文', 1000))
            ]));
        }

        global::TY.Tests.Framework.Common.ProbeReport report = new("思考回传转换");

        for (int index = 0; index < report.Repeat + 3; index++)
        {
            report.Warming = index < 3;
            fixture.Http.Bodies.Clear();
            fixture.Http.Requests.Clear();
            await report.MeasureAsync("B4 八十条历史转换与发送", () => client.GetResponseAsync(messages, cancellationToken: Token));
            report.Output("B4 完整请求", JsonNode.Parse(Assert.Single(fixture.Http.Bodies))!.ToJsonString());
            report.Count("B4 网络请求次数", fixture.Http.Requests.Count);
        }

        report.Write(TestContext.Current.TestOutputHelper!);
    }

    private static async Task<IChatClient> ClientAsync(ModelsFixture fixture)
    {
        await fixture.EnableProviderAsync(
            ModelsFixture.CustomKey,
            Model,
            ModelProtocols.OpenAI,
            "https://relay.example.com/v1",
            ModelKind.Chat,
            new ModelTuning { Thinking = true });

        ModelClientFactory factory = ModelsFactoryTests.Factory(fixture);

        Assert.True(factory.TryCreate(
            new ModelReference { ProviderKey = ModelsFixture.CustomKey, ModelId = Model },
            out IChatClient? client,
            out _));

        return client;
    }

    private static List<ChatMessage> Thoughtful()
    {
        return
        [
            new(ChatRole.User, "查一本书"),
            new(ChatRole.Assistant,
            [
                new TextReasoningContent("先定位这本书"),
                new TextContent("我先定位一下"),
                new FunctionCallContent("call_1", "LocateBook", new Dictionary<string, object?> { ["title"] = "恐怖复苏" })
            ]),
            new(ChatRole.Tool, [new FunctionResultContent("call_1", "找到了")]),
            new(ChatRole.Assistant, [new TextContent("找到了，接着抓")]),
            new(ChatRole.User, "继续")
        ];
    }

    private static JsonObject[] Assistants(string body)
    {
        JsonArray messages = JsonNode.Parse(body)!["messages"]!.AsArray();

        return
        [
            .. messages
                .OfType<JsonObject>()
                .Where(message => (string?)message["role"] == "assistant")
        ];
    }

    private static string Chunk(string delta)
    {
        return string.Concat(
            "data: {\"id\":\"s1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",",
            "\"choices\":[{\"index\":0,\"delta\":",
            delta,
            ",\"finish_reason\":null}]}");
    }
}
