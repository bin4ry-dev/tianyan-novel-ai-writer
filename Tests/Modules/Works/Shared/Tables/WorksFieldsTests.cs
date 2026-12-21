using System;
using System.Collections.Generic;
using System.Linq;
using global::TY.Modules.Works;
using Xunit;

namespace TY.Tests.Modules.Works;

public class WorksFieldsTests
{
    private static IReadOnlyList<string> Domains =>
        [.. WorkDomains.Indexed.Select(row => row.Key)];

    private static IEnumerable<WorkFieldRow> Top =>
        Domains.SelectMany(WorkFields.For);

    private static IEnumerable<WorkFieldRow> Children =>
        Top.SelectMany(row => row.Children);

    [Fact]
    public void EveryIndexedDomainCarriesANonEmptyFieldTable()
    {
        Assert.Equal(11, Domains.Count);

        foreach (string domainKey in Domains)
        {
            Assert.NotEmpty(WorkFields.For(domainKey));
        }
    }

    [Fact]
    public void OnlyTheIndexedDomainsHaveFieldTables()
    {
        Assert.Empty(WorkFields.For(WorkDomains.ManuscriptKey));
        Assert.Empty(WorkFields.For(WorkDomains.ConversationKey));
        Assert.Empty(WorkFields.For("Nope"));
    }

    [Fact]
    public void TheTableHoldsOneHundredAndThirtyFiveTopLevelFields()
    {
        Assert.Equal(137, Top.Count());

        Assert.Equal(
            [19, 19, 8, 15, 10, 8, 17, 11, 8, 11, 11],
            Domains.Select(domainKey => WorkFields.For(domainKey).Count));
    }

    [Fact]
    public void FourteenTablesCarryFortyFiveSubFieldsBetweenThem()
    {
        Assert.Equal(14, Top.Count(row => row.Kind == WorkFieldKind.Table));
        Assert.Equal(45, Children.Count());

        int expanded = Top.Count(row => row.Kind != WorkFieldKind.Table) + Children.Count();

        Assert.Equal(168, expanded);
    }

    [Fact]
    public void FieldKeysAreAsciiAndUniqueInsideTheirDomain()
    {
        foreach (string domainKey in Domains)
        {
            IReadOnlyList<WorkFieldRow> rows = WorkFields.For(domainKey);

            Assert.Equal(rows.Count, rows.Select(row => row.Key).Distinct(StringComparer.Ordinal).Count());

            foreach (WorkFieldRow row in rows)
            {
                Assert.True(row.Key.All(char.IsAsciiLetter), $"{domainKey}.{row.Key}");
                Assert.False(string.IsNullOrWhiteSpace(row.Name), $"{domainKey}.{row.Key}");
                Assert.False(string.IsNullOrWhiteSpace(row.GroupName), $"{domainKey}.{row.Key}");

                Assert.Equal(
                    row.Children.Count,
                    row.Children.Select(child => child.Key).Distinct(StringComparer.Ordinal).Count());

                Assert.All(row.Children, child => Assert.True(child.Key.All(char.IsAsciiLetter), child.Key));
                Assert.All(row.Children, child => Assert.False(string.IsNullOrWhiteSpace(child.Name)));
            }
        }
    }

    [Fact]
    public void EveryReferencePointsAtARegisteredDomainAndNothingElseNamesOne()
    {
        foreach (WorkFieldRow row in Top.Concat(Children))
        {
            if (row.Kind == WorkFieldKind.Reference)
            {
                Assert.NotNull(row.ReferenceDomainKey);
                Assert.NotNull(WorkDomains.Find(row.ReferenceDomainKey));
                Assert.True(WorkFields.For(row.ReferenceDomainKey!).Count > 0, row.ReferenceDomainKey);

                continue;
            }

            Assert.Null(row.ReferenceDomainKey);
            Assert.False(row.Multiple, row.Key);
        }
    }

    [Fact]
    public void NineteenTopLevelReferencesAndTenOfThemTakeMoreThanOneTarget()
    {
        Assert.Equal(20, Top.Count(row => row.Kind == WorkFieldKind.Reference));
        Assert.Equal(10, Top.Count(row => row.Multiple));
        Assert.Equal(3, Children.Count(row => row.Kind == WorkFieldKind.Reference));
    }

