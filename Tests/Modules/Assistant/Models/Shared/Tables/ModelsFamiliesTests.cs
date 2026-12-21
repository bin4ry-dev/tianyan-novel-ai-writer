using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using global::TY.Modules.Assistant.Models;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class ModelsFamiliesTests
{
    [Fact]
    public void NoTwoFamilyWordsCanMatchEachOtherSoOneIdNeverHitsTwoRows()
    {
        foreach (ModelFamily left in ModelFamilies.All)
        {
            foreach (ModelFamily right in ModelFamilies.All)
            {
                if (ReferenceEquals(left, right))
                {
                    continue;
                }

                Assert.False(
                    ModelFamilies.Matches(left.Word, right.Word),
                    $"系列词 {left.Word} 会命中 {right.Word}，一个 id 就会命中两行");
            }
        }
    }

    [Fact]
    public void FamilyWordsAreUniqueAndAsciiLowercase()
    {
        string[] words = [.. ModelFamilies.All.Select(family => family.Word)];

        Assert.Equal(words.Length, words.Distinct(StringComparer.Ordinal).Count());
        Assert.All(words, word => Assert.Equal(word.ToLowerInvariant(), word));
        Assert.All(words, word => Assert.True(word.All(char.IsAsciiLetterOrDigit)));
    }

    [Fact]
    public void TheTableNeverPromisesATopTierBecauseThatMovesEveryGeneration()
    {
        foreach (ModelFamily family in ModelFamilies.All)
        {
            Assert.DoesNotContain(ReasoningEfforts.Max, family.Efforts);
            Assert.DoesNotContain(ReasoningEfforts.ExtraHigh, family.Efforts);
        }
    }

    [Theory]
    [InlineData("claude-3-opus-20240229", "opus")]
    [InlineData("claude-sonnet-5", "sonnet")]
    [InlineData("anthropic/claude-opus-4.6", "opus")]
    [InlineData("hy4-preview", "hy")]
    [InlineData("qwen3.8-max", "qwen")]
    [InlineData("doubao-seed-2-1-pro-260628", "doubao")]
    public void SeriesWordsSurviveRenamesGatewayPrefixesAndVersionDigits(string id, string expected)
    {
        ModelFamily? family = ModelFamilies.Match(id);

        Assert.NotNull(family);
        Assert.Equal(expected, family.Word);
    }

    [Fact]
    public void APlainContainsWouldOverMatchSoWordSplittingIsUsed()
    {
        Assert.Null(ModelFamilies.Match("some-plus-model"));
        Assert.Null(ModelFamilies.Match("llama-3-70b"));
    }

    [Fact]
    public void AnUnknownIdFallsBackToASmallContextAndNothingSupported()
    {
        ModelFacts facts = ModelFamilies.Fallback("完全没见过的模型", ModelKind.Chat);

        Assert.Equal(ModelFamilies.UnknownContext, facts.Context);
        Assert.False(facts.Tools);
        Assert.False(facts.Vision);
        Assert.Equal(TemperatureSupport.Unknown, facts.Temperature);
        Assert.Empty(ModelFamilies.FallbackControls("完全没见过的模型"));
    }

    [Fact]
    public void AKnownSeriesFallsBackToItsConservativeRow()
    {
        ModelFacts facts = ModelFamilies.Fallback("claude-opus-9", ModelKind.Chat);

        Assert.Equal(1_000_000, facts.Context);
        Assert.True(facts.Tools);
        Assert.True(facts.Vision);
        Assert.NotEmpty(ModelFamilies.FallbackControls("claude-opus-9"));
    }
}
