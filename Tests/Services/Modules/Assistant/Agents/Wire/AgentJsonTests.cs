using System;
using System.Text.Json;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentJsonTests
{
    private static AgentReading Read(string body)
    {
        AgentReading? read = AgentJson.Read(body);

        Assert.NotNull(read);

        return read.Value;
    }

    [Fact]
    public void NothingComesBackFromAnEmptyAnswer()
    {
        Assert.Null(AgentJson.Read(string.Empty));
        Assert.Null(AgentJson.Read("   \n  "));
    }

    [Fact]
    public void AWholeObjectIsReadAsIs()
    {
        AgentReading reading = Read("{\"title\":\"拆解\",\"Keywords\":\"灵异\"}");

        Assert.Equal(AgentOutputShape.Parsed, reading.Shape);
        Assert.Equal("拆解", reading.Value.GetProperty("title").GetString());
    }

    [Fact]
    public void AnObjectCutOffInsideALongFieldKeepsTheWholeFieldsAndDropsTheHalfOne()
    {
        AgentReading reading = Read(
            "{\"title\":\"《恐怖复苏》拆解\",\"Keywords\":\"灵异复苏;都市恐怖\","
            + "\"WorldBuildingMethod\":\"采用现实世界加渐进式灵异复苏的双层构建，表层是校园日常");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal(JsonValueKind.Object, reading.Value.ValueKind);
        Assert.Equal("《恐怖复苏》拆解", reading.Value.GetProperty("title").GetString());
        Assert.Equal("灵异复苏;都市恐怖", reading.Value.GetProperty("Keywords").GetString());

        Assert.False(
            reading.Value.TryGetProperty("WorldBuildingMethod", out _),
            "被截断的半句字段要整格丢掉，让校验照常报缺失，下一轮才会重新问它");
    }

    [Fact]
    public void ARowListCutOffHalfwayKeepsTheRowsThatClosed()
    {
        AgentReading reading = Read("{\"entries\":[{\"index\":1,\"title\":\"叶重霄\"},{\"index\":2,\"tit");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);

        JsonElement rows = reading.Value.GetProperty("entries");

        Assert.Equal(1, rows.GetArrayLength());
        Assert.Equal("叶重霄", rows[0].GetProperty("title").GetString());
    }

    [Fact]
    public void AFencedObjectIsUnwrapped()
    {
        AgentReading reading = Read("```json\n{\"title\":\"拆解\"}\n```");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal("拆解", reading.Value.GetProperty("title").GetString());
    }

    [Fact]
    public void AnObjectWrappedInChatterIsStillFound()
    {
        AgentReading reading = Read("好的，这是结果：\n{\"title\":\"拆解\"}\n希望有帮助。");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal("拆解", reading.Value.GetProperty("title").GetString());
    }

    [Fact]
    public void SingleQuotesAndFullWidthPunctuationAreNormalized()
    {
        AgentReading reading = Read("{'title'：'拆解'，'Keywords'：'灵异'}");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal("拆解", reading.Value.GetProperty("title").GetString());
        Assert.Equal("灵异", reading.Value.GetProperty("Keywords").GetString());
    }

    [Fact]
    public void ATrailingCommaIsDropped()
    {
        AgentReading reading = Read("{\"title\":\"拆解\",\"Keywords\":\"灵异\",}");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal("灵异", reading.Value.GetProperty("Keywords").GetString());
    }

    [Fact]
    public void ARawNewlineInsideAStringIsEscapedInsteadOfBreakingTheParse()
    {
        AgentReading reading = Read("{\"title\":\"上半句\n下半句\"}");

        Assert.Equal(AgentOutputShape.Salvaged, reading.Shape);
        Assert.Equal("上半句\n下半句", reading.Value.GetProperty("title").GetString());
    }

    [Fact]
    public void ABareArrayIsRead()
    {
        AgentReading reading = Read("[{\"title\":\"甲\"},{\"title\":\"乙\"}]");

        Assert.Equal(AgentOutputShape.Parsed, reading.Shape);
        Assert.Equal(2, reading.Value.GetArrayLength());
    }

    [Fact]
    public void PlainProseComesBackMarkedAsUnparsed()
    {
        AgentReading reading = Read("这本书的写法很有意思，我先说世界观。");

        Assert.Equal(AgentOutputShape.Unparsed, reading.Shape);
        Assert.Equal(JsonValueKind.String, reading.Value.ValueKind);
    }
}
