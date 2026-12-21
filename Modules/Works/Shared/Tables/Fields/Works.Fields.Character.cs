using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkCharacterFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text(
            "Gender",
            WorksFieldsText.FieldCharacterGender,
            WorksFieldsText.GroupCharacterBasic,
            width: WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text(
            "Age",
            WorksFieldsText.FieldCharacterAge,
            WorksFieldsText.GroupCharacterBasic,
            width: WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text(
            "Identity",
            WorksFieldsText.FieldCharacterIdentity,
            WorksFieldsText.GroupCharacterBasic,
            WorkFieldFill.Input,
            WorkFieldWidth.Third,
            singleLine: true),
        WorkFields.Text(
            "HairColor",
            WorksFieldsText.FieldCharacterHairColor,
            WorksFieldsText.GroupCharacterBasic,
            width: WorkFieldWidth.Half,
            singleLine: true),
        WorkFields.Text(
            "EyeColor",
            WorksFieldsText.FieldCharacterEyeColor,
            WorksFieldsText.GroupCharacterBasic,
            width: WorkFieldWidth.Half,
            singleLine: true),
        WorkFields.Text(
            "Appearance",
            WorksFieldsText.FieldCharacterAppearance,
            WorksFieldsText.GroupCharacterBasic),
        WorkFields.Text(
            "Origin",
            WorksFieldsText.FieldCharacterOrigin,
            WorksFieldsText.GroupCharacterBasic),
        WorkFields.Text(
            "Personality",
            WorksFieldsText.FieldCharacterPersonality,
            WorksFieldsText.GroupCharacterBasic),

        WorkFields.Table(
            "Relations",
            WorksFieldsText.FieldCharacterRelations,
            WorksFieldsText.GroupCharacterRelations,
            [
                WorkFields.Reference(
                    "Target",
                    WorksFieldsText.FieldCharacterRelationsTarget,
                    WorksFieldsText.GroupCharacterRelations,
                    WorkDomains.CharacterKey,
                    width: WorkFieldWidth.Third,
                    reciprocal: true),
                WorkFields.Text(
                    "Type",
                    WorksFieldsText.FieldCharacterRelationsType,
                    WorksFieldsText.GroupCharacterRelations,
                    width: WorkFieldWidth.Third),
                WorkFields.Text(
                    "Emotion",
                    WorksFieldsText.FieldCharacterRelationsEmotion,
                    WorksFieldsText.GroupCharacterRelations,
                    width: WorkFieldWidth.Third),
                WorkFields.Text(
                    "Note",
                    WorksFieldsText.FieldCharacterRelationsNote,
                    WorksFieldsText.GroupCharacterRelations)
            ]),

        WorkFields.Text("Want", WorksFieldsText.FieldCharacterWant, WorksFieldsText.GroupCharacterArc),
        WorkFields.Text("Need", WorksFieldsText.FieldCharacterNeed, WorksFieldsText.GroupCharacterArc),
        WorkFields.Text("FlawBelief", WorksFieldsText.FieldCharacterFlawBelief, WorksFieldsText.GroupCharacterArc),
        WorkFields.Text("GrowthPath", WorksFieldsText.FieldCharacterGrowthPath, WorksFieldsText.GroupCharacterArc),

        WorkFields.Table(
            "Abilities",
            WorksFieldsText.FieldCharacterAbilities,
            WorksFieldsText.GroupCharacterAbilities,
            [
                WorkFields.Text(
                    "Name",
                    WorksFieldsText.FieldCharacterAbilitiesName,
                    WorksFieldsText.GroupCharacterAbilities,
                    width: WorkFieldWidth.Third),
                WorkFields.Text(
                    "Kind",
                    WorksFieldsText.FieldCharacterAbilitiesKind,
                    WorksFieldsText.GroupCharacterAbilities,
                    width: WorkFieldWidth.Third),
                WorkFields.Text(
                    "Level",
                    WorksFieldsText.FieldCharacterAbilitiesLevel,
                    WorksFieldsText.GroupCharacterAbilities,
                    width: WorkFieldWidth.Third),
                WorkFields.Text(
                    "Note",
                    WorksFieldsText.FieldCharacterAbilitiesNote,
                    WorksFieldsText.GroupCharacterAbilities)
            ]),

        WorkFields.Table(
            "Possessions",
            WorksFieldsText.FieldCharacterPossessions,
            WorksFieldsText.GroupCharacterPossessions,
            [
                WorkFields.Text(
                    "Name",
                    WorksFieldsText.FieldCharacterPossessionsName,
                    WorksFieldsText.GroupCharacterPossessions,
                    width: WorkFieldWidth.Half),
                WorkFields.Text(
                    "Kind",
                    WorksFieldsText.FieldCharacterPossessionsKind,
                    WorksFieldsText.GroupCharacterPossessions,
                    width: WorkFieldWidth.Half),
                WorkFields.Text(
                    "Note",
                    WorksFieldsText.FieldCharacterPossessionsNote,
                    WorksFieldsText.GroupCharacterPossessions)
            ])
    ];
}
