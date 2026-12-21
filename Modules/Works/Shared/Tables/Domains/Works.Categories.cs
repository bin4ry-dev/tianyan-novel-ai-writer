using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public sealed record WorkCategoryRow(string Key, string Name, int Order)
{
    public bool IsFallback { get; init; }
}

public static class WorkCategories
{
    public const string UnassignedKey = "Unassigned";

    public const string BookKey = "Book";

    private static readonly Dictionary<string, IReadOnlyList<WorkCategoryRow>> ByDomain = new(StringComparer.Ordinal)
    {
        [WorkDomains.AnalysisKey] =
        [
            new WorkCategoryRow("Record", WorksText.CategoryAnalysisRecord, 100) { IsFallback = true }
        ],
        [WorkDomains.MaterialKey] =
        [
            new WorkCategoryRow("Construct", WorksText.CategoryMaterialConstruct, 100) { IsFallback = true }
        ],
        [WorkDomains.WorldKey] =
        [
            new WorkCategoryRow("Framework", WorksText.CategoryWorldSystem, 100) { IsFallback = true }
        ],
        [WorkDomains.CharacterKey] =
        [
            new WorkCategoryRow("Protagonist", WorksText.CategoryCharacterProtagonist, 100),
            new WorkCategoryRow("Major", WorksText.CategoryCharacterMajor, 200),
            new WorkCategoryRow("KeySupporting", WorksText.CategoryCharacterKeySupporting, 300),
            new WorkCategoryRow("MinorSupporting", WorksText.CategoryCharacterMinorSupporting, 400)
                { IsFallback = true },
            new WorkCategoryRow("Extra", WorksText.CategoryCharacterExtra, 500)
        ],
        [WorkDomains.FactionKey] =
        [
            new WorkCategoryRow("Governance", WorksText.CategoryFactionGovernance, 100),
            new WorkCategoryRow("Commercial", WorksText.CategoryFactionCommercial, 200),
            new WorkCategoryRow("Military", WorksText.CategoryFactionMilitary, 300),
            new WorkCategoryRow("Academic", WorksText.CategoryFactionAcademic, 400),
            new WorkCategoryRow("Belief", WorksText.CategoryFactionBelief, 500),
            new WorkCategoryRow("Community", WorksText.CategoryFactionCommunity, 600),
            new WorkCategoryRow("Kinship", WorksText.CategoryFactionKinship, 700),
            new WorkCategoryRow("Underground", WorksText.CategoryFactionUnderground, 800),
            new WorkCategoryRow("Alliance", WorksText.CategoryFactionAlliance, 900),
            new WorkCategoryRow("Other", WorksText.CategoryFactionOther, 1000) { IsFallback = true }
        ],
        [WorkDomains.PlaceKey] =
        [
            new WorkCategoryRow("Region", WorksText.CategoryPlaceRegion, 100),
            new WorkCategoryRow("City", WorksText.CategoryPlaceCity, 200),
            new WorkCategoryRow("Building", WorksText.CategoryPlaceBuilding, 300),
            new WorkCategoryRow("Nature", WorksText.CategoryPlaceNature, 400),
            new WorkCategoryRow("Route", WorksText.CategoryPlaceRoute, 500),
            new WorkCategoryRow("Workplace", WorksText.CategoryPlaceWorkplace, 600),
            new WorkCategoryRow("Hidden", WorksText.CategoryPlaceHidden, 700),
            new WorkCategoryRow("Virtual", WorksText.CategoryPlaceVirtual, 800),
            new WorkCategoryRow("Other", WorksText.CategoryPlaceOther, 900) { IsFallback = true }
        ],
        [WorkDomains.PlotKey] =
        [
            new WorkCategoryRow("Beginning", WorksText.CategoryPlotBeginning, 100),
            new WorkCategoryRow("Rising", WorksText.CategoryPlotRising, 200) { IsFallback = true },
            new WorkCategoryRow("Climax", WorksText.CategoryPlotClimax, 300),
            new WorkCategoryRow("Ending", WorksText.CategoryPlotEnding, 400)
        ],
        [WorkDomains.OutlineKey] =
        [
            new WorkCategoryRow("Whole", WorksText.CategoryOutlineWhole, 100) { IsFallback = true }
        ]
    };

    public static IReadOnlyList<WorkCategoryRow> Fixed(string domainKey)
    {
        return ByDomain.TryGetValue(domainKey, out IReadOnlyList<WorkCategoryRow>? rows) ? rows : [];
    }

    public static WorkCategoryRow? Find(string domainKey, string? categoryKey)
    {
        return categoryKey is null
            ? null
            : Fixed(domainKey).FirstOrDefault(row => row.Key == categoryKey);
    }

    public static WorkCategoryRow? Fallback(string domainKey)
    {
        IReadOnlyList<WorkCategoryRow> rows = Fixed(domainKey);

        return rows.FirstOrDefault(row => row.IsFallback) ?? rows.FirstOrDefault();
    }

    public static bool Ambiguous(string domainKey)
    {
        return Fixed(domainKey).Count > 1;
    }

    public static WorkCategoryRow? Match(string domainKey, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string asked = value.Trim();
        IReadOnlyList<WorkCategoryRow> rows = Fixed(domainKey);

        return rows.FirstOrDefault(row => string.Equals(row.Key, asked, StringComparison.OrdinalIgnoreCase))
            ?? rows.FirstOrDefault(row => string.Equals(row.Name, asked, StringComparison.OrdinalIgnoreCase));
    }

    public static string? Assign(string domainKey, string? value)
    {
        return (Match(domainKey, value) ?? Fallback(domainKey))?.Key;
    }

    public static WorkCategoryRow Unassigned()
    {
        return new WorkCategoryRow(UnassignedKey, WorksText.CategoryUnassigned, int.MaxValue);
    }

    public static IReadOnlyList<WorkCategoryRow> Book()
    {
        return [new WorkCategoryRow(BookKey, WorksText.CategoryVolumeBook, 100) { IsFallback = true }];
    }

    public static IReadOnlyList<WorkCategoryRow> Slots(IReadOnlyList<WorkIndexEntry> volumes)
    {
        return [.. volumes.OrderBy(volume => WorkFrame.Volume(volume.Id))
            .Select(volume => new WorkCategoryRow(volume.Id,
                WorksText.DefaultVolumeName(WorkFrame.Volume(volume.Id)), WorkFrame.Volume(volume.Id)))];
    }

    public static IReadOnlyList<WorkCategoryRow> Slots(int volumes)
    {
        List<WorkCategoryRow> rows = new(Math.Max(0, volumes));

        for (int number = 1; number <= volumes; number++)
        {
            rows.Add(new WorkCategoryRow(
                WorkIdentity.Compose(WorkDomains.VolumeKey, number),
                WorksText.DefaultVolumeName(number),
                number * 100));
        }

        return rows;
    }

    public static string? Resolve(WorkDomainRow domain, WorkIndexEntry entry)
    {
        return domain.CategorySource switch
        {
            WorkCategorySource.Fixed => entry.CategoryKey,
            WorkCategorySource.Volumes => domain.ParentKey is null ? BookKey : entry.ParentId,
            _ => null
        };
    }
}
