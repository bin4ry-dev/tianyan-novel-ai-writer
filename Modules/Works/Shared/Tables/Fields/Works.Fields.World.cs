using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkWorldFields
{
    public const string WorldStructure = "WorldStructure";

    public const string PowerSystem = "PowerSystem";

    public const string ConservationLaw = "ConservationLaw";

    public const string SenseLaw = "SenseLaw";

    public const string CognitionLaw = "CognitionLaw";

    public const string TimeSpaceLaw = "TimeSpaceLaw";

    public const string LifeDeathLaw = "LifeDeathLaw";

    public static IReadOnlyList<WorkFieldChoice> SystemKinds { get; } =
    [
        new WorkFieldChoice(WorldStructure, WorksFieldsText.SystemKindWorldStructure),
        new WorkFieldChoice(PowerSystem, WorksFieldsText.SystemKindPowerSystem),
        new WorkFieldChoice(ConservationLaw, WorksFieldsText.SystemKindConservationLaw),
        new WorkFieldChoice(SenseLaw, WorksFieldsText.SystemKindSenseLaw),
        new WorkFieldChoice(CognitionLaw, WorksFieldsText.SystemKindCognitionLaw),
        new WorkFieldChoice(TimeSpaceLaw, WorksFieldsText.SystemKindTimeSpaceLaw),
        new WorkFieldChoice(LifeDeathLaw, WorksFieldsText.SystemKindLifeDeathLaw)
    ];

    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text("OneLineSummary", WorksFieldsText.FieldWorldOneLineSummary, WorksFieldsText.GroupWorldCore),
        WorkFields.Table(
            "Systems",
            WorksFieldsText.FieldWorldSystems,
            WorksFieldsText.GroupWorldCore,
            [
                WorkFields.Text(
                    "Name",
                    WorksFieldsText.FieldWorldSystemsName,
                    WorksFieldsText.GroupWorldCore,
                    width: WorkFieldWidth.ThreeQuarters,
                    singleLine: true),
                WorkFields.Choice(
                    "Kind",
                    WorksFieldsText.FieldWorldSystemsKind,
                    WorksFieldsText.GroupWorldCore,
                    SystemKinds,
                    width: WorkFieldWidth.Quarter),
                WorkFields.Text("Rules", WorksFieldsText.FieldWorldSystemsRules, WorksFieldsText.GroupWorldCore),
                WorkFields.Text("Levels", WorksFieldsText.FieldWorldSystemsLevels, WorksFieldsText.GroupWorldCore)
            ]),

        WorkFields.Table(
            "HardRules",
            WorksFieldsText.FieldWorldHardRules,
            WorksFieldsText.GroupWorldRules,
            [
                WorkFields.Text("Rule", WorksFieldsText.FieldWorldHardRulesRule, WorksFieldsText.GroupWorldRules),
                WorkFields.Text("Reason", WorksFieldsText.FieldWorldHardRulesReason, WorksFieldsText.GroupWorldRules)
            ]),
        WorkFields.Table(
            "SoftRules",
            WorksFieldsText.FieldWorldSoftRules,
            WorksFieldsText.GroupWorldRules,
            [
                WorkFields.Text("Rule", WorksFieldsText.FieldWorldSoftRulesRule, WorksFieldsText.GroupWorldRules),
                WorkFields.Text(
                    "Condition",
                    WorksFieldsText.FieldWorldSoftRulesCondition,
                    WorksFieldsText.GroupWorldRules)
            ]),

        WorkFields.Text("Origins", WorksFieldsText.FieldWorldOrigins, WorksFieldsText.GroupWorldHistory),
        WorkFields.Table(
            "KeyEvents",
            WorksFieldsText.FieldWorldKeyEvents,
            WorksFieldsText.GroupWorldHistory,
            [
                WorkFields.Text("Era", WorksFieldsText.FieldWorldKeyEventsEra, WorksFieldsText.GroupWorldHistory),
                WorkFields.Text("Event", WorksFieldsText.FieldWorldKeyEventsEvent, WorksFieldsText.GroupWorldHistory),
                WorkFields.Text("Impact", WorksFieldsText.FieldWorldKeyEventsImpact, WorksFieldsText.GroupWorldHistory)
            ]),
        WorkFields.Text("RecentPast", WorksFieldsText.FieldWorldRecentPast, WorksFieldsText.GroupWorldHistory),
        WorkFields.Text("StatusQuo", WorksFieldsText.FieldWorldStatusQuo, WorksFieldsText.GroupWorldHistory)
    ];
}
