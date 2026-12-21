using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.AI;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsToolMarkupTests
{
    [Fact]
    public void ACallSplitAcrossDeltasStillComesOutWhole()
    {
        ToolMarkupReader reader = new();
        List<ToolMarkupReader.Segment> segments = [];

        foreach (string delta in new[]
        {
            "我先抓一下。<tool",
            "_call>\n{\"name\": \"web_fetch\", \"argum",
            "ents\": {\"url\": \"http://a.test/x\"}}\n</tool",
            "_call>"
        })
        {
            segments.AddRange(reader.Read(delta));
        }

        segments.AddRange(reader.Flush());

        Assert.Equal("我先抓一下。", Assert.Single(segments, segment => !segment.IsCall).Text);

        ToolMarkupReader.Segment call = Assert.Single(segments, segment => segment.IsCall);

        Assert.True(ToolMarkup.TryParse(call.Text, out string? name, out Dictionary<string, object?>? arguments));
        Assert.Equal("web_fetch", name);
        Assert.Equal("http://a.test/x", Spoken(arguments["url"]));
    }

    [Fact]
    public void AnUnclosedCallAtTheEndOfTheStreamIsStillRecovered()
    {
        ToolMarkupReader reader = new();

        reader.Read("<tool_call>{\"name\":\"ListEntries\",\"arguments\":{\"domainKey\":\"Character\"}}");

        ToolMarkupReader.Segment call = Assert.Single(reader.Flush(), segment => segment.IsCall);

        Assert.True(ToolMarkup.TryParse(call.Text, out string? name, out _));
        Assert.Equal("ListEntries", name);
    }

    [Fact]
    public void AFabricatedToolResponseFromTheModelIsSwallowed()
    {
        ToolMarkupReader reader = new();
        List<ToolMarkupReader.Segment> segments = [.. reader.Read(
            "好的<tool_response>\n{\"name\":\"web_fetch\",\"content\":\"我编的\"}\n</tool_response>，接着说")];

        segments.AddRange(reader.Flush());

        Assert.DoesNotContain(segments, segment => segment.Text.Contains("我编的"));
        Assert.Equal("好的，接着说", string.Concat(segments.Where(s => !s.IsCall).Select(s => s.Text)));
    }

    [Fact]
    public void AUrlWrappedInAMarkdownLinkIsUnwrapped()
    {
        Assert.True(ToolMarkup.TryParse(
            "{\"name\":\"LocateBook\",\"arguments\":{\"url\":\"[http://a.test/b/](http://a.test/b/)\"}}",
            out _,
            out Dictionary<string, object?>? arguments));

        Assert.Equal("http://a.test/b/", Spoken(arguments["url"]));
    }

    [Theory]
    [InlineData("{\"name\":\"t\",\"arguments\":\"{\\\"k\\\":\\\"v\\\"}\"}")]
    [InlineData("{\"name\":\"t\",\"parameters\":{\"k\":\"v\"}}")]
    [InlineData("{\"function\":{\"name\":\"t\",\"arguments\":{\"k\":\"v\"}}}")]
    [InlineData("```json\n{\"name\":\"t\",\"arguments\":{\"k\":\"v\"}}\n```")]
    [InlineData("[{\"name\":\"t\",\"arguments\":{\"k\":\"v\"}}]")]
    public void TheShapesModelsActuallyEmitAllParse(string body)
    {
        Assert.True(ToolMarkup.TryParse(body, out string? name, out Dictionary<string, object?>? arguments));
        Assert.Equal("t", name);
        Assert.Equal("v", Spoken(arguments["k"]));
    }

    [Fact]
    public void ParsedArgumentsCarryTheSameShapeAsANativeCall()
    {
        Assert.True(ToolMarkup.TryParse(
            "{\"name\":\"t\",\"arguments\":{\"url\":\"[x](http://a.test/)\",\"title\":\"恐怖复苏\"}}",
            out _,
            out Dictionary<string, object?>? arguments));

        Assert.All(arguments.Values, value => Assert.IsType<JsonElement>(value));
    }

    private static string? Spoken(object? value)
    {
        return Assert.IsType<JsonElement>(value).GetString();
    }

    [Fact]
    public void JunkInsideTheTagsIsReportedAsUnparsed()
    {
        Assert.False(ToolMarkup.TryParse("这不是 JSON", out _, out _));
    }

    [Fact]
    public void NonStringArgumentsKeepTheirJsonShape()
    {
        Assert.True(ToolMarkup.TryParse(
            "{\"name\":\"t\",\"arguments\":{\"count\":3,\"flag\":true,\"rows\":[1,2]}}",
            out _,
            out Dictionary<string, object?>? arguments));

        Assert.Equal(3, Assert.IsType<JsonElement>(arguments["count"]).GetInt32());
        Assert.True(Assert.IsType<JsonElement>(arguments["flag"]).GetBoolean());
        Assert.Equal(JsonValueKind.Array, Assert.IsType<JsonElement>(arguments["rows"]).ValueKind);
    }

    [Fact]
    public void HistoryWithToolTurnsIsRenderedAsTextAndSystemFoldsIntoTheFirstUserTurn()
    {
        List<ChatMessage> history =
        [
            new(ChatRole.System, "你是天衍"),
            new(ChatRole.User, "拆这本书"),
            new(ChatRole.Assistant,
            [
                new TextContent("我先定位"),
                new FunctionCallContent("call_1", "LocateBook", new Dictionary<string, object?> { ["title"] = "恐怖复苏" })
            ]),
            new(ChatRole.Tool, [new FunctionResultContent("call_1", "找到了")])
        ];

        IReadOnlyList<ChatMessage> rendered = ToolProtocol.Render(history, new ChatOptions(), "协议块");

        Assert.DoesNotContain(rendered, message => message.Role == ChatRole.System);
        Assert.DoesNotContain(rendered, message => message.Role == ChatRole.Tool);

        Assert.StartsWith("你是天衍", rendered[0].Text, System.StringComparison.Ordinal);
        Assert.Contains("协议块", rendered[0].Text);
        Assert.Contains("拆这本书", rendered[0].Text);

        Assert.Contains(ToolMarkupReader.CallOpen, rendered[1].Text);
        Assert.Contains("LocateBook", rendered[1].Text);
        Assert.Contains(ToolMarkupReader.ResponseOpen, rendered[2].Text);
        Assert.Contains("找到了", rendered[2].Text);

        Assert.DoesNotContain(
            rendered.SelectMany(message => message.Contents),
            content => content is FunctionCallContent or FunctionResultContent);
    }

    [Fact]
    public void RenderingNeverMutatesTheHistoryItWasGiven()
    {
        ChatMessage assistant = new(ChatRole.Assistant,
        [
            new FunctionCallContent("call_1", "LocateBook", new Dictionary<string, object?>())
        ]);

        List<ChatMessage> history = [new(ChatRole.User, "问"), assistant];

        ToolProtocol.Render(history, new ChatOptions(), "协议块");

        Assert.IsType<FunctionCallContent>(Assert.Single(assistant.Contents));
        Assert.Equal("问", history[0].Text);
    }

    [Fact]
    public void AdjacentTurnsOfTheSameRoleAreMergedForTheStrictProtocols()
    {
        List<ChatMessage> history =
        [
            new(ChatRole.User, "先问"),
            new(ChatRole.Assistant, [new FunctionCallContent("c1", "t", new Dictionary<string, object?>())]),
            new(ChatRole.Tool, [new FunctionResultContent("c1", "结果")]),
            new(ChatRole.User, "再问")
        ];

        IReadOnlyList<ChatMessage> rendered = ToolProtocol.Render(history, new ChatOptions(), string.Empty);

        for (int index = 1; index < rendered.Count; index++)
        {
            Assert.NotEqual(rendered[index - 1].Role, rendered[index].Role);
        }
    }

    [Fact]
    public void TheProtocolBlockCarriesEveryFunctionToolAndTheRequiredMode()
    {
        ChatOptions options = new()
        {
            Tools = [AIFunctionFactory.Create(() => "ok", "web_fetch", "抓网页")],
            ToolMode = ChatToolMode.RequireSpecific("web_fetch")
        };

        string protocol = ToolProtocol.Protocol(options);

        Assert.Contains("web_fetch", protocol);
        Assert.Contains("抓网页", protocol);
        Assert.Contains(ToolMarkup.ToolsOpen, protocol);
        Assert.Contains(ModelsText.DirectiveToolNamed("web_fetch"), protocol);
    }

    [Fact]
    public void ShapingStripsTheNativeToolFieldsSoTheyAreNeverSentTwice()
    {
        ChatOptions? shaped = ToolProtocol.Shaped(new ChatOptions
        {
            Tools = [AIFunctionFactory.Create(() => "ok", "t")],
            ToolMode = ChatToolMode.RequireAny,
            Instructions = "你是天衍",
            Temperature = 0.5f
        });

        Assert.Null(shaped!.Tools);
        Assert.Null(shaped.ToolMode);
        Assert.Null(shaped.Instructions);
        Assert.Equal(0.5f, shaped.Temperature);
    }
}
