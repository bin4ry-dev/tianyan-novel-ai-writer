using System.Linq;
using System.Windows.Media;
using global::TY.Framework.Appearance.Typography;
using Xunit;

namespace TY.Tests.Framework.Appearance.Typography;

public class TypographyScaleShapeTests
{
    [Fact]
    public void TheBaseStepSitsAtZeroOffsetSoTheConfiguredSizeIsUsedVerbatim()
    {
        TypographyStep baseStep = Assert.Single(
            TypographyScale.Steps,
            step => step.Key == TypographyScale.BaseKey);

        Assert.Equal(0, baseStep.Offset);
    }

    [Fact]
    public void SmallStepsSitBelowTheBaseAndLargeStepsAboveIt()
    {
        double baseOffset = TypographyScale.Steps.Single(step => step.Key == TypographyScale.BaseKey).Offset;

        Assert.Contains(TypographyScale.Steps, step => step.Offset < baseOffset);
        Assert.Contains(TypographyScale.Steps, step => step.Offset > baseOffset);
        Assert.Equal(
            TypographyScale.Steps.Count,
            TypographyScale.Steps.Select(step => step.Key).Distinct().Count());
    }

    [Fact]
    public void EveryWeightOptionResolvesToItsFontWeight()
    {
        foreach (TypographyWeightOption option in TypographyScale.Weights)
        {
            Assert.Equal(option.Value, TypographyScale.ResolveWeight(option.Weight));
        }
    }

    [Fact]
    public void BlankFamilyFallsBackToTheDefault()
    {
        Assert.Equal(TypographyScale.DefaultFamily, TypographyScale.Resolve("  ").Source);
        Assert.Equal(TypographyScale.MonoFamily, TypographyScale.ResolveMono(string.Empty).Source);
    }
}