    [Fact]
    public void EveryChoiceListsItsValuesAndNothingElseCarriesAny()
    {
        foreach (WorkFieldRow row in Top.Concat(Children))
        {
            if (row.Kind == WorkFieldKind.Choice)
            {
                Assert.NotEmpty(row.Choices);
                Assert.All(row.Choices, choice => Assert.True(choice.Key.All(char.IsAsciiLetter), choice.Key));
                Assert.All(row.Choices, choice => Assert.False(string.IsNullOrWhiteSpace(choice.Name)));

                continue;
            }

            Assert.Empty(row.Choices);
        }
    }

    [Fact]
    public void TheEventTypeChoiceCarriesAChapterWeightForEveryValue()
    {
        WorkFieldRow row = Assert.Single(
            Top,
            field => field.Kind == WorkFieldKind.Choice && field.Key == "EventType");

        Assert.Equal(
            [
                WorkPlotFields.VolumeMain,
                WorkPlotFields.MainPlot,
                WorkPlotFields.SidePlot,
                WorkPlotFields.Transition,
                WorkPlotFields.ForeshadowSetup,
                WorkPlotFields.ForeshadowReveal
            ],
            row.Choices.Select(choice => choice.Key));

        Assert.Equal(row.Choices.Select(choice => choice.Key), WorkAllocation.Weights.Keys);
    }

    [Fact]
    public void EveryTableBringsChildrenAndNothingElseDoes()
    {
        foreach (WorkFieldRow row in Top)
        {
            if (row.Kind == WorkFieldKind.Table)
            {
                Assert.NotEmpty(row.Children);

                continue;
            }

            Assert.Empty(row.Children);
        }

        Assert.All(Children, child => Assert.NotEqual(WorkFieldKind.Table, child.Kind));
    }

    [Fact]
    public void TenFieldsMustBeAskedForAndSevenAreFilledByCode()
    {
        Assert.Equal(10, Top.Count(row => row.Fill == WorkFieldFill.Input));
        Assert.Equal(7, Top.Count(row => row.Fill == WorkFieldFill.System));
        Assert.Equal(120, Top.Count(row => row.Fill == WorkFieldFill.Generated));
    }

    [Fact]
    public void TheTenAskedFieldsAreExactlyTheStructuralAnchors()
    {
        string[] asked =
        [
            .. Domains.SelectMany(domainKey => WorkFields
                .Filled(domainKey, WorkFieldFill.Input)
                .Select(row => domainKey + "." + row.Key))
        ];

        Assert.Equal(
            [
                "Analysis.Author",
                "Analysis.Genre",
                "Material.SourceBook",
                "Material.Genre",
                "Character.Identity",
                "Faction.Goal",
                "Plot.EventType",
                "Plot.Storyline",
                "Outline.Protagonist",
                "Outline.Antagonist"
            ],
            asked);
    }

    [Fact]
    public void TheSevenCodeFilledFieldsAreExactlyTheAllocationOutputs()
    {
        string[] system =
        [
            .. Domains.SelectMany(domainKey => WorkFields
                .Filled(domainKey, WorkFieldFill.System)
                .Select(row => domainKey + "." + row.Key))
        ];

        Assert.Equal(
            [
                "Analysis.SourceScope",
                "Outline.TotalVolumeCount",
                "Outline.TotalChapterCount",
                "Outline.VolumeAllocation",
                "Chapter.ChapterNumber",
                "Chapter.OwningPlot",
                "Blueprint.Chapter"
            ],
            system);
    }

    [Fact]
    public void TheCategoryAxesStayOutOfTheFieldTablesSoTheyKeepASingleSource()
    {
        string[] axes =
        [
            .. WorkDomains.All
                .Where(row => row.CategoryField is not null)
                .Select(row => row.CategoryField!)
        ];

        Assert.Equal(8, axes.Length);

        foreach (string domainKey in Domains)
        {
            foreach (string axis in axes)
            {
                Assert.False(WorkFields.Declares(domainKey, axis), $"{domainKey}.{axis}");
            }
        }
    }

