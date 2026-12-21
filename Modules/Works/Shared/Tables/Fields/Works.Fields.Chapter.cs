using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkChapterFields
{
    public const string OwningPlotField = "OwningPlot";

    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Number(
            "ChapterNumber",
            WorksFieldsText.FieldChapterChapterNumber,
            WorksFieldsText.GroupChapterGoals,
            WorkFieldFill.System,
            WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Reference(
            OwningPlotField,
            WorksFieldsText.FieldChapterOwningPlot,
            WorksFieldsText.GroupChapterGoals,
            WorkDomains.PlotKey,
            fill: WorkFieldFill.System,
            width: WorkFieldWidth.Third),
        WorkFields.Text(
            "Theme",
            WorksFieldsText.FieldChapterTheme,
            WorksFieldsText.GroupChapterGoals,
            width: WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text("MainGoal", WorksFieldsText.FieldChapterMainGoal, WorksFieldsText.GroupChapterGoals),
        WorkFields.Text("StoryTime", WorksFieldsText.FieldChapterStoryTime, WorksFieldsText.GroupChapterGoals),

        WorkFields.Table(
            "CharacterChanges",
            WorksFieldsText.FieldChapterCharacterChanges,
            WorksFieldsText.GroupChapterDeliverables,
            [
                WorkFields.Reference(
                    "Character",
                    WorksFieldsText.FieldChapterCharacterChangesCharacter,
                    WorksFieldsText.GroupChapterDeliverables,
                    WorkDomains.CharacterKey),
                WorkFields.Text(
                    "Change",
                    WorksFieldsText.FieldChapterCharacterChangesChange,
                    WorksFieldsText.GroupChapterDeliverables),
                WorkFields.Text(
                    "After",
                    WorksFieldsText.FieldChapterCharacterChangesAfter,
                    WorksFieldsText.GroupChapterDeliverables)
            ]),
        WorkFields.Text(
            "MainPlotProgress",
            WorksFieldsText.FieldChapterMainPlotProgress,
            WorksFieldsText.GroupChapterDeliverables),
        WorkFields.Text(
            "Foreshadowing",
            WorksFieldsText.FieldChapterForeshadowing,
            WorksFieldsText.GroupChapterDeliverables),

        WorkFields.Reference(
            "Characters",
            WorksFieldsText.FieldChapterCharacters,
            WorksFieldsText.GroupChapterCast,
            WorkDomains.CharacterKey,
            true),
        WorkFields.Reference(
            "Factions",
            WorksFieldsText.FieldChapterFactions,
            WorksFieldsText.GroupChapterCast,
            WorkDomains.FactionKey,
            true),
        WorkFields.Reference(
            "Places",
            WorksFieldsText.FieldChapterPlaces,
            WorksFieldsText.GroupChapterCast,
            WorkDomains.PlaceKey,
            true)
    ];
}
