using System;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksTokensTests
{
    [Fact]
    public void AnEmptyInputCostsNothingAndAnythingElseCostsAtLeastTheOverhead()
    {
        Assert.Equal(0, WorkTokens.Estimate());
        Assert.Equal(0, WorkTokens.Estimate(string.Empty));
        Assert.Equal(0, WorkTokens.Estimate(string.Empty, string.Empty));
        Assert.Equal(0, WorkTokens.ForChars(0));
        Assert.Equal(0, WorkTokens.ForChars(-1));

        Assert.True(WorkTokens.Estimate("a") >= WorkTokens.Overhead);
        Assert.True(WorkTokens.Estimate("字") >= WorkTokens.Overhead);
    }

    [Fact]
    public void EveryChineseCharacterCountsAsAWholeTokenInsteadOfThreeQuarters()
    {
        string prose = new('字', 1_000);

        Assert.Equal(1_000 + WorkTokens.Overhead, WorkTokens.Estimate(prose));
        Assert.True(WorkTokens.Estimate(prose) > prose.Length * 3 / 4);
    }

    [Fact]
    public void AsciiRunsRoundUpSoAShortRunIsNeverCountedAsZero()
    {
        Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate("a"));
        Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate("abcd"));
        Assert.Equal(2 + WorkTokens.Overhead, WorkTokens.Estimate("abcde"));
        Assert.Equal(
            (400 / WorkTokens.NarrowPerToken) + WorkTokens.Overhead,
            WorkTokens.Estimate(new string('a', 400)));
    }

    [Fact]
    public void ChinesePunctuationAndFullWidthSpacesAreNotFreeEither()
    {
        foreach (string mark in new[] { "。", "，", "、", "：", "「", "》", "　" })
        {
            Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate(mark));
        }

        Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate(" "));
        Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate("\n\n\n\n"));
    }

    [Fact]
    public void AMixedRunIsTheChineseCharactersPlusTheRoundedUpAsciiRun()
    {
        const string Mixed = "第七章 Chapter Seven 剑光过后";

        int wide = Mixed.Count(letter => !char.IsAscii(letter));
        int narrow = Mixed.Length - wide;

        Assert.Equal(
            wide + ((narrow + WorkTokens.NarrowPerToken - 1) / WorkTokens.NarrowPerToken) + WorkTokens.Overhead,
            WorkTokens.Estimate(Mixed));
    }

    [Fact]
    public void JsonAndXmlWrappingIsCountedByItsOwnCharactersNotIgnored()
    {
        const string Json = "{\"query\":\"写这一章\",\"scopeId\":\"Chapter-0007\"}";
        const string Xml = "<references>\n{\"World\":[]}\n</references>";

        Assert.True(WorkTokens.Estimate(Json) > WorkTokens.Estimate("写这一章"));
        Assert.True(WorkTokens.Estimate(Xml) > WorkTokens.Estimate("{\"World\":[]}"));

        int pooled = WorkTokens.Estimate(Json, Xml);
        int apart = WorkTokens.Estimate(Json) + WorkTokens.Estimate(Xml) - WorkTokens.Overhead;

        Assert.True(pooled <= apart, "合并计量不该比分开计量还高");
        Assert.True(apart - pooled <= 2, "合并计量与分开计量只差各段 ASCII 的进位");
    }

    [Fact]
    public void ALongProperNameCostsOneTokenPerCharacterNotOnePerName()
    {
        const string Name = "青冥剑宗第七代掌教真人";

        Assert.Equal(Name.Length + WorkTokens.Overhead, WorkTokens.Estimate(Name));
    }

    [Fact]
    public void ACharacterOutsideTheBasicPlaneCountsOnceNotTwice()
    {
        string beyond = char.ConvertFromUtf32(0x20B9F);

        Assert.Equal(2, beyond.Length);
        Assert.Equal(1 + WorkTokens.Overhead, WorkTokens.Estimate(beyond));

        string pair = string.Concat(beyond, beyond);

        Assert.Equal(2 + WorkTokens.Overhead, WorkTokens.Estimate(pair));
    }

    [Fact]
    public void AHalfSurrogateOnItsOwnStillCountsAsOneAndNeverWalksOffTheEnd()
    {
        string lone = "剑" + char.ConvertFromUtf32(0x20B9F)[0];

        Assert.Equal(2 + WorkTokens.Overhead, WorkTokens.Estimate(lone));
    }

    [Fact]
    public void TheWordsFormIsTheSameConservativeRateTheProseItselfWouldCost()
    {
        Assert.Equal(WorkTokens.Estimate(new string('字', 3_000)), WorkTokens.ForWords(3_000));
        Assert.True(WorkTokens.ForWords(4_000) > 4_000 * 3 / 4);
        Assert.Equal(0, WorkTokens.ForWords(0));
    }

    [Fact]
    public void EveryKindOfContentIsChargedAtLeastOneTokenPerNonAsciiCharacter()
    {
        string[] kinds =
        [
            new string('字', 500),
            new string('a', 500),
            "第七章 Chapter Seven 剑光过后，山门只剩雪。",
            "{\"query\":\"写这一章\"}",
            "<task>\n正文\n</task>",
            "　　「你要走？」他问。"
        ];

        foreach (string body in kinds)
        {
            int wide = body.Count(letter => !char.IsAscii(letter));

            Assert.True(
                WorkTokens.Estimate(body) >= wide + WorkTokens.Overhead,
                "这一类内容的中文字没按一字一 token 计：" + body[..Math.Min(20, body.Length)]);
        }

        Assert.True(
            WorkTokens.Estimate(new string('字', 500)) > (500 * 3 / 4) + 1,
            "纯中文没有比旧的四分之三口径更保守");
    }
}
