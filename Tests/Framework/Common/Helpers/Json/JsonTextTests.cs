using System;
using System.IO;
using System.Text;
using System.Text.Json;
using global::TY.Framework.Common.Helpers.Json;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Json;

public class JsonTextTests
{
    private const string Chinese = "佛前献花";

    private static JsonElement Parse(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);

        return document.RootElement.Clone();
    }

    private static JsonElement EscapedByDefaultWriter(string value)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("Author", value);
            writer.WriteEndObject();
        }

        return Parse(Encoding.UTF8.GetString(buffer.ToArray()));
    }

    [Fact]
    public void TheDefaultWriterIsWhatTurnsChineseIntoEscapesInTheFirstPlace()
    {
        JsonElement escaped = EscapedByDefaultWriter(Chinese);

        Assert.Contains("\\u4F5B", escaped.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Chinese, escaped.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(Chinese, escaped.GetProperty("Author").GetString());
    }

    [Fact]
    public void RenderingForTheModelHandsBackRealCharactersEvenWhenTheInputWasEscaped()
    {
        string rendered = JsonText.Readable(EscapedByDefaultWriter(Chinese));

        Assert.Contains(Chinese, rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void WritingAnElementThroughOurOptionsReencodesItInsteadOfCopyingRawBytes()
    {
        JsonElement escaped = EscapedByDefaultWriter(Chinese);

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            escaped.WriteTo(writer);
        }

        string written = Encoding.UTF8.GetString(buffer.ToArray());

        Assert.Contains(Chinese, written, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", written, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUndefinedElementRendersAsNothingRatherThanThrowing()
    {
        Assert.Equal(string.Empty, JsonText.Readable(default));
    }

    [Fact]
    public void TheQuotesAndBackslashesThatJsonActuallyNeedsStayEscaped()
    {
        string rendered = JsonText.Readable(Parse("{\"a\":\"引号\\\"与\\\\反斜杠\"}"));

        Assert.Contains("\\\"", rendered, StringComparison.Ordinal);
        Assert.Contains("\\\\", rendered, StringComparison.Ordinal);
        Assert.Contains("引号", rendered, StringComparison.Ordinal);
        Assert.Equal("引号\"与\\反斜杠", Parse(rendered).GetProperty("a").GetString());
    }

    [Fact]
    public void ANewlineInsideAStringStaysEscapedSoTheJsonKeepsParsing()
    {
        string rendered = JsonText.Readable(Parse("{\"a\":\"上半句\\n下半句\"}"));

        Assert.Contains("\\n", rendered, StringComparison.Ordinal);
        Assert.Equal("上半句\n下半句", Parse(rendered).GetProperty("a").GetString());
    }

    [Fact]
    public void NestedObjectsAndArraysComeOutUnescapedAllTheWayDown()
    {
        string rendered = JsonText.Readable(Parse(
            "{\"rows\":[{\"\\u6807\\u9898\":\"\\u53F6\\u91CD\\u9704\"}]}"));

        Assert.Contains("标题", rendered, StringComparison.Ordinal);
        Assert.Contains("叶重霄", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", rendered, StringComparison.Ordinal);
    }
}
