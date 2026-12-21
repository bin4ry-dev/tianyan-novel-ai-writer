using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkAnalysisFields
{
    public const string SourceScopeField = "SourceScope";

    public const string AuthorField = "Author";

    public const string GenreField = "Genre";

    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text(
            AuthorField,
            WorksFieldsText.FieldAnalysisAuthor,
            WorksFieldsText.GroupAnalysisSource,
            WorkFieldFill.Input,
            WorkFieldWidth.Quarter,
            singleLine: true,
            backfilled: true),
        WorkFields.Text(
            GenreField,
            WorksFieldsText.FieldAnalysisGenre,
            WorksFieldsText.GroupAnalysisSource,
            WorkFieldFill.Input,
            WorkFieldWidth.Quarter,
            singleLine: true,
            backfilled: true),
        WorkFields.Text(
            "SourceScope",
            WorksFieldsText.FieldAnalysisSourceScope,
            WorksFieldsText.GroupAnalysisSource,
            WorkFieldFill.System,
            WorkFieldWidth.Half),
        WorkFields.Text(
            "Keywords",
            WorksFieldsText.FieldAnalysisKeywords,
            WorksFieldsText.GroupAnalysisSource,
            WorkFieldFill.Generated,
            WorkFieldWidth.Full,
            singleLine: true),

        WorkFields.Text(
            "WorldBuildingMethod",
            WorksFieldsText.FieldAnalysisWorldBuildingMethod,
            WorksFieldsText.GroupAnalysisWorld),
        WorkFields.Text(
            "SystemDesign",
            WorksFieldsText.FieldAnalysisSystemDesign,
            WorksFieldsText.GroupAnalysisWorld),
        WorkFields.Text(
            "EnvironmentDescription",
            WorksFieldsText.FieldAnalysisEnvironmentDescription,
            WorksFieldsText.GroupAnalysisWorld),
        WorkFields.Text(
            "FactionDesign",
            WorksFieldsText.FieldAnalysisFactionDesign,
            WorksFieldsText.GroupAnalysisWorld),
        WorkFields.Text(
            "WorldviewHighlights",
            WorksFieldsText.FieldAnalysisWorldviewHighlights,
            WorksFieldsText.GroupAnalysisWorld),

        WorkFields.Text(
            "ProtagonistDesign",
            WorksFieldsText.FieldAnalysisProtagonistDesign,
            WorksFieldsText.GroupAnalysisCharacter),
        WorkFields.Text(
            "SupportingRoles",
            WorksFieldsText.FieldAnalysisSupportingRoles,
            WorksFieldsText.GroupAnalysisCharacter),
        WorkFields.Text(
            "CharacterRelations",
            WorksFieldsText.FieldAnalysisCharacterRelations,
            WorksFieldsText.GroupAnalysisCharacter),
        WorkFields.Text(
            "ProtagonistAdvantage",
            WorksFieldsText.FieldAnalysisProtagonistAdvantage,
            WorksFieldsText.GroupAnalysisCharacter),
        WorkFields.Text(
            "CharacterHighlights",
            WorksFieldsText.FieldAnalysisCharacterHighlights,
            WorksFieldsText.GroupAnalysisCharacter),

        WorkFields.Text(
            "PlotStructure",
            WorksFieldsText.FieldAnalysisPlotStructure,
            WorksFieldsText.GroupAnalysisPlot),
        WorkFields.Text(
            "ConflictDesign",
            WorksFieldsText.FieldAnalysisConflictDesign,
            WorksFieldsText.GroupAnalysisPlot),
        WorkFields.Text(
            "ClimaxArrangement",
            WorksFieldsText.FieldAnalysisClimaxArrangement,
            WorksFieldsText.GroupAnalysisPlot),
        WorkFields.Text(
            "ForeshadowingTechnique",
            WorksFieldsText.FieldAnalysisForeshadowingTechnique,
            WorksFieldsText.GroupAnalysisPlot),
        WorkFields.Text(
            "PlotHighlights",
            WorksFieldsText.FieldAnalysisPlotHighlights,
            WorksFieldsText.GroupAnalysisPlot)
    ];
}
