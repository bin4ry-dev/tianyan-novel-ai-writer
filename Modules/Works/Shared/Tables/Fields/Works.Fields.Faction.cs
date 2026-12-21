using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkFactionFields
{
    public static IReadOnlyList<WorkFieldRow> All { get; } =
    [
        WorkFields.Text(
            "Goal",
            WorksFieldsText.FieldFactionGoal,
            WorksFieldsText.GroupFactionBasic,
            WorkFieldFill.Input),
        WorkFields.Text("Strength", WorksFieldsText.FieldFactionStrength, WorksFieldsText.GroupFactionBasic),
        WorkFields.Text("Reach", WorksFieldsText.FieldFactionReach, WorksFieldsText.GroupFactionBasic),

        WorkFields.Reference(
            "Leader",
            WorksFieldsText.FieldFactionLeader,
            WorksFieldsText.GroupFactionMembers,
            WorkDomains.CharacterKey),
        WorkFields.Reference(
            "CoreMembers",
            WorksFieldsText.FieldFactionCoreMembers,
            WorksFieldsText.GroupFactionMembers,
            WorkDomains.CharacterKey,
            true),
        WorkFields.Text(
            "MemberTraits",
            WorksFieldsText.FieldFactionMemberTraits,
            WorksFieldsText.GroupFactionMembers),

        WorkFields.Reference(
            "Allies",
            WorksFieldsText.FieldFactionAllies,
            WorksFieldsText.GroupFactionRelations,
            WorkDomains.FactionKey,
            true,
            reciprocal: true),
        WorkFields.Reference(
            "Enemies",
            WorksFieldsText.FieldFactionEnemies,
            WorksFieldsText.GroupFactionRelations,
            WorkDomains.FactionKey,
            true,
            reciprocal: true),
        WorkFields.Reference(
            "Competitors",
            WorksFieldsText.FieldFactionCompetitors,
            WorksFieldsText.GroupFactionRelations,
            WorkDomains.FactionKey,
            true,
            reciprocal: true),
        WorkFields.Text(
            "RelationNotes",
            WorksFieldsText.FieldFactionRelationNotes,
            WorksFieldsText.GroupFactionRelations)
    ];
}