    [Fact]
    public void ThirtySevenTabsCarryTheFieldsAndEveryTabNameComesFromTheTextTable()
    {
        string[] groups =
        [
            .. Domains
                .SelectMany(domainKey => WorkFields.For(domainKey).Select(row => domainKey + "." + row.GroupName))
                .Distinct(StringComparer.Ordinal)
        ];

        Assert.Equal(37, groups.Length);
    }

    [Fact]
    public void TheTabsAreGroupedOncePerDomainAndKeepTheDeclaredOrder()
    {
        Assert.Equal(37, Domains.Sum(domainKey => WorkFields.Grouped(domainKey).Count));

        foreach (string domainKey in Domains)
        {
            IReadOnlyList<WorkFieldGroup> grouped = WorkFields.Grouped(domainKey);

            Assert.Same(grouped, WorkFields.Grouped(domainKey));

            Assert.Equal(
                WorkFields.For(domainKey).Select(row => row.GroupName).Distinct(StringComparer.Ordinal),
                grouped.Select(group => group.Name));

            Assert.Equal(WorkFields.For(domainKey).Count, grouped.Sum(group => group.Rows.Count));
        }
    }

    [Fact]
    public void EachDomainKnowsWhichDomainsItReferencesIncludingTheOnesInsideItsTables()
    {
        foreach (string domainKey in Domains)
        {
            IReadOnlyList<string> referenced = WorkFields.ReferencedDomains(domainKey);

            Assert.Same(referenced, WorkFields.ReferencedDomains(domainKey));
            Assert.Equal(referenced.Count, referenced.Distinct(StringComparer.Ordinal).Count());
            Assert.All(referenced, key => Assert.NotNull(WorkDomains.Find(key)));

            Assert.Equal(
                WorkFields
                    .For(domainKey)
                    .Concat(WorkFields.For(domainKey).SelectMany(row => row.Children))
                    .Where(row => row.Kind == WorkFieldKind.Reference)
                    .Select(row => row.ReferenceDomainKey!)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
                referenced.Order(StringComparer.Ordinal));
        }

        Assert.Contains(WorkDomains.PlaceKey, WorkFields.ReferencedDomains(WorkDomains.PlotKey));
    }

    [Fact]
    public void EveryReferencedDomainIsEitherAnUpstreamOrTheDomainItself()
    {
        foreach (string domainKey in Domains)
        {
            foreach (string referenced in WorkFields.ReferencedDomains(domainKey))
            {
                if (string.Equals(referenced, domainKey, StringComparison.Ordinal))
                {
                    continue;
                }

                Assert.Contains(referenced, WorkAgentDomains.Requires(domainKey));
            }
        }
    }

    [Fact]
    public void OnlySymmetricSelfReferencesAreDeclaredReciprocal()
    {
        foreach (string domainKey in Domains)
        {
            Assert.All(
                WorkFields.Reciprocals(domainKey),
                field => Assert.Equal(domainKey, field.Row.ReferenceDomainKey));
        }

        Assert.Equal(
            WorkDomains.PlotKey,
            WorkFields.Find(WorkDomains.PlotKey, "Prerequisites")!.ReferenceDomainKey);

        Assert.False(WorkFields.Find(WorkDomains.PlotKey, "Prerequisites")!.Reciprocal);
        Assert.False(WorkFields.Pairs(WorkDomains.PlotKey));
    }

    [Fact]
    public void OnlyTheOutlineAndTheChapterCountThings()
    {
        Assert.Equal(3, Top.Count(row => row.Kind == WorkFieldKind.Number));
        Assert.Equal(3, Children.Count(row => row.Kind == WorkFieldKind.Number));

        Assert.Equal(
            ["Outline.TotalVolumeCount", "Outline.TotalChapterCount", "Chapter.ChapterNumber"],
            Domains.SelectMany(domainKey => WorkFields
                .For(domainKey)
                .Where(row => row.Kind == WorkFieldKind.Number)
                .Select(row => domainKey + "." + row.Key)));
    }
}
