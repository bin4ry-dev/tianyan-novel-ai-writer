using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkPlaceFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text("Scale", WorksFieldsText.FieldPlaceScale, WorksFieldsText.GroupPlaceBasic),
        WorkFields.Text("Description", WorksFieldsText.FieldPlaceDescription, WorksFieldsText.GroupPlaceBasic),

        WorkFields.Table(
            "Environment",
            WorksFieldsText.FieldPlaceEnvironment,
            WorksFieldsText.GroupPlaceEnvironment,
            [
                WorkFields.Text(
                    "Aspect",
                    WorksFieldsText.FieldPlaceEnvironmentAspect,
                    WorksFieldsText.GroupPlaceEnvironment),
                WorkFields.Text(
                    "Note",
                    WorksFieldsText.FieldPlaceEnvironmentNote,
                    WorksFieldsText.GroupPlaceEnvironment)
            ]),

        WorkFields.Text("Significance", WorksFieldsText.FieldPlaceSignificance, WorksFieldsText.GroupPlaceStory),
        WorkFields.Table(
            "Features",
            WorksFieldsText.FieldPlaceFeatures,
            WorksFieldsText.GroupPlaceStory,
            [
                WorkFields.Text(
                    "Name",
                    WorksFieldsText.FieldPlaceFeaturesName,
                    WorksFieldsText.GroupPlaceStory,
                    width: WorkFieldWidth.Half),
                WorkFields.Text(
                    "Kind",
                    WorksFieldsText.FieldPlaceFeaturesKind,
                    WorksFieldsText.GroupPlaceStory,
                    width: WorkFieldWidth.Half),
                WorkFields.Text("Note", WorksFieldsText.FieldPlaceFeaturesNote, WorksFieldsText.GroupPlaceStory)
            ]),
        WorkFields.Table(
            "Dangers",
            WorksFieldsText.FieldPlaceDangers,
            WorksFieldsText.GroupPlaceStory,
            [
                WorkFields.Text("Name", WorksFieldsText.FieldPlaceDangersName, WorksFieldsText.GroupPlaceStory),
                WorkFields.Text("Note", WorksFieldsText.FieldPlaceDangersNote, WorksFieldsText.GroupPlaceStory)
            ]),
        WorkFields.Reference(
            "Faction",
            WorksFieldsText.FieldPlaceFaction,
            WorksFieldsText.GroupPlaceStory,
            WorkDomains.FactionKey),
        WorkFields.Text(
            "FactionNote",
            WorksFieldsText.FieldPlaceFactionNote,
            WorksFieldsText.GroupPlaceStory)
    ];
}
