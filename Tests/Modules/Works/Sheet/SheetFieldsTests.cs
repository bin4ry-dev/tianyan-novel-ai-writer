using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works.Sheet;

public class SheetFieldsTests
{
    private static readonly Func<string, string, string> Named = (_, entryId) => entryId;

    [Fact]
    public void EveryFieldDomainBuildsSectionsGroupedTheWayTheTableDeclaresThem()
    {
        foreach (string domainKey in WorkDomains.Indexed.Select(row => row.Key))
        {
            IReadOnlyList<SheetSection> sections = SheetFields.Build(domainKey, Empty, Named);

            Assert.NotEmpty(sections);
            Assert.Equal(
                WorkFields.For(domainKey).Select(row => row.GroupName).Distinct().Count(),
                sections.Count);
            Assert.Equal(
                WorkFields.For(domainKey).Count,
                sections.Sum(section => section.Fields.Count));
        }
    }

    [Fact]
    public void EverySectionCarriesTheIconOfTheDomainItWasBuiltFrom()
    {
        foreach (WorkDomainRow domain in WorkDomains.Indexed)
        {
            IReadOnlyList<SheetSection> sections = SheetFields.Build(domain.Key, Empty, Named);

            Assert.All(sections, section => Assert.Equal(domain.IconKey, section.IconKey));
        }
    }

    [Fact]
    public void OnlyTheMultiLineTextFieldsAskForArticleLayout()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(WorkDomains.AnalysisKey, Empty, Named);

