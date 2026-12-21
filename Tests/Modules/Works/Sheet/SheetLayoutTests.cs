using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Sheet;

public class SheetLayoutTests
{
    [Fact]
    public void AnalysisSourceRowPacksAuthorGenreScopeIntoOneRowAndTagsBelow()
    {
        SheetField author = Field(WorkDomains.AnalysisKey, "Author");
        SheetField genre = Field(WorkDomains.AnalysisKey, "Genre");
        SheetField scope = Field(WorkDomains.AnalysisKey, "SourceScope");
        SheetField keywords = Field(WorkDomains.AnalysisKey, "Keywords");

        string group = Row(WorkDomains.AnalysisKey, "Author").GroupName;

        string[] source = WorkFields.For(WorkDomains.AnalysisKey)
            .Where(row => row.GroupName == group)
            .Select(row => row.Key)
            .ToArray();

        Assert.Equal(["Author", "Genre", "SourceScope", "Keywords"], source);
        Assert.Equal(0.25, author.WidthFraction);
        Assert.Equal(0.25, genre.WidthFraction);
        Assert.Equal(0.5, scope.WidthFraction);
        Assert.Equal(1.0, keywords.WidthFraction);
        Assert.Equal(1.0, author.WidthFraction + genre.WidthFraction + scope.WidthFraction);
    }

    [Fact]
    public void OtherBusinessesStayFullWidthByDefault()
    {
        Assert.All(
            WorkFields.For(WorkDomains.PlaceKey),
            row => Assert.Equal(WorkFieldWidth.Full, row.Width));

        Assert.All(
            WorkFields.For(WorkDomains.FactionKey),
            row => Assert.Equal(WorkFieldWidth.Full, row.Width));

        Assert.Equal(1.0, Field(WorkDomains.WorldKey, "OneLineSummary").WidthFraction);
    }

