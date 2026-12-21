using System.Text.Json.Nodes;
using global::TY.Services.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Models;

public class AnthropicCacheMarkupTests
{
    [Fact]
    public void AStringSystemBecomesABlockArrayWithTheCacheBreakpoint()
    {
        string marked = AnthropicCacheMarkup.Mark("{\"model\":\"m\",\"system\":\"SYS\",\"messages\":[]}");

        JsonArray system = (JsonArray)JsonNode.Parse(marked)!["system"]!;

        Assert.Single(system);
        Assert.Equal("SYS", (string?)system[0]!["text"]);
        Assert.Equal("ephemeral", (string?)system[0]!["cache_control"]!["type"]);
    }

    [Fact]
    public void AnArraySystemGetsTheBreakpointOnItsLastBlock()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"system\":[{\"type\":\"text\",\"text\":\"A\"},{\"type\":\"text\",\"text\":\"B\"}],\"messages\":[]}");

        JsonArray system = (JsonArray)JsonNode.Parse(marked)!["system"]!;

        Assert.Null(system[0]!["cache_control"]);
        Assert.Equal("ephemeral", (string?)system[1]!["cache_control"]!["type"]);
    }

    [Fact]
    public void APayloadWithoutASystemIsLeftUntouched()
    {
        const string Body = "{\"model\":\"m\",\"messages\":[]}";

        Assert.Same(Body, AnthropicCacheMarkup.Mark(Body));
    }

    [Fact]
    public void AnAlreadyMarkedSystemIsNotDoubleStamped()
    {
        const string Body =
            "{\"system\":[{\"type\":\"text\",\"text\":\"A\",\"cache_control\":{\"type\":\"ephemeral\"}}],\"messages\":[]}";

        Assert.Same(Body, AnthropicCacheMarkup.Mark(Body));
    }

    [Fact]
    public void MalformedJsonIsReturnedAsIs()
    {
        const string Body = "not json";

        Assert.Same(Body, AnthropicCacheMarkup.Mark(Body));
    }

    [Fact]
    public void AMultiTurnConversationAlsoGetsABreakpointOnTheLastMessage()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"system\":[{\"type\":\"text\",\"text\":\"S\"}],\"messages\":["
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"A\"}]},"
            + "{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"B\"}]}]}");

        JsonNode node = JsonNode.Parse(marked)!;
        JsonArray messages = (JsonArray)node["messages"]!;

        Assert.Equal("ephemeral", (string?)node["system"]![0]!["cache_control"]!["type"]);
        Assert.Equal(
            "ephemeral",
            (string?)((JsonArray)messages[^1]!["content"]!)[^1]!["cache_control"]!["type"]);
        Assert.Null(((JsonArray)messages[0]!["content"]!)[0]!["cache_control"]);
    }

    [Fact]
    public void ASingleMessageRequestOnlyCachesTheSystemNotTheLoneMessage()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"system\":[{\"type\":\"text\",\"text\":\"S\"}],\"messages\":["
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"A\"}]}]}");

        JsonNode node = JsonNode.Parse(marked)!;
        JsonArray messages = (JsonArray)node["messages"]!;

        Assert.Equal("ephemeral", (string?)node["system"]![0]!["cache_control"]!["type"]);
        Assert.Null(((JsonArray)messages[0]!["content"]!)[0]!["cache_control"]);
    }

    [Fact]
    public void AConversationWithHistoryAlsoMarksTheEndOfTheStableHistory()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"system\":[{\"type\":\"text\",\"text\":\"S\"}],\"messages\":["
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Q1\"}]},"
            + "{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"A1\"}]},"
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"CTX Q2\"}]}]}");

        JsonArray messages = (JsonArray)JsonNode.Parse(marked)!["messages"]!;

        Assert.Null(((JsonArray)messages[0]!["content"]!)[0]!["cache_control"]);
        Assert.Equal("ephemeral", (string?)((JsonArray)messages[1]!["content"]!)[0]!["cache_control"]!["type"]);
        Assert.Equal("ephemeral", (string?)((JsonArray)messages[2]!["content"]!)[0]!["cache_control"]!["type"]);
    }

    [Fact]
    public void AThinkingBlockNeverCarriesTheBreakpoint()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"system\":[{\"type\":\"text\",\"text\":\"S\"}],\"messages\":["
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Q1\"}]},"
            + "{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"A1\"},{\"type\":\"thinking\",\"thinking\":\"T\"}]},"
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Q2\"}]}]}");

        JsonArray assistant = (JsonArray)JsonNode.Parse(marked)!["messages"]![1]!["content"]!;

        Assert.Equal("ephemeral", (string?)assistant[0]!["cache_control"]!["type"]);
        Assert.Null(assistant[1]!["cache_control"]);
    }

    [Fact]
    public void TheMarkupNeverGoesPastTheFourBreakpointsAnthropicAllows()
    {
        string marked = AnthropicCacheMarkup.Mark(
            "{\"tools\":[{\"name\":\"a\",\"cache_control\":{\"type\":\"ephemeral\"}},"
            + "{\"name\":\"b\",\"cache_control\":{\"type\":\"ephemeral\"}}],"
            + "\"system\":[{\"type\":\"text\",\"text\":\"S\"}],\"messages\":["
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Q1\"}]},"
            + "{\"role\":\"assistant\",\"content\":[{\"type\":\"text\",\"text\":\"A1\"}]},"
            + "{\"role\":\"user\",\"content\":[{\"type\":\"text\",\"text\":\"Q2\"}]}]}");

        int stamped = marked.Split("cache_control").Length - 1;

        Assert.Equal(4, stamped);
    }

    [Fact]
    public void CacheMarkupPreservesEverySignedBlockAndOnlyAddsTheOriginalBreakpoints()
    {
        const string Body = """
            {
              "model":"claude-test",
              "tools":[{"name":"save","input_schema":{"type":"object"},"cache_control":{"type":"ephemeral","ttl":"1h"}}],
              "system":"中文系统<&>提示",
              "thinking":{"type":"adaptive","display":"summarized"},
              "output_config":{"effort":"high","format":{"type":"json_schema","schema":{"type":"object"}}},
              "speed":"fast",
              "messages":[
                {"role":"user","content":[{"type":"text","text":"问题一"}]},
                {"role":"assistant","content":[
                  {"type":"text","text":"答复\\n原文"},
                  {"type":"thinking","thinking":"完整思考","signature":"Ab+/=\\u4e2d\r\n"},
                  {"type":"redacted_thinking","data":"AQ+/=0123456789"}
                ]},
                {"role":"user","content":"问题二：😀"}
              ]
            }
            """;

        JsonObject expected = Assert.IsType<JsonObject>(JsonNode.Parse(Body));
        JsonArray originalAssistant = Assert.IsType<JsonArray>(expected["messages"]![1]!["content"]);
        string signedThought = originalAssistant[1]!.ToJsonString();
        string redacted = originalAssistant[2]!.ToJsonString();

        expected["system"] = new JsonArray(new JsonObject
        {
            ["type"] = "text",
            ["text"] = "中文系统<&>提示",
            ["cache_control"] = new JsonObject { ["type"] = "ephemeral" }
        });
        originalAssistant[0]!["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
        expected["messages"]![2]!["content"] = new JsonArray(new JsonObject
        {
            ["type"] = "text",
            ["text"] = "问题二：😀",
            ["cache_control"] = new JsonObject { ["type"] = "ephemeral" }
        });

        JsonObject actual = Assert.IsType<JsonObject>(JsonNode.Parse(AnthropicCacheMarkup.Mark(Body)));

        Assert.True(JsonNode.DeepEquals(expected, actual));
        Assert.Equal(signedThought, actual["messages"]![1]!["content"]![1]!.ToJsonString());
        Assert.Equal(redacted, actual["messages"]![1]!["content"]![2]!.ToJsonString());
    }

    [Fact]
    public void FourExistingBreakpointsKeepTheEntireRequestByteForByte()
    {
        const string Body = """
            { "tools": [
              {"name":"a","cache_control":{"type":"ephemeral"}},
              {"name":"b","cache_control":{"type":"ephemeral"}},
              {"name":"c","cache_control":{"type":"ephemeral"}},
              {"name":"d","cache_control":{"type":"ephemeral"}}
            ], "system":"保持原样", "messages":[
              {"role":"user","content":"问"},
              {"role":"assistant","content":"答"},
              {"role":"user","content":"再问"}
            ] }
            """;

        Assert.Same(Body, AnthropicCacheMarkup.Mark(Body));
    }

    [Theory]
    [InlineData("thinking", "thinking")]
    [InlineData("redacted_thinking", "data")]
    public void AHistoryMadeOnlyOfProtectedBlocksIsNeverGivenABreakpoint(string type, string field)
    {
        JsonObject body = new()
        {
            ["messages"] = new JsonArray(
                new JsonObject { ["role"] = "user", ["content"] = "前问" },
                new JsonObject
                {
                    ["role"] = "assistant",
                    ["content"] = new JsonArray(new JsonObject
                    {
                        ["type"] = type,
                        [field] = "保留原始内容+/=",
                        ["signature"] = "保持签名"
                    })
                },
                new JsonObject { ["role"] = "user", ["content"] = "后问" })
        };
        string before = body["messages"]![1]!.ToJsonString();
        JsonNode after = JsonNode.Parse(AnthropicCacheMarkup.Mark(body.ToJsonString()))!;

        Assert.Equal(before, after["messages"]![1]!.ToJsonString());
        Assert.Equal("ephemeral", (string?)after["messages"]![2]!["content"]![0]!["cache_control"]!["type"]);
        Assert.Equal("前问", (string?)after["messages"]![0]!["content"]);
    }
}
