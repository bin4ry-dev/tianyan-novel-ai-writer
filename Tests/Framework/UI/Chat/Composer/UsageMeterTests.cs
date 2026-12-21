using System;
using global::TY.Framework.Common.Helpers.Tokens;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class UsageMeterTests
{
    private const int Budget = 128_000;

    [Fact]
    public void AThousandKeystrokesInsideOneWindowOnlyEstimateOnce()
    {
        UsageMeter meter = Create(out _);

        for (int index = 1; index <= 1000; index++)
        {
            meter.Draft(new string('字', index));
        }

        Assert.Equal(1, meter.Estimates);
        Assert.Equal(1, meter.Used);
    }

    [Fact]
    public void StoppingForThreeHundredMillisecondsEstimatesAgain()
    {
        UsageMeter meter = Create(out FixedClock clock);

        meter.Draft("写一个反派法师");

        clock.Advance(TimeSpan.FromMilliseconds(UsageMeter.IdleMilliseconds));

        meter.Draft("写一个反派法师，跟主角是师兄弟");

        Assert.Equal(2, meter.Estimates);
        Assert.Equal(new TokenCounter().Estimate("写一个反派法师，跟主角是师兄弟"), meter.Used);
    }

    [Fact]
    public void TheDenominatorIsWhateverCameAlongWithTheUsage()
    {
        UsageMeter meter = Create(out _);

        meter.Measure(1_200, Budget);

        Assert.Equal(Budget, meter.Budget);
        Assert.Equal("1.2K / 128K", meter.Display);
    }

    [Fact]
    public void TheRealCountReplacesTheEstimate()
    {
        UsageMeter meter = Create(out _);

        meter.Draft("写一个反派法师");

        long estimated = meter.Used;

        Assert.True(estimated is > 0 and < 100, $"估出来是 {estimated}");

        meter.Measure(4_096, Budget);

        Assert.Equal(4_096, meter.Used);
        Assert.Equal("4.1K / 128K", meter.Display);
    }

    [Fact]
    public void EightyPercentOfTheBudgetTurnsTheWarningOn()
    {
        UsageMeter meter = Create(out _);

        meter.Measure(Budget / 2, Budget);

        Assert.False(meter.IsWarning);

        meter.Measure(Budget / 100 * 80, Budget);

        Assert.True(meter.IsWarning);
    }

    [Fact]
    public void AnInputThatShrinksAfterFillingTheBudgetCountsAsCompacted()
    {
        UsageMeter meter = Create(out _);

        meter.Measure(Budget, Budget);

        Assert.False(meter.IsCompacted);

        meter.Measure(40_000, Budget);

        Assert.True(meter.IsCompacted);
    }

    [Fact]
    public void AnInputThatKeepsGrowingIsNotACompaction()
    {
        UsageMeter meter = Create(out _);

        meter.Measure(40_000, Budget);
        meter.Measure(80_000, Budget);

        Assert.False(meter.IsCompacted);
    }

    [Fact]
    public void SwitchingConversationsPutsTheMeterBackToUnknown()
    {
        UsageMeter meter = Create(out _);

        meter.Measure(Budget, Budget);
        meter.Measure(1_000, Budget);
        meter.Reset();

        Assert.Equal(0, meter.Used);
        Assert.Equal(0, meter.Budget);
        Assert.False(meter.IsWarning);
        Assert.False(meter.IsCompacted);
        Assert.Equal("0", meter.Display);
    }

    private static UsageMeter Create(out FixedClock clock)
    {
        clock = new FixedClock();

        return new UsageMeter(new TokenCounter(), clock);
    }
}
