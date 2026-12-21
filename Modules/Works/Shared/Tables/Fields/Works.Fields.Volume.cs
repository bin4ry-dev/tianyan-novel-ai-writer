using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkVolumeFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text("Theme", WorksFieldsText.FieldVolumeTheme, WorksFieldsText.GroupVolumePosition),
        WorkFields.Text("StageGoal", WorksFieldsText.FieldVolumeStageGoal, WorksFieldsText.GroupVolumePosition),

        WorkFields.Text(
            "MainConflict",
            WorksFieldsText.FieldVolumeMainConflict,
            WorksFieldsText.GroupVolumeMilestones),
        WorkFields.Text(
            "PressureSource",
            WorksFieldsText.FieldVolumePressureSource,
            WorksFieldsText.GroupVolumeMilestones),
        WorkFields.Text(
            "KeyEvents",
            WorksFieldsText.FieldVolumeKeyEvents,
            WorksFieldsText.GroupVolumeMilestones),
        WorkFields.Text(
            "OpeningState",
            WorksFieldsText.FieldVolumeOpeningState,
            WorksFieldsText.GroupVolumeMilestones),
        WorkFields.Text(
            "EndingState",
            WorksFieldsText.FieldVolumeEndingState,
            WorksFieldsText.GroupVolumeMilestones),

        WorkFields.Text(
            "GenerationHints",
            WorksFieldsText.FieldVolumeGenerationHints,
            WorksFieldsText.GroupVolumeHints)
    ];
}