        foreach (SheetField field in sections.SelectMany(section => section.Fields))
        {
            Assert.Equal(field.Kind == WorkFieldKind.Text && !field.SingleLine, field.IsArticle);
        }
    }

    [Fact]
    public void TheFiveKindsSurviveARoundTripThroughTheSheet()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.PlotKey,
            Values(
                ("OneLineSummary", "\"血色黎明\""),
                ("EventType", "\"MainPlot\""),
                ("Characters", "[\"Character-0002\"]")),
            Named);

        SheetField summary = Field(sections, "OneLineSummary");
        SheetField kind = Field(sections, "EventType");
        SheetField cast = Field(sections, "Characters");

        Assert.Equal("血色黎明", summary.Text);
        Assert.Equal("MainPlot", kind.Choice?.Key);
        Assert.Equal("Character-0002", Assert.Single(cast.Links).EntryId);
        Assert.False(cast.TakesOneLink);

        summary.Text = "改过的摘要";
        cast.Link(new SheetLink("Character-0003", "沈昭"));

        IReadOnlyDictionary<string, JsonElement> collected = SheetFields.Collect(sections);

        Assert.Equal("改过的摘要", collected["OneLineSummary"].GetString());
        Assert.Equal("MainPlot", collected["EventType"].GetString());
        Assert.Equal(
            ["Character-0002", "Character-0003"],
            collected["Characters"].EnumerateArray().Select(item => item.GetString()));
    }

    [Fact]
    public void ASingleValuedReferenceKeepsOnlyTheLastOneTaken()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.PlotKey,
            Values(("Place", "\"Place-0001\"")),
            Named);

        SheetField place = Field(sections, "Place");

        Assert.True(place.TakesOneLink);
        Assert.Equal("Place-0001", Assert.Single(place.Links).EntryId);

        place.Link(new SheetLink("Place-0007", "第七处"));

        Assert.Equal("Place-0007", Assert.Single(place.Links).EntryId);
        Assert.Equal("Place-0007", SheetFields.Collect(sections)["Place"].GetString());
    }

    [Fact]
    public void ATableTakesRowsAndGivesThemBackAsObjects()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(WorkDomains.CharacterKey, Empty, Named);

        SheetField table = Field(sections, "Relations");

        Assert.Equal(WorkFieldKind.Table, table.Kind);
        Assert.Empty(table.Rows);

        table.AddRowCommand.Execute(null);

        SheetRow row = Assert.Single(table.Rows);

        Assert.Equal(table.Children.Count, row.Fields.Count);

        SheetField target = Assert.Single(row.Fields, cell => cell.Key == "Target");
        SheetField type = Assert.Single(row.Fields, cell => cell.Key == "Type");

        type.Text = "第一格";
        target.Link(new SheetLink("Character-0005", "沈昭"));

        JsonElement written = SheetFields.Collect(sections)[table.Key];
        JsonElement item = Assert.Single(written.EnumerateArray());

        Assert.Equal("第一格", item.GetProperty("Type").GetString());
        Assert.Equal("Character-0005", item.GetProperty("Target").GetString());

        table.RemoveRowCommand.Execute(row);

        Assert.Empty(SheetFields.Collect(sections)[table.Key].EnumerateArray());
    }

    [Fact]
    public void ANewRowStartsExpandedWhileALoadedRowStartsCollapsed()
    {
        SheetField loaded = Field(
            SheetFields.Build(WorkDomains.WorldKey, Values(("Systems", "[{\"Name\":\"九州修真界\"}]")), Named),
            "Systems");

        Assert.False(Assert.Single(loaded.Rows).IsExpanded);

        SheetField fresh = Field(SheetFields.Build(WorkDomains.WorldKey, Empty, Named), "Systems");

        fresh.AddRowCommand.Execute(null);

        Assert.True(Assert.Single(fresh.Rows).IsExpanded);
    }

    [Fact]
    public void TogglingARowFlipsWhetherItIsExpanded()
    {
        SheetField table = Field(SheetFields.Build(WorkDomains.WorldKey, Empty, Named), "Systems");

        table.AddRowCommand.Execute(null);

        SheetRow row = Assert.Single(table.Rows);

        Assert.True(row.IsExpanded);

        row.ToggleCommand.Execute(null);

        Assert.False(row.IsExpanded);

        row.ToggleCommand.Execute(null);

        Assert.True(row.IsExpanded);
    }

    [Fact]
    public void ACollapsedRowTitleFollowsTheFirstFilledCellAndFallsBackWhenEmpty()
    {
        SheetField table = Field(SheetFields.Build(WorkDomains.WorldKey, Empty, Named), "Systems");

        table.AddRowCommand.Execute(null);

        SheetRow row = Assert.Single(table.Rows);

        Assert.Equal(WorksText.NoneRowSummary, row.Summary);

        Assert.Single(row.Fields, cell => cell.Key == "Name").Text = "九州修真界";

        Assert.Equal("九州修真界", row.Summary);
    }

    [Fact]
    public void TheCodeFilledFieldsAreReadOnlyAndNeverGoBackToDisk()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.OutlineKey,
            Values(("TotalVolumeCount", "8")),
            Named);

        SheetField volumes = Field(sections, WorkEntries.AllocatedVolumesField);

        Assert.True(volumes.IsReadOnly);
        Assert.False(volumes.IsEditable);
        Assert.Equal("8", volumes.Text);

        Assert.DoesNotContain(WorkEntries.AllocatedVolumesField, SheetFields.Collect(sections).Keys);
    }

    [Fact]
    public void AReadOnlyNumberShowsWhatIsOnDiskEvenWhenItIsNotADigitString()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.OutlineKey,
            Values(("TotalVolumeCount", "-3")),
            Named);

        SheetField volumes = Field(sections, WorkEntries.AllocatedVolumesField);

        Assert.Equal("-3", volumes.Text);
        Assert.DoesNotContain(WorkEntries.AllocatedVolumesField, SheetFields.Collect(sections).Keys);
    }

    [Fact]
    public void AReferenceWhoseTargetIsGoneFallsBackToItsIdentifierInsteadOfThrowing()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.PlotKey,
            Values(("Place", "\"Place-9999\"")),
            Named);

        Assert.Equal("Place-9999", Assert.Single(Field(sections, "Place").Links).Title);
    }

    [Fact]
    public void ACodeAssignedReferenceStillShowsWhatTheCodeAssigned()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.BlueprintKey,
            Values((WorkEntries.BlueprintChapterField, "\"Chapter-0001\"")),
            Named);

        SheetField chapter = Field(sections, WorkEntries.BlueprintChapterField);

        Assert.True(chapter.IsReadOnly);
        Assert.Equal("Chapter-0001", Assert.Single(chapter.Links).EntryId);
        Assert.Equal("Chapter-0001", chapter.DisplayText);
    }

    [Fact]
    public void ACodeAssignedReferenceRefusesToBeRelinked()
    {
        IReadOnlyList<SheetSection> sections = SheetFields.Build(
            WorkDomains.BlueprintKey,
            Values((WorkEntries.BlueprintChapterField, "\"Chapter-0001\"")),
            Named);

        SheetField chapter = Field(sections, WorkEntries.BlueprintChapterField);

        chapter.Link(new SheetLink("Chapter-0007", "第七章"));

        Assert.Equal("Chapter-0001", Assert.Single(chapter.Links).EntryId);
        Assert.DoesNotContain(WorkEntries.BlueprintChapterField, SheetFields.Collect(sections).Keys);
    }

    [Fact]
    public void ANumberCellTakesDigitsOnlySoNothingQuietlyTurnsIntoZero()
    {
        SheetField number = EditableNumber();

        number.Text = "12a3";

        Assert.Equal("123", number.Text);
        Assert.Equal(123, Packed(number));

        number.Text = "第七场";

        Assert.Equal(string.Empty, number.Text);
        Assert.Equal(0, Packed(number));
    }

    [Fact]
    public void ANumberCellTooLongToFitIsCutBackInsteadOfFallingToZero()
    {
        SheetField number = EditableNumber();

        number.Text = new string('9', 20);

        Assert.Equal(SheetField.NumberDigits, number.Text.Length);
        Assert.Equal(999_999_999, Packed(number));
    }

    [Fact]
    public void OnlyTheNumberCellsAreFilteredAndTheTextOnesTakeAnything()
    {
        SheetField number = EditableNumber();

        number.Text = "12a3";

        Assert.Equal("123", number.Text);

        SheetField text = new(WorkFields.Text("Title", "标题", "组", WorkFieldFill.Generated));

        text.Text = "第 3 场，雨夜";

        Assert.Equal("第 3 场，雨夜", text.Text);
    }

    private static SheetField EditableNumber()
    {
        SheetField number = new(WorkFields.Number("Number", "序号", "组", WorkFieldFill.Generated));

        Assert.False(number.IsReadOnly);

        return number;
    }

    private static int Packed(SheetField number)
    {
        JsonElement value = SheetFields.Collect([new SheetSection("组", string.Empty, [number])])["Number"];

        return value.GetInt32();
    }

    private static SheetField Field(IReadOnlyList<SheetSection> sections, string key)
    {
        return Assert.Single(sections.SelectMany(section => section.Fields), field => field.Key == key);
    }

    private static IReadOnlyDictionary<string, JsonElement> Empty { get; } =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    private static IReadOnlyDictionary<string, JsonElement> Values(params (string Key, string Json)[] pairs)
    {
        Dictionary<string, JsonElement> values = new(StringComparer.Ordinal);

        foreach ((string key, string json) in pairs)
        {
            using JsonDocument document = JsonDocument.Parse(json);

            values[key] = document.RootElement.Clone();
        }

        return values;
    }
}
