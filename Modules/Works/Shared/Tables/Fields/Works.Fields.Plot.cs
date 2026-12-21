using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkPlotFields
{
    public const string Wanted = "WantedCharacters";

    public const string WantedName = "Name";

    public const string WantedStanding = "Standing";

    public const string WantedNote = "Note";

    public const string VolumeMain = "VolumeMain";

    public const string MainPlot = "MainPlot";

    public const string SidePlot = "SidePlot";

    public const string Transition = "Transition";

    public const string ForeshadowSetup = "ForeshadowSetup";

    public const string ForeshadowReveal = "ForeshadowReveal";

    public static IReadOnlyList<WorkFieldChoice> EventTypes { get; } =
    [
        new WorkFieldChoice(VolumeMain, WorksFieldsText.EventTypeVolumeMain),
        new WorkFieldChoice(MainPlot, WorksFieldsText.EventTypeMainPlot),
        new WorkFieldChoice(SidePlot, WorksFieldsText.EventTypeSidePlot),
        new WorkFieldChoice(Transition, WorksFieldsText.EventTypeTransition),
        new WorkFieldChoice(ForeshadowSetup, WorksFieldsText.EventTypeForeshadowSetup),
        new WorkFieldChoice(ForeshadowReveal, WorksFieldsText.EventTypeForeshadowReveal)
    ];

    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Choice(
            "EventType",
            WorksFieldsText.FieldPlotEventType,
            WorksFieldsText.GroupPlotOverview,
            EventTypes,
            WorkFieldFill.Input,
            WorkFieldWidth.Third),
        WorkFields.Text(
            "Storyline",
            WorksFieldsText.FieldPlotStoryline,
            WorksFieldsText.GroupPlotOverview,
            WorkFieldFill.Input,
            WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text(
            "StoryTime",
            WorksFieldsText.FieldPlotStoryTime,
            WorksFieldsText.GroupPlotOverview,
            width: WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text(
            "OneLineSummary",
            WorksFieldsText.FieldPlotOneLineSummary,
            WorksFieldsText.GroupPlotOverview),
        WorkFields.Text("Trigger", WorksFieldsText.FieldPlotTrigger, WorksFieldsText.GroupPlotOverview),
        WorkFields.Reference(
            "Prerequisites",
            WorksFieldsText.FieldPlotPrerequisites,
            WorksFieldsText.GroupPlotOverview,
            WorkDomains.PlotKey,
            true),

        WorkFields.Reference(
            "PovCharacter",
            WorksFieldsText.FieldPlotPovCharacter,
            WorksFieldsText.GroupPlotParticipants,
            WorkDomains.CharacterKey,
            width: WorkFieldWidth.Half),
        WorkFields.Text(
            "TimeDuration",
            WorksFieldsText.FieldPlotTimeDuration,
            WorksFieldsText.GroupPlotParticipants,
            width: WorkFieldWidth.Half,
            singleLine: true),
        WorkFields.Reference(
            "Characters",
            WorksFieldsText.FieldPlotCharacters,
            WorksFieldsText.GroupPlotParticipants,
            WorkDomains.CharacterKey,
            true),
        WorkFields.Reference(
            "Factions",
            WorksFieldsText.FieldPlotFactions,
            WorksFieldsText.GroupPlotParticipants,
            WorkDomains.FactionKey,
            true),
        WorkFields.Reference(
            "Place",
            WorksFieldsText.FieldPlotPlace,
            WorksFieldsText.GroupPlotParticipants,
            WorkDomains.PlaceKey),
        WorkFields.Table(
            Wanted,
            WorksFieldsText.FieldPlotWanted,
            WorksFieldsText.GroupPlotParticipants,
            [
                WorkFields.Text(
                    WantedName,
                    WorksFieldsText.FieldPlotWantedName,
                    WorksFieldsText.GroupPlotParticipants,
                    width: WorkFieldWidth.Third,
                    singleLine: true),
                WorkFields.Text(
                    WantedStanding,
                    WorksFieldsText.FieldPlotWantedStanding,
                    WorksFieldsText.GroupPlotParticipants,
                    width: WorkFieldWidth.Third,
                    singleLine: true),
                WorkFields.Text(
                    WantedNote,
                    WorksFieldsText.FieldPlotWantedNote,
                    WorksFieldsText.GroupPlotParticipants)
            ]),

        WorkFields.Table(
            "Steps",
            WorksFieldsText.FieldPlotSteps,
            WorksFieldsText.GroupPlotSteps,
            [
                WorkFields.Text("Title", WorksFieldsText.FieldPlotStepsTitle, WorksFieldsText.GroupPlotSteps),
                WorkFields.Text("Goal", WorksFieldsText.FieldPlotStepsGoal, WorksFieldsText.GroupPlotSteps),
                WorkFields.Text("Conflict", WorksFieldsText.FieldPlotStepsConflict, WorksFieldsText.GroupPlotSteps),
                WorkFields.Text("Result", WorksFieldsText.FieldPlotStepsResult, WorksFieldsText.GroupPlotSteps),
                WorkFields.Text(
                    "EmotionCurve",
                    WorksFieldsText.FieldPlotStepsEmotionCurve,
                    WorksFieldsText.GroupPlotSteps)
            ],
            nonEmpty: true),

        WorkFields.Text("MainPlotPush", WorksFieldsText.FieldPlotMainPlotPush, WorksFieldsText.GroupPlotImpact),
        WorkFields.Text(
            "CharacterGrowth",
            WorksFieldsText.FieldPlotCharacterGrowth,
            WorksFieldsText.GroupPlotImpact),
        WorkFields.Text("WorldReveal", WorksFieldsText.FieldPlotWorldReveal, WorksFieldsText.GroupPlotImpact),
        WorkFields.Text("Gains", WorksFieldsText.FieldPlotGains, WorksFieldsText.GroupPlotImpact)
    ];
}
