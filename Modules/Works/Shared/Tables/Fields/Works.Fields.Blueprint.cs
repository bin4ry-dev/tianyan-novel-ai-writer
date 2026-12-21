using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkBlueprintFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Reference(
            "Chapter",
            WorksFieldsText.FieldBlueprintChapter,
            WorksFieldsText.GroupBlueprintOverview,
            WorkDomains.ChapterKey,
            false,
            WorkFieldFill.System),
        WorkFields.Text(
            "OneLineStructure",
            WorksFieldsText.FieldBlueprintOneLineStructure,
            WorksFieldsText.GroupBlueprintOverview),
        WorkFields.Text(
            "PacingCurve",
            WorksFieldsText.FieldBlueprintPacingCurve,
            WorksFieldsText.GroupBlueprintOverview),
        WorkFields.Reference(
            "Pov",
            WorksFieldsText.FieldBlueprintPov,
            WorksFieldsText.GroupBlueprintOverview,
            WorkDomains.CharacterKey,
            width: WorkFieldWidth.Third),
        WorkFields.Text(
            "ResistanceSource",
            WorksFieldsText.FieldBlueprintResistanceSource,
            WorksFieldsText.GroupBlueprintOverview),

        WorkFields.Text("Opening", WorksFieldsText.FieldBlueprintOpening, WorksFieldsText.GroupBlueprintBeats),
        WorkFields.Text(
            "Development",
            WorksFieldsText.FieldBlueprintDevelopment,
            WorksFieldsText.GroupBlueprintBeats),
        WorkFields.Text("Turning", WorksFieldsText.FieldBlueprintTurning, WorksFieldsText.GroupBlueprintBeats),
        WorkFields.Text("Resolution", WorksFieldsText.FieldBlueprintResolution, WorksFieldsText.GroupBlueprintBeats),

        WorkFields.Text("InfoDrop", WorksFieldsText.FieldBlueprintInfoDrop, WorksFieldsText.GroupBlueprintElements),
        WorkFields.Text(
            "ItemsClues",
            WorksFieldsText.FieldBlueprintItemsClues,
            WorksFieldsText.GroupBlueprintElements)
    ];
}
