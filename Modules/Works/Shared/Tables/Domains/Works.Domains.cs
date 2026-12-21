using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public enum WorkDomainShape
{
    Entry,
    Attached,
    Session
}

public enum WorkCategorySource
{
    None,
    Fixed,
    Volumes
}

public sealed record WorkBranchRow(string Key, string Name, int Order);

public sealed record WorkDomainRow(
    string Key,
    string? BranchKey,
    string Name,
    WorkDomainShape Shape,
    string? ParentKey,
    WorkCategorySource CategorySource,
    string? CategoryField,
    string IconKey)
{
    public bool HasIndex => Shape == WorkDomainShape.Entry;
}

public static class WorkDomains
{
    public const string DesignBranch = "Design";

    public const string WritingBranch = "Writing";

    public const string ProseBranch = "Prose";

    public const string AnalysisKey = "Analysis";

    public const string MaterialKey = "Material";

    public const string WorldKey = "World";

    public const string CharacterKey = "Character";

    public const string FactionKey = "Faction";

    public const string PlaceKey = "Place";

    public const string PlotKey = "Plot";

    public const string OutlineKey = "Outline";

    public const string VolumeKey = "Volume";

    public const string ChapterKey = "Chapter";

    public const string BlueprintKey = "Blueprint";

    public const string ManuscriptKey = "Manuscript";

    public const string PolishKey = "Polish";

    public const string ConversationKey = "Conversation";

    public static IReadOnlyList<WorkBranchRow> Branches { get; } =
    [
        new WorkBranchRow(DesignBranch, WorksText.BranchDesign, 100),
        new WorkBranchRow(WritingBranch, WorksText.BranchWriting, 200)
    ];

    public static IReadOnlyList<WorkDomainRow> All { get; } =
    [
        new WorkDomainRow(AnalysisKey, DesignBranch, WorksText.DomainAnalysis,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "RecordType", IconKeys.Lens),
        new WorkDomainRow(MaterialKey, DesignBranch, WorksText.DomainMaterial,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "MaterialType", IconKeys.Cards),
        new WorkDomainRow(WorldKey, DesignBranch, WorksText.DomainWorld,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "SystemType", IconKeys.Globe),
        new WorkDomainRow(CharacterKey, DesignBranch, WorksText.DomainCharacter,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "CharacterType", IconKeys.Person),
        new WorkDomainRow(FactionKey, DesignBranch, WorksText.DomainFaction,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "FactionType", IconKeys.Banner),
        new WorkDomainRow(PlaceKey, DesignBranch, WorksText.DomainPlace,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "PlaceType", IconKeys.Pin),
        new WorkDomainRow(PlotKey, DesignBranch, WorksText.DomainPlot,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "PlotStage", IconKeys.Branch),
        new WorkDomainRow(OutlineKey, WritingBranch, WorksText.DomainOutline,
            WorkDomainShape.Entry, null, WorkCategorySource.Fixed, "OutlineScope", IconKeys.Document),
        new WorkDomainRow(VolumeKey, WritingBranch, WorksText.DomainVolume,
            WorkDomainShape.Entry, null, WorkCategorySource.Volumes, null, IconKeys.Books),
        new WorkDomainRow(ChapterKey, WritingBranch, WorksText.DomainChapter,
            WorkDomainShape.Entry, VolumeKey, WorkCategorySource.Volumes, null, IconKeys.Page),
        new WorkDomainRow(BlueprintKey, WritingBranch, WorksText.DomainBlueprint,
            WorkDomainShape.Entry, VolumeKey, WorkCategorySource.Volumes, null, IconKeys.Grid),
        new WorkDomainRow(ManuscriptKey, null, WorksText.DomainManuscript,
            WorkDomainShape.Attached, ChapterKey, WorkCategorySource.None, null, IconKeys.File),
        new WorkDomainRow(PolishKey, null, WorksText.DomainPolish,
            WorkDomainShape.Attached, ChapterKey, WorkCategorySource.None, null, IconKeys.Lens),
        new WorkDomainRow(ConversationKey, null, WorksText.DomainConversation,
            WorkDomainShape.Session, null, WorkCategorySource.None, null, IconKeys.Assistant)
    ];

