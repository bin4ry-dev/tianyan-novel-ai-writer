using System;
using System.Globalization;
using global::TY.Framework.Common.Helpers.Versioning;
using Xunit;

namespace TY.Tests.Framework.Common.Helpers.Versioning;

public class AppVersionTests
{
    [Theory]
    [InlineData("1.2", 1, 2, 0)]
    [InlineData("1.2.3", 1, 2, 3)]
    [InlineData("1.2.3.4", 1, 2, 3)]
    [InlineData(" 1.2.3 ", 1, 2, 3)]
    public void TwoToFourSegmentsParseIntoThree(string text, int major, int minor, int patch)
    {
        Assert.True(AppVersion.TryParse(text, out AppVersion version));
        Assert.Equal(new AppVersion(major, minor, patch, string.Empty), version);
    }

    [Fact]
    public void BuildMetadataIsDroppedSoSourceRevisionIdDoesNotLeakIn()
    {
        Assert.True(AppVersion.TryParse("0.1.0+9f2c1ab", out AppVersion version));
        Assert.Equal("0.1.0", version.ToString());
        Assert.False(version.IsPreRelease);
    }

    [Fact]
    public void PreReleaseSuffixSurvivesTheRoundTrip()
    {
        Assert.True(AppVersion.TryParse("0.2.0-beta.1", out AppVersion version));
        Assert.True(version.IsPreRelease);
        Assert.Equal("beta.1", version.PreRelease);
        Assert.Equal("0.2.0-beta.1", version.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("1")]
    [InlineData("1.2.3.4.5")]
    [InlineData("1.二.3")]
    [InlineData("1.-2.3")]
    [InlineData("1.2.3-")]
    [InlineData("v1.2.3")]
    public void UnparsableTextFallsBackToZeroInsteadOfThrowing(string? text)
    {
        Assert.False(AppVersion.TryParse(text, out AppVersion version));
        Assert.Equal(AppVersion.Zero, version);
    }

    [Fact]
    public void HigherNumbersSortAbove()
    {
        Assert.True(Parse("1.0.0").CompareTo(Parse("0.9.9")) > 0);
        Assert.True(Parse("1.1.0").CompareTo(Parse("1.0.9")) > 0);
        Assert.True(Parse("1.0.2").CompareTo(Parse("1.0.1")) > 0);
        Assert.Equal(0, Parse("1.0.1").CompareTo(Parse("1.0.1")));
    }

    [Fact]
    public void APreReleaseSortsBelowTheReleaseItLeadsTo()
    {
        Assert.True(Parse("1.0.0-beta.1").CompareTo(Parse("1.0.0")) < 0);
        Assert.True(Parse("1.0.0").CompareTo(Parse("1.0.0-beta.1")) > 0);
        Assert.True(Parse("1.0.0-beta.2").CompareTo(Parse("1.0.0-beta.1")) > 0);
    }

    [Fact]
    public void ComparingWithNothingPutsAnyVersionAbove()
    {
        Assert.True(AppVersion.Zero.CompareTo(null) > 0);
    }

    [Fact]
    public void CurrentComesFromTheAssemblyAndIsNotZero()
    {
        Assert.NotEqual(AppVersion.Zero, AppVersion.Current);
        Assert.True(AppVersion.TryParse(AppVersion.Current.ToString(), out AppVersion parsed));
        Assert.Equal(AppVersion.Current, parsed);
    }

    [Fact]
    public void TextIsInvariantSoTheFeedComparisonNeverDependsOnRegion()
    {
        CultureInfo original = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ar-SA");

            Assert.Equal("1.2.3", new AppVersion(1, 2, 3, string.Empty).ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    private static AppVersion Parse(string text)
    {
        Assert.True(AppVersion.TryParse(text, out AppVersion version));

        return version;
    }
}