    [Fact]
    public void MaterialOverviewPairsSourceWithGenreAndKeepsTheProseFull()
    {
        Assert.Equal(WorkFieldWidth.TwoThirds, Row(WorkDomains.MaterialKey, "SourceBook").Width);
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.MaterialKey, "Genre").Width);
        Assert.Equal(2.0 / 3.0, Field(WorkDomains.MaterialKey, "SourceBook").WidthFraction);
        Assert.Equal(1.0 / 3.0, Field(WorkDomains.MaterialKey, "Genre").WidthFraction);
        Assert.Equal(1.0, Field(WorkDomains.MaterialKey, "Synopsis").WidthFraction);
        Assert.Equal(1.0, Field(WorkDomains.MaterialKey, "OverallIdea").WidthFraction);
    }

    [Fact]
    public void CharacterBasicInfoPutsIdentityWithGenderAndAge()
    {
        string[] basic = WorkFields.For(WorkDomains.CharacterKey)
            .TakeWhile(row => row.Kind != WorkFieldKind.Table)
            .Select(row => row.Key)
            .ToArray();

        Assert.Equal(
            ["Gender", "Age", "Identity", "HairColor", "EyeColor", "Appearance", "Origin", "Personality"],
            basic);
    }

    [Fact]
    public void CharacterBasicInfoPacksThreeThenTwoThenSingleRows()
    {
        Assert.All(
            new[] { "Gender", "Age", "Identity" },
            key =>
            {
                WorkFieldRow row = Row(WorkDomains.CharacterKey, key);

                Assert.Equal(WorkFieldWidth.Third, row.Width);
                Assert.True(row.SingleLine);
            });

        Assert.All(
            new[] { "HairColor", "EyeColor" },
            key =>
            {
                WorkFieldRow row = Row(WorkDomains.CharacterKey, key);

                Assert.Equal(WorkFieldWidth.Half, row.Width);
                Assert.True(row.SingleLine);
            });

        Assert.All(
            new[] { "Appearance", "Origin", "Personality" },
            key =>
            {
                WorkFieldRow row = Row(WorkDomains.CharacterKey, key);

                Assert.Equal(WorkFieldWidth.Full, row.Width);
                Assert.False(row.SingleLine);
            });
    }

    [Fact]
    public void CharacterTablesShareRowsWhereRequested()
    {
        Assert.All(
            new[] { "Target", "Type", "Emotion" },
            key => Assert.Equal(WorkFieldWidth.Third, Child(WorkDomains.CharacterKey, "Relations", key).Width));
        Assert.Equal(WorkFieldWidth.Full, Child(WorkDomains.CharacterKey, "Relations", "Note").Width);

        Assert.All(
            new[] { "Name", "Kind", "Level" },
            key => Assert.Equal(WorkFieldWidth.Third, Child(WorkDomains.CharacterKey, "Abilities", key).Width));
        Assert.Equal(WorkFieldWidth.Full, Child(WorkDomains.CharacterKey, "Abilities", "Note").Width);

        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.CharacterKey, "Possessions", "Name").Width);
        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.CharacterKey, "Possessions", "Kind").Width);
        Assert.Equal(WorkFieldWidth.Full, Child(WorkDomains.CharacterKey, "Possessions", "Note").Width);
    }

    [Fact]
    public void PlaceFeaturesPairsNameWithKind()
    {
        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.PlaceKey, "Features", "Name").Width);
        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.PlaceKey, "Features", "Kind").Width);
        Assert.Equal(WorkFieldWidth.Full, Child(WorkDomains.PlaceKey, "Features", "Note").Width);
    }

    [Fact]
    public void PlotOverviewPutsEventTypeStorylineStoryTimeOnOneRow()
    {
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.PlotKey, "EventType").Width);
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.PlotKey, "Storyline").Width);
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.PlotKey, "StoryTime").Width);
        Assert.True(Row(WorkDomains.PlotKey, "Storyline").SingleLine);
        Assert.True(Row(WorkDomains.PlotKey, "StoryTime").SingleLine);
    }

    [Fact]
    public void OutlinePremisePutsProtagonistAntagonistOnOneRow()
    {
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.OutlineKey, "Protagonist").Width);
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.OutlineKey, "Antagonist").Width);
    }

    [Fact]
    public void OutlineStructurePutsTotalCountsOnOneRowAsSingleLine()
    {
        WorkFieldRow volumes = Row(WorkDomains.OutlineKey, "TotalVolumeCount");
        WorkFieldRow chapters = Row(WorkDomains.OutlineKey, "TotalChapterCount");

        Assert.Equal(WorkFieldWidth.Half, volumes.Width);
        Assert.Equal(WorkFieldWidth.Half, chapters.Width);
        Assert.True(volumes.SingleLine);
        Assert.True(chapters.SingleLine);
    }

    [Fact]
    public void ChapterGoalsPutNumberAndThemeOnOneRow()
    {
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.ChapterKey, "ChapterNumber").Width);
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.ChapterKey, "Theme").Width);
        Assert.True(Row(WorkDomains.ChapterKey, "ChapterNumber").SingleLine);
        Assert.True(Row(WorkDomains.ChapterKey, "Theme").SingleLine);
    }

    [Fact]
    public void PlotParticipantsPutsPovAndDurationOnOneRowWithCastBelow()
    {
        string group = Row(WorkDomains.PlotKey, "PovCharacter").GroupName;

        string[] participants = WorkFields.For(WorkDomains.PlotKey)
            .Where(row => row.GroupName == group)
            .Select(row => row.Key)
            .ToArray();

        Assert.Equal(
            ["PovCharacter", "TimeDuration", "Characters", "Factions", "Place", WorkPlotFields.Wanted],
            participants);

        Assert.Equal(WorkFieldWidth.Half, Row(WorkDomains.PlotKey, "PovCharacter").Width);
        Assert.Equal(WorkFieldWidth.Half, Row(WorkDomains.PlotKey, "TimeDuration").Width);
        Assert.True(Row(WorkDomains.PlotKey, "TimeDuration").SingleLine);
        Assert.Equal(WorkFieldWidth.Full, Row(WorkDomains.PlotKey, "Characters").Width);
        Assert.Equal(WorkFieldWidth.Full, Row(WorkDomains.PlotKey, "Factions").Width);
        Assert.Equal(WorkFieldWidth.Full, Row(WorkDomains.PlotKey, "Place").Width);

        Assert.All(
            new[] { WorkPlotFields.WantedName, WorkPlotFields.WantedStanding },
            key =>
            {
                WorkFieldRow row = Child(WorkDomains.PlotKey, WorkPlotFields.Wanted, key);

                Assert.Equal(WorkFieldWidth.Third, row.Width);
                Assert.True(row.SingleLine);
            });

        Assert.Equal(
            WorkFieldWidth.Full,
            Child(WorkDomains.PlotKey, WorkPlotFields.Wanted, WorkPlotFields.WantedNote).Width);
    }

    [Fact]
    public void OutlineVolumeAllocationStacksTheNumbersThenPlotsAndQuota()
    {
        Assert.All(
            new[] { "Number", "StartChapter", "EndChapter" },
            key => Assert.Equal(
                WorkFieldWidth.Third,
                Child(WorkDomains.OutlineKey, "VolumeAllocation", key).Width));
        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.OutlineKey, "VolumeAllocation", "Plots").Width);
        Assert.Equal(WorkFieldWidth.Half, Child(WorkDomains.OutlineKey, "VolumeAllocation", "ChapterQuota").Width);
    }

    [Fact]
    public void BlueprintFlattensTheArcToTopLevelWithPovOnItsOwnRow()
    {
        Assert.Equal(WorkFieldWidth.Third, Row(WorkDomains.BlueprintKey, "Pov").Width);
        Assert.All(
            new[] { "Opening", "Development", "Turning", "Resolution" },
            key => Assert.Equal(WorkFieldWidth.Full, Row(WorkDomains.BlueprintKey, key).Width));
        Assert.Equal(WorkFieldFill.System, Row(WorkDomains.BlueprintKey, "Chapter").Fill);
    }

    [Fact]
    public void WorldSystemsPutsNameAndKindOnOneRow()
    {
        Assert.Equal(WorkFieldWidth.ThreeQuarters, Child(WorkDomains.WorldKey, "Systems", "Name").Width);
        Assert.True(Child(WorkDomains.WorldKey, "Systems", "Name").SingleLine);
        Assert.Equal(WorkFieldWidth.Quarter, Child(WorkDomains.WorldKey, "Systems", "Kind").Width);
    }

    private static WorkFieldRow Row(string domainKey, string key)
    {
        return Assert.Single(WorkFields.For(domainKey), row => row.Key == key);
    }

    private static WorkFieldRow Child(string domainKey, string tableKey, string key)
    {
        return Assert.Single(Row(domainKey, tableKey).Children, row => row.Key == key);
    }

    private static SheetField Field(string domainKey, string key)
    {
        return new SheetField(Assert.Single(WorkFields.For(domainKey), row => row.Key == key));
    }
}
