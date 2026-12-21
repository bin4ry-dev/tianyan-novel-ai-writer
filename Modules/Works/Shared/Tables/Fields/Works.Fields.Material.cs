using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkMaterialFields
{
    public static IReadOnlyList<WorkFieldChoice> Genres { get; } =
    [
        new WorkFieldChoice("Manuscript", WorksFieldsText.GenreManuscript),
        new WorkFieldChoice("Xianxia", WorksFieldsText.GenreXianxia),
        new WorkFieldChoice("Tiyu", WorksFieldsText.GenreTiyu),
        new WorkFieldChoice("Junshi", WorksFieldsText.GenreJunshi),
        new WorkFieldChoice("Lishi", WorksFieldsText.GenreLishi),
        new WorkFieldChoice("Guyan", WorksFieldsText.GenreGuyan),
        new WorkFieldChoice("Tongren", WorksFieldsText.GenreTongren),
        new WorkFieldChoice("Qihuan", WorksFieldsText.GenreQihuan),
        new WorkFieldChoice("Kongbu", WorksFieldsText.GenreKongbu),
        new WorkFieldChoice("Xuanyi", WorksFieldsText.GenreXuanyi),
        new WorkFieldChoice("Wuxianliu", WorksFieldsText.GenreWuxianliu),
        new WorkFieldChoice("Mori", WorksFieldsText.GenreMori),
        new WorkFieldChoice("Wuxia", WorksFieldsText.GenreWuxia),
        new WorkFieldChoice("Youxi", WorksFieldsText.GenreYouxi),
        new WorkFieldChoice("Lingyi", WorksFieldsText.GenreLingyi),
        new WorkFieldChoice("Xuanhuan", WorksFieldsText.GenreXuanhuan),
        new WorkFieldChoice("Xianshi", WorksFieldsText.GenreXianshi),
        new WorkFieldChoice("Duanpianshuangwen", WorksFieldsText.GenreDuanpianshuangwen),
        new WorkFieldChoice("Zhongtian", WorksFieldsText.GenreZhongtian),
        new WorkFieldChoice("Kehuan", WorksFieldsText.GenreKehuan),
        new WorkFieldChoice("Chuanyuechongsheng", WorksFieldsText.GenreChuanyuechongsheng),
        new WorkFieldChoice("Xitong", WorksFieldsText.GenreXitong),
        new WorkFieldChoice("Danmei", WorksFieldsText.GenreDanmei),
        new WorkFieldChoice("Yanqing", WorksFieldsText.GenreYanqing),
        new WorkFieldChoice("Qingxiaoshuo", WorksFieldsText.GenreQingxiaoshuo),
        new WorkFieldChoice("Dushi", WorksFieldsText.GenreDushi)
    ];

    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Reference(
            "SourceBook",
            WorksFieldsText.FieldMaterialSourceBook,
            WorksFieldsText.GroupMaterialOverview,
            WorkDomains.AnalysisKey,
            false,
            WorkFieldFill.Input,
            WorkFieldWidth.TwoThirds,
            optional: true),
        WorkFields.Choice(
            "Genre",
            WorksFieldsText.FieldMaterialGenre,
            WorksFieldsText.GroupMaterialOverview,
            Genres,
            WorkFieldFill.Input,
            WorkFieldWidth.Third),
        WorkFields.Text("Synopsis", WorksFieldsText.FieldMaterialSynopsis, WorksFieldsText.GroupMaterialOverview),
        WorkFields.Text(
            "OverallIdea",
            WorksFieldsText.FieldMaterialOverallIdea,
            WorksFieldsText.GroupMaterialOverview),

        WorkFields.Text(
            "WorldBuildingMethod",
            WorksFieldsText.FieldMaterialWorldBuildingMethod,
            WorksFieldsText.GroupMaterialWorld),
        WorkFields.Text(
            "SystemDesign",
            WorksFieldsText.FieldMaterialSystemDesign,
            WorksFieldsText.GroupMaterialWorld),
        WorkFields.Text(
            "EnvironmentDescription",
            WorksFieldsText.FieldMaterialEnvironmentDescription,
            WorksFieldsText.GroupMaterialWorld),
        WorkFields.Text(
            "FactionDesign",
            WorksFieldsText.FieldMaterialFactionDesign,
            WorksFieldsText.GroupMaterialWorld),
        WorkFields.Text(
            "WorldviewHighlights",
            WorksFieldsText.FieldMaterialWorldviewHighlights,
            WorksFieldsText.GroupMaterialWorld),

        WorkFields.Text(
            "ProtagonistDesign",
            WorksFieldsText.FieldMaterialProtagonistDesign,
            WorksFieldsText.GroupMaterialCharacter),
        WorkFields.Text(
            "SupportingRoles",
            WorksFieldsText.FieldMaterialSupportingRoles,
            WorksFieldsText.GroupMaterialCharacter),
        WorkFields.Text(
            "CharacterRelations",
            WorksFieldsText.FieldMaterialCharacterRelations,
            WorksFieldsText.GroupMaterialCharacter),
        WorkFields.Text(
            "ProtagonistAdvantage",
            WorksFieldsText.FieldMaterialProtagonistAdvantage,
            WorksFieldsText.GroupMaterialCharacter),
        WorkFields.Text(
            "CharacterHighlights",
            WorksFieldsText.FieldMaterialCharacterHighlights,
            WorksFieldsText.GroupMaterialCharacter),

        WorkFields.Text(
            "PlotStructure",
            WorksFieldsText.FieldMaterialPlotStructure,
            WorksFieldsText.GroupMaterialPlot),
        WorkFields.Text(
            "ConflictDesign",
            WorksFieldsText.FieldMaterialConflictDesign,
            WorksFieldsText.GroupMaterialPlot),
        WorkFields.Text(
            "ClimaxArrangement",
            WorksFieldsText.FieldMaterialClimaxArrangement,
            WorksFieldsText.GroupMaterialPlot),
        WorkFields.Text(
            "ForeshadowingTechnique",
            WorksFieldsText.FieldMaterialForeshadowingTechnique,
            WorksFieldsText.GroupMaterialPlot),
        WorkFields.Text(
            "PlotHighlights",
            WorksFieldsText.FieldMaterialPlotHighlights,
            WorksFieldsText.GroupMaterialPlot)
    ];
}
