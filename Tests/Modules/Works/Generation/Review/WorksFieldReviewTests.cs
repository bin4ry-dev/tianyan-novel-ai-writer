using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using global::TY.Framework.Common.Contracts;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksFieldReviewTests
{
    private static readonly string[] ArrayDomains =
    [
        WorkDomains.WorldKey,
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey,
        WorkDomains.PlotKey,
        WorkDomains.ChapterKey
    ];

    [Fact]
    public void AFullyPopulatedEntryPassesForEveryDomainThatCarriesArrays()
    {
        foreach (string key in ArrayDomains)
        {
            Assert.True(Review(key, Full(key)).Passed, key);
        }
    }

    [Fact]
    public void RelationAndRosterArraysAreAllowedToBeEmpty()
    {
        JsonObject character = Full(WorkDomains.CharacterKey);

        character["Relations"] = new JsonArray();
        character["Abilities"] = new JsonArray();
        character["Possessions"] = new JsonArray();

        Assert.True(Review(WorkDomains.CharacterKey, character).Passed);

        JsonObject faction = Full(WorkDomains.FactionKey);

        faction["CoreMembers"] = new JsonArray();
        faction["Allies"] = new JsonArray();
        faction["Enemies"] = new JsonArray();
        faction["Competitors"] = new JsonArray();

        Assert.True(Review(WorkDomains.FactionKey, faction).Passed);

        JsonObject chapter = Full(WorkDomains.ChapterKey);

        chapter["CharacterChanges"] = new JsonArray();
        chapter["Characters"] = new JsonArray();

        Assert.True(Review(WorkDomains.ChapterKey, chapter).Passed);
    }

    [Fact]
    public void ThePlotStepsTableIsRejectedWhenEmpty()
    {
        JsonObject plot = Full(WorkDomains.PlotKey);

        plot["Steps"] = new JsonArray();

        AgentReview plotted = Review(WorkDomains.PlotKey, plot);

        Assert.False(plotted.Passed);
        Assert.Contains(
            plotted.Issues,
            issue => issue.RuleKey == WorkLedgerRules.FieldsMissing
                && issue.Arguments.Any(part => part.Contains("Steps", System.StringComparison.Ordinal)));
    }

    [Fact]
    public void AnEmptyObjectOrANonObjectRowIsRejected()
    {
        JsonObject blank = Full(WorkDomains.CharacterKey);

        blank["Relations"] = new JsonArray(new JsonObject());

        Assert.False(Review(WorkDomains.CharacterKey, blank).Passed);

        JsonObject scalar = Full(WorkDomains.CharacterKey);

        scalar["Relations"] = new JsonArray(JsonValue.Create(42));

        Assert.False(Review(WorkDomains.CharacterKey, scalar).Passed);
    }

    [Fact]
    public void ARowThatDropsOneSubFieldIsRejected()
    {
        JsonObject plot = Full(WorkDomains.PlotKey);

        plot["Steps"] = new JsonArray(new JsonObject { ["Title"] = "只有标题" });

        Assert.False(Review(WorkDomains.PlotKey, plot).Passed);
    }

    [Fact]
    public void MultiValueReferencesRejectABareStringOrAnEmptyItem()
    {
        JsonObject bare = Full(WorkDomains.FactionKey);

        bare["CoreMembers"] = JsonValue.Create("Character-0001");

        Assert.False(Review(WorkDomains.FactionKey, bare).Passed);

        JsonObject hollow = Full(WorkDomains.FactionKey);

        hollow["CoreMembers"] = new JsonArray(JsonValue.Create(string.Empty));

        Assert.False(Review(WorkDomains.FactionKey, hollow).Passed);
    }

    [Fact]
    public void SingleReferencesAcceptAnEmptyStringBecauseTheTargetMayNotExistYet()
    {
        JsonObject place = Full(WorkDomains.PlaceKey);

        place["Faction"] = JsonValue.Create(string.Empty);

        Assert.True(Review(WorkDomains.PlaceKey, place).Passed);
    }

    [Fact]
    public void SingleReferencesStillRejectAMissingKeyOrAWrongShape()
    {
        JsonObject absent = Full(WorkDomains.PlaceKey);

        absent.Remove("Faction");

        Assert.False(Review(WorkDomains.PlaceKey, absent).Passed);

        JsonObject shaped = Full(WorkDomains.PlaceKey);

        shaped["Faction"] = new JsonArray(JsonValue.Create("Faction-0001"));

        Assert.False(Review(WorkDomains.PlaceKey, shaped).Passed);
    }

    [Fact]
    public void OnlyThePlotStepsTableCarriesTheNonEmptyMark()
    {
        string[] marked =
        [
            .. WorkDomains.Indexed
                .SelectMany(domain => WorkFields.For(domain.Key).Select(row => (domain.Key, Row: row)))
                .Where(pair => pair.Row.NonEmpty)
                .Select(pair => pair.Key + "." + pair.Row.Key)
        ];

        Assert.Equal(["Plot.Steps"], marked);
    }

    private static AgentReview Review(string domainKey, JsonObject entry)
    {
        WorkFieldReview review = new(WorkDomains.Find(domainKey)!, domainKey);

        return review.Run(new AgentDomainCall("Work-0001", domainKey) { Generated = Element(entry) });
    }

    private static JsonObject Full(string domainKey)
    {
        JsonObject entry = [];

        foreach (WorkFieldRow row in WorkFields.Filled(domainKey, WorkFieldFill.Generated))
        {
            entry[row.Key] = Value(row);
        }

        if (WorkSchemas.Categorized(domainKey) && WorkCategories.Fixed(domainKey).Count > 0)
        {
            entry[WorkArguments.Category] = WorkCategories.Fixed(domainKey)[0].Key;
        }

        return entry;
    }

    private static JsonNode Value(WorkFieldRow row)
    {
        return row.Kind switch
        {
            WorkFieldKind.Number => JsonValue.Create(1),
            WorkFieldKind.Table => new JsonArray(Child(row.Children)),
            WorkFieldKind.Reference when row.Multiple => new JsonArray(JsonValue.Create("Character-0001")),
            WorkFieldKind.Choice => JsonValue.Create(row.Choices.Count > 0 ? row.Choices[0].Key : "值"),
            _ => JsonValue.Create("内容")
        };
    }

    private static JsonObject Child(IReadOnlyList<WorkFieldRow> children)
    {
        JsonObject row = [];

        foreach (WorkFieldRow child in children)
        {
            row[child.Key] = Value(child);
        }

        return row;
    }

    private static JsonElement Element(JsonNode node)
    {
        using JsonDocument document = JsonDocument.Parse(node.ToJsonString());

        return document.RootElement.Clone();
    }
}