    private static readonly Dictionary<string, IReadOnlyList<string>> Upstream = new(StringComparer.Ordinal)
    {
        [AnalysisKey] = [],
        [MaterialKey] = [AnalysisKey],
        [WorldKey] = [MaterialKey],
        [CharacterKey] = [MaterialKey, WorldKey],
        [FactionKey] = [MaterialKey, WorldKey, CharacterKey],
        [PlaceKey] = [MaterialKey, WorldKey, CharacterKey, FactionKey],
        [PlotKey] = [MaterialKey, WorldKey, CharacterKey, FactionKey, PlaceKey],
        [OutlineKey] = [MaterialKey, WorldKey, CharacterKey, FactionKey, PlaceKey, PlotKey],
        [VolumeKey] = [MaterialKey, WorldKey, CharacterKey, FactionKey, PlaceKey, PlotKey, OutlineKey],
        [ChapterKey] = [OutlineKey, VolumeKey, PlotKey, CharacterKey, FactionKey, PlaceKey],
        [BlueprintKey] = [OutlineKey, VolumeKey, ChapterKey, PlotKey, CharacterKey, FactionKey, PlaceKey],
        [ManuscriptKey] = [OutlineKey, ChapterKey, BlueprintKey],
        [PolishKey] = [ManuscriptKey]
    };

    public static IReadOnlyList<string> Requires(string domainKey)
    {
        return Upstream.TryGetValue(domainKey, out IReadOnlyList<string>? rows) ? rows : [];
    }

    public static IReadOnlyList<string> Prose { get; } = [ManuscriptKey, PolishKey];

    public static bool WritesProse(string? key)
    {
        return key is not null && Prose.Contains(key, StringComparer.Ordinal);
    }

    public static IReadOnlyList<WorkDomainRow> Indexed { get; } = [.. All.Where(row => row.HasIndex)];

    private static readonly Dictionary<string, WorkDomainRow> ByKey =
        All.ToDictionary(row => row.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, IReadOnlyList<WorkDomainRow>> ByBranch =
        Branches.ToDictionary(
            branch => branch.Key,
            branch => (IReadOnlyList<WorkDomainRow>)[.. All.Where(row => row.BranchKey == branch.Key)],
            StringComparer.Ordinal);

    public static WorkDomainRow? Find(string? key)
    {
        return key is not null && ByKey.TryGetValue(key, out WorkDomainRow? row) ? row : null;
    }

    public static IReadOnlyList<WorkDomainRow> InBranch(string branchKey)
    {
        return ByBranch.TryGetValue(branchKey, out IReadOnlyList<WorkDomainRow>? rows) ? rows : [];
    }

    public static IReadOnlyList<WorkBranchRow> SessionBranches { get; } =
    [
        new WorkBranchRow(DesignBranch, WorksText.BranchDesign, 100),
        new WorkBranchRow(WritingBranch, WorksText.BranchWriting, 200),
        new WorkBranchRow(ProseBranch, WorksText.BranchProse, 300)
    ];

    private static readonly Dictionary<string, IReadOnlyList<WorkDomainRow>> BySessionBranch =
        SessionBranches.ToDictionary(
            branch => branch.Key,
            branch => (IReadOnlyList<WorkDomainRow>)
            [
                .. All.Where(row => row.Shape != WorkDomainShape.Session
                    && (row.BranchKey ?? ProseBranch) == branch.Key)
            ],
            StringComparer.Ordinal);

    public static IReadOnlyList<WorkDomainRow> InSessionBranch(string branchKey)
    {
        return BySessionBranch.TryGetValue(branchKey, out IReadOnlyList<WorkDomainRow>? rows) ? rows : [];
    }
}
