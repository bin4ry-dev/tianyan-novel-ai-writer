using System.Globalization;
using global::TY.Framework.General.Language;
using Xunit;

namespace TY.Tests.Framework.General.Language;

public class LanguageCatalogShapeTests
{
    [Fact]
    public void TheCatalogShipsSimplifiedChineseAndEnglishWithChineseAsFallback()
    {
        Assert.Equal(2, LanguageCatalog.All.Count);
        Assert.Equal(LanguageCatalog.ChineseSimplified, LanguageCatalog.Fallback.Tag);
        Assert.NotNull(LanguageCatalog.Find(LanguageCatalog.English));
    }

    [Fact]
    public void FollowSystemIsKnownAndResolvesToAShippedEntry()
    {
        Assert.True(LanguageCatalog.IsKnown(LanguageCatalog.FollowSystemTag));
        Assert.Contains(LanguageCatalog.Resolve(LanguageCatalog.FollowSystemTag), LanguageCatalog.All);
    }

    [Fact]
    public void AnUnknownTagIsNotKnownAndResolvesToTheFallback()
    {
        Assert.False(LanguageCatalog.IsKnown("qbc"));
        Assert.Equal(LanguageCatalog.Fallback, LanguageCatalog.Resolve("qbc"));
    }

    [Fact]
    public void MatchWalksUpToTheNearestShippedCulture()
    {
        LanguageEntry hit = LanguageCatalog.Match(CultureInfo.GetCultureInfo("en-US"));

        Assert.Equal(LanguageCatalog.English, hit.Tag);
    }
}
