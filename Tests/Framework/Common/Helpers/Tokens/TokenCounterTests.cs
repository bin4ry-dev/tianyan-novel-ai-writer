using global::TY.Framework.Common.Helpers.Tokens;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Tokens;

public class TokenCounterTests
{
    private readonly TokenCounter _counter = new();

    [Fact]
    public void NothingCostsNothing()
    {
        Assert.Equal(0, _counter.Estimate(string.Empty));
    }

    [Fact]
    public void EveryChineseCharacterCountsAsOneToken()
    {
        Assert.Equal(6, _counter.Estimate("一个反派法师啊"[..6]));
        Assert.Equal(4, _counter.Estimate("反派法师"));
    }

    [Fact]
    public void LatinTextIsFoldedFourCharactersToAToken()
    {
        Assert.Equal(1, _counter.Estimate("abcd"));
        Assert.Equal(2, _counter.Estimate("abcde"));
    }

    [Fact]
    public void MixedTextAddsTheTwoHalvesTogether()
    {
        Assert.Equal(5, _counter.Estimate("法师abcd法师"));
    }

    [Fact]
    public void FullWidthPunctuationCountsWithTheWideHalf()
    {
        Assert.Equal(2, _counter.Estimate("法师，"[..2]));
        Assert.Equal(3, _counter.Estimate("法师，"));
    }
}
