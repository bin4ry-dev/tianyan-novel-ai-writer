using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkOutlineFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text(
            "OneLineOutline",
            WorksFieldsText.FieldOutlineOneLineOutline,
            WorksFieldsText.GroupOutlinePremise),
        WorkFields.Text("Theme", WorksFieldsText.FieldOutlineTheme, WorksFieldsText.GroupOutlinePremise),
        WorkFields.Text("CoreConflict", WorksFieldsText.FieldOutlineCoreConflict, WorksFieldsText.GroupOutlinePremise),
        WorkFields.Text("CoreDebate", WorksFieldsText.FieldOutlineCoreDebate, WorksFieldsText.GroupOutlinePremise),
        WorkFields.Text("EndingState", WorksFieldsText.FieldOutlineEndingState, WorksFieldsText.GroupOutlinePremise),
        WorkFields.Reference(
            "Protagonist",
            WorksFieldsText.FieldOutlineProtagonist,
            WorksFieldsText.GroupOutlinePremise,
            WorkDomains.CharacterKey,
            false,
            WorkFieldFill.Input,
            WorkFieldWidth.Third),
        WorkFields.Reference(
            "Antagonist",
            WorksFieldsText.FieldOutlineAntagonist,
            WorksFieldsText.GroupOutlinePremise,
            WorkDomains.CharacterKey,
            false,
            WorkFieldFill.Input,
            WorkFieldWidth.Third),

        WorkFields.Number(
            "TotalVolumeCount",
            WorksFieldsText.FieldOutlineTotalVolumeCount,
            WorksFieldsText.GroupOutlineStructure,
            WorkFieldFill.System,
            WorkFieldWidth.Half,
            singleLine: true),
        WorkFields.Number(
            "TotalChapterCount",
            WorksFieldsText.FieldOutlineTotalChapterCount,
            WorksFieldsText.GroupOutlineStructure,
            WorkFieldFill.System,
            WorkFieldWidth.Half,
            singleLine: true),
        WorkFields.Table(
            "VolumeAllocation",
            WorksFieldsText.FieldOutlineVolumeAllocation,
            WorksFieldsText.GroupOutlineStructure,
            [
                WorkFields.Number(
                    "Number",
                    WorksFieldsText.FieldOutlineVolumeAllocationNumber,
                    WorksFieldsText.GroupOutlineStructure,
                    WorkFieldFill.System,
                    WorkFieldWidth.Third),
                WorkFields.Number(
                    "StartChapter",
                    WorksFieldsText.FieldOutlineVolumeAllocationStartChapter,
                    WorksFieldsText.GroupOutlineStructure,
                    WorkFieldFill.System,
                    WorkFieldWidth.Third),
                WorkFields.Number(
                    "EndChapter",
                    WorksFieldsText.FieldOutlineVolumeAllocationEndChapter,
                    WorksFieldsText.GroupOutlineStructure,
                    WorkFieldFill.System,
                    WorkFieldWidth.Third),
                WorkFields.Reference(
                    "Plots",
                    WorksFieldsText.FieldOutlineVolumeAllocationPlots,
                    WorksFieldsText.GroupOutlineStructure,
                    WorkDomains.PlotKey,
                    true,
                    WorkFieldFill.System,
                    WorkFieldWidth.Half),
                WorkFields.Text(
                    "ChapterQuota",
                    WorksFieldsText.FieldOutlineVolumeAllocationChapterQuota,
                    WorksFieldsText.GroupOutlineStructure,
                    WorkFieldFill.System,
                    WorkFieldWidth.Half)
            ],
            WorkFieldFill.System),
        WorkFields.Text("Overview", WorksFieldsText.FieldOutlineOverview, WorksFieldsText.GroupOutlineStructure)
    ];
}
