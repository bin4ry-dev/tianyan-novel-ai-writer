using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkLedgerRule(
    string Key,
    string Family,
    AgentIssueSeverity Severity,
    Func<IReadOnlyList<string>, string> Message)
{
    public bool Blocking { get; init; }

    public bool Rewrites { get; init; }
}

public static class WorkLedgerRules
{
    public const string ForeshadowingFamily = "Foreshadowing";

    public const string ConflictFamily = "Conflict";

    public const string CharacterStateFamily = "CharacterState";

    public const string MovementFamily = "Movement";

    public const string PropFamily = "Prop";

    public const string RelationFamily = "Relation";

    public const string PledgeFamily = "Pledge";

    public const string DeadlineFamily = "Deadline";

    public const string SecretFamily = "Secret";

    public const string AllocationFamily = "Allocation";

    public const string EntityFamily = "Entity";

    public const string PackagingFamily = "Packaging";

    public const string FieldFamily = "Field";

    public const string ReferenceFamily = "Reference";

    public const string DuplicateFamily = "Duplicate";

    public const string ForeshadowRepeatedSetup = "ForeshadowRepeatedSetup";

    public const string ForeshadowRevealBeforeSetup = "ForeshadowRevealBeforeSetup";

    public const string ConflictBackward = "ConflictBackward";

    public const string TrustDeltaTooLarge = "TrustDeltaTooLarge";

    public const string LevelChangedWithoutEvent = "LevelChangedWithoutEvent";

    public const string AbilityLostWithoutEvent = "AbilityLostWithoutEvent";

    public const string MovementChainBreak = "MovementChainBreak";

    public const string PropHolderMismatch = "PropHolderMismatch";

    public const string RelationContradiction = "RelationContradiction";

    public const string PledgeStatusBackward = "PledgeStatusBackward";

    public const string DeadlineWithoutDue = "DeadlineWithoutDue";

    public const string DeadlineStatusBackward = "DeadlineStatusBackward";

    public const string SecretKnowerRepeated = "SecretKnowerRepeated";

    public const string SecretStatusBackward = "SecretStatusBackward";

    public const string EntityMissing = "EntityMissing";

    public const string EntityAppended = "EntityAppended";

    public const string SessionLost = "SessionLost";

    public const string ChangesShapeBroken = "ChangesShapeBroken";

    public const string FieldsMissing = "FieldsMissing";

    public const string OutputShapeBroken = "OutputShapeBroken";

    public const string ReferenceDangling = "ReferenceDangling";

    public const string ReferenceOffStage = "ReferenceOffStage";

    public const string ReferenceDomainMismatch = "ReferenceDomainMismatch";

    public const string ReferenceProse = "ReferenceProse";

    public const string ReferencePacked = "ReferencePacked";

    public const string ReferenceAmbiguous = "ReferenceAmbiguous";

    public const string SiblingDuplicate = "SiblingDuplicate";

    public const string SlotRepeated = "SlotRepeated";

    public const string SlotUnknown = "SlotUnknown";

    public const string ChangesPartitionMissing = "ChangesPartitionMissing";

    public const string ChangesUnknownEntity = "ChangesUnknownEntity";

    public const string ChangesDropped = "ChangesDropped";

    public const string ChangesMismatched = "ChangesMismatched";

    public const string WordCountOff = "WordCountOff";

    public const string ProseEmpty = "ProseEmpty";

    public const string ParagraphRepeated = "ParagraphRepeated";

    public const string OpeningRepeated = "OpeningRepeated";

    public const string HalvesRepeated = "HalvesRepeated";

    public const string ProseRefused = "ProseRefused";

    public const string ChangesMissedReport = "ChangesMissedReport";

    public const string ChangesPatched = "ChangesPatched";

    public const string PolishOverflow = "PolishOverflow";

    public const string PolishShrunk = "PolishShrunk";

    public const string PolishDropped = "PolishDropped";

    public const string PolishMerged = "PolishMerged";

    public const string PolishUnchanged = "PolishUnchanged";

    public const string PolishWriteFailed = "PolishWriteFailed";

    public const string ChangesResolved = "ChangesResolved";

    public const string PlotBudgetConflict = "PlotBudgetConflict";

    public const string FrameChanged = "FrameChanged";

    public const string PackageVolumeReference = "PackageVolumeReference";

    public const string PackageChapterReference = "PackageChapterReference";

    public const string PackageBlueprintReference = "PackageBlueprintReference";

    public const string PackageChapterWithoutVolume = "PackageChapterWithoutVolume";

    public const string PackageBlueprintWithoutChapter = "PackageBlueprintWithoutChapter";

    public const string PackageChapterWithoutBlueprint = "PackageChapterWithoutBlueprint";

    public const string PackageDuplicateNumber = "PackageDuplicateNumber";

    public const string PackageChapterGap = "PackageChapterGap";

    public const string PackageBlueprintRepeated = "PackageBlueprintRepeated";

    public const string PackageBlueprintVolume = "PackageBlueprintVolume";

    public const string PackageBeyondChapter = "PackageBeyondChapter";

    public const string PackageChapterOutsideVolume = "PackageChapterOutsideVolume";

    public const string PackagePlotUnplaced = "PackagePlotUnplaced";

    public const string PackageEntityUnused = "PackageEntityUnused";

    public const string PackageStagingMismatch = "PackageStagingMismatch";

    public const string PackageForeshadowNeverPaid = "PackageForeshadowNeverPaid";

    public const string PackageConflictNeverTouched = "PackageConflictNeverTouched";

    public const string PackageEmptyChapter = "PackageEmptyChapter";

    public const string PackageEmptyWork = "PackageEmptyWork";

    public const string PackageNothingToPack = "PackageNothingToPack";

    public const string ScaleUnplanned = "ScaleUnplanned";

    public const string ScaleShortfall = "ScaleShortfall";

    public const string ScaleUnframed = "ScaleUnframed";

    public const string AllocationNoPlots = "AllocationNoPlots";

    public const string AllocationCycle = "AllocationCycle";

    public const string AllocationUnknownStage = "AllocationUnknownStage";

    public const string AllocationEmptyVolume = "AllocationEmptyVolume";

    public const string AllocationNoClimax = "AllocationNoClimax";

    public const string AllocationTooManyPlots = "AllocationTooManyPlots";

    public const string AllocationTooManyVolumes = "AllocationTooManyVolumes";

    public const string AllocationChapterMismatch = "AllocationChapterMismatch";

    public const string AllocationOutOfOrder = "AllocationOutOfOrder";

    public static IReadOnlyList<WorkLedgerRule> Consistency { get; } =
    [
        new WorkLedgerRule(
            ForeshadowRepeatedSetup,
            ForeshadowingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerForeshadowRepeatedSetup(At(arguments, 0))),

        new WorkLedgerRule(
            ForeshadowRevealBeforeSetup,
            ForeshadowingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerForeshadowRevealBeforeSetup(At(arguments, 0))),

        new WorkLedgerRule(
            ConflictBackward,
            ConflictFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerConflictBackward(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            TrustDeltaTooLarge,
            CharacterStateFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerTrustDeltaTooLarge(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2),
                At(arguments, 3))),

        new WorkLedgerRule(
            LevelChangedWithoutEvent,
            CharacterStateFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerLevelChangedWithoutEvent(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            AbilityLostWithoutEvent,
            CharacterStateFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerAbilityLostWithoutEvent(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            MovementChainBreak,
            MovementFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerMovementChainBreak(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            PropHolderMismatch,
            PropFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerPropHolderMismatch(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            RelationContradiction,
            RelationFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerRelationContradiction(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PledgeStatusBackward,
            PledgeFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerPledgeStatusBackward(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            DeadlineWithoutDue,
            DeadlineFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeLedgerDeadlineWithoutDue(At(arguments, 0))),

        new WorkLedgerRule(
            DeadlineStatusBackward,
            DeadlineFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerDeadlineStatusBackward(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            SecretKnowerRepeated,
            SecretFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeLedgerSecretKnowerRepeated(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            SecretStatusBackward,
            SecretFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeLedgerSecretStatusBackward(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2)))
    ];

    public static IReadOnlyList<WorkLedgerRule> Allocation { get; } =
    [
        new WorkLedgerRule(
            PlotBudgetConflict,
            AllocationFamily,
            AgentIssueSeverity.Error,
            _ => WorksPlanText.NoticePlotBudgetConflict) { Blocking = true },

        new WorkLedgerRule(
            AllocationNoPlots,
            AllocationFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeAllocationNoPlots)
        {
            Blocking = true
        },

        new WorkLedgerRule(
            AllocationCycle,
            AllocationFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeAllocationCycle(At(arguments, 0)))
        {
            Blocking = true
        },

        new WorkLedgerRule(
            ScaleUnplanned,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            _ => WorksLedgerText.NoticeScaleUnplanned),

        new WorkLedgerRule(
            ScaleUnframed,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            _ => WorksLedgerText.NoticeScaleUnframed),

        new WorkLedgerRule(
            ScaleShortfall,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksPlanText.NoticeScaleShortfall(
                At(arguments, 0),
                Number(arguments, 1),
                Number(arguments, 2),
                Number(arguments, 3))),

        new WorkLedgerRule(
            AllocationUnknownStage,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationUnknownStage(At(arguments, 0))),

        new WorkLedgerRule(
            AllocationEmptyVolume,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationEmptyVolume(At(arguments, 0))),

        new WorkLedgerRule(
            AllocationNoClimax,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationNoClimax(At(arguments, 0))),

        new WorkLedgerRule(
            AllocationTooManyPlots,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationTooManyPlots(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            AllocationTooManyVolumes,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationTooManyVolumes(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            AllocationChapterMismatch,
            AllocationFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeAllocationChapterMismatch(At(arguments, 0), At(arguments, 1)))
        {
            Blocking = true
        },

        new WorkLedgerRule(
            AllocationOutOfOrder,
            AllocationFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeAllocationOutOfOrder(At(arguments, 0), At(arguments, 1)))
    ];

    public static IReadOnlyList<WorkLedgerRule> Registry { get; } =
    [
        new WorkLedgerRule(
            EntityMissing,
            EntityFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeLedgerEntityMissing(At(arguments, 0))),

        new WorkLedgerRule(
            EntityAppended,
            EntityFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeLedgerEntityAppended(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2),
                At(arguments, 3))),

        new WorkLedgerRule(
            SessionLost,
            EntityFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.StatusSessionLostMessage(At(arguments, 0)))
    ];

    public static IReadOnlyList<WorkLedgerRule> Packaging { get; } =
    [
        new WorkLedgerRule(
            PackageVolumeReference,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageVolumeReference(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageChapterReference,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageChapterReference(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageBlueprintReference,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageBlueprintReference(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageChapterWithoutVolume,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageChapterWithoutVolume(At(arguments, 0))),

        new WorkLedgerRule(
            PackageBlueprintWithoutChapter,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageBlueprintWithoutChapter(At(arguments, 0))),

        new WorkLedgerRule(
            PackageChapterWithoutBlueprint,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageChapterWithoutBlueprint(At(arguments, 0))),

        new WorkLedgerRule(
            FrameChanged,
            PackagingFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeFrameChanged) { Blocking = true },

        new WorkLedgerRule(
            PackageDuplicateNumber,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageDuplicateNumber(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageChapterGap,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageChapterGap(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageBlueprintRepeated,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageBlueprintRepeated(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageBlueprintVolume,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageBlueprintVolume(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2),
                At(arguments, 3))),

        new WorkLedgerRule(
            PackageBeyondChapter,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageBeyondChapter(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageChapterOutsideVolume,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageChapterOutsideVolume(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2),
                At(arguments, 3))),

        new WorkLedgerRule(
            PackagePlotUnplaced,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackagePlotUnplaced(At(arguments, 0)))
        {
            Blocking = true
        },

        new WorkLedgerRule(
            PackageEntityUnused,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageEntityUnused(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageStagingMismatch,
            PackagingFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePackageStagingMismatch(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PackageForeshadowNeverPaid,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageForeshadowNeverPaid(At(arguments, 0))),

        new WorkLedgerRule(
            PackageConflictNeverTouched,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageConflictNeverTouched(At(arguments, 0))),

        new WorkLedgerRule(
            PackageEmptyChapter,
            PackagingFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticePackageEmptyChapter(At(arguments, 0))),

        new WorkLedgerRule(
            PackageEmptyWork,
            PackagingFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticePackageEmptyWork),

        new WorkLedgerRule(
            PackageNothingToPack,
            PackagingFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticePackageNothingToPack)
    ];

    public const string ProseFamily = "Prose";

    public static IReadOnlyList<WorkLedgerRule> Prose { get; } =
    [
        new WorkLedgerRule(
            ChangesShapeBroken,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeProseShapeBroken),

        new WorkLedgerRule(
            ChangesPartitionMissing,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeProsePartitionMissing(At(arguments, 0))),

        new WorkLedgerRule(
            ChangesUnknownEntity,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeProseUnknownEntity(At(arguments, 0))),

        new WorkLedgerRule(
            ChangesResolved,
            ProseFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeProseResolved(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            ChangesDropped,
            ProseFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeProseDropped(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            ChangesMismatched,
            ProseFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeProseMismatched(At(arguments, 0), At(arguments, 1), At(arguments, 2))),

        new WorkLedgerRule(
            WordCountOff,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeProseWordCount(At(arguments, 0), At(arguments, 1)))
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            ProseEmpty,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeProseEmpty)
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            ParagraphRepeated,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeProseParagraphRepeated(At(arguments, 0), At(arguments, 1)))
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            HalvesRepeated,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeProseHalvesRepeated)
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            OpeningRepeated,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeProseOpeningRepeated)
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            ProseRefused,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticeProseRefused)
        {
            Rewrites = true
        },

        new WorkLedgerRule(
            ChangesMissedReport,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeProseMissedReport(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            ChangesPatched,
            ProseFamily,
            AgentIssueSeverity.Notice,
            arguments => WorksLedgerText.NoticeProsePatched(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PolishOverflow,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePolishOverflow(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            PolishShrunk,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePolishShrunk(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PolishDropped,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePolishDropped(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            PolishMerged,
            ProseFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticePolishMerged(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            PolishUnchanged,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticePolishUnchanged),

        new WorkLedgerRule(
            PolishWriteFailed,
            ProseFamily,
            AgentIssueSeverity.Error,
            _ => WorksLedgerText.NoticePolishWriteFailed)
    ];

    public static IReadOnlyList<WorkLedgerRule> Fields { get; } =
    [
        new WorkLedgerRule(
            FieldsMissing,
            FieldFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeFieldsMissing(At(arguments, 0))),

        new WorkLedgerRule(
            OutputShapeBroken,
            FieldFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeOutputShapeBroken(At(arguments, 0))),

        new WorkLedgerRule(
            SlotRepeated,
            FieldFamily,
            AgentIssueSeverity.Error,
            arguments => WorksLedgerText.NoticeSlotRepeated(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            SlotUnknown,
            FieldFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeSlotUnknown(At(arguments, 0), At(arguments, 1)))
    ];

    public static IReadOnlyList<WorkLedgerRule> Reference { get; } =
    [
        new WorkLedgerRule(
            ReferenceOffStage,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferenceOffStage(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            ReferenceDangling,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferenceDangling(At(arguments, 0), At(arguments, 1))),

        new WorkLedgerRule(
            ReferenceDomainMismatch,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferenceDomainMismatch(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2),
                At(arguments, 3))),

        new WorkLedgerRule(
            ReferenceProse,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferenceProse(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            ReferencePacked,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferencePacked(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2))),

        new WorkLedgerRule(
            ReferenceAmbiguous,
            ReferenceFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeReferenceAmbiguous(
                At(arguments, 0),
                At(arguments, 1),
                At(arguments, 2)))
    ];

    public static IReadOnlyList<WorkLedgerRule> Duplicate { get; } =
    [
        new WorkLedgerRule(
            SiblingDuplicate,
            DuplicateFamily,
            AgentIssueSeverity.Warning,
            arguments => WorksLedgerText.NoticeSiblingDuplicate(At(arguments, 0)))
    ];

    public static IReadOnlyList<WorkLedgerRule> All { get; } =
        [.. Consistency, .. Allocation, .. Registry, .. Packaging, .. Prose, .. Fields, .. Reference, .. Duplicate];

    private static readonly FrozenDictionary<string, WorkLedgerRule> Rows =
        All.ToFrozenDictionary(rule => rule.Key, StringComparer.Ordinal);

    public static IReadOnlyList<string> Families { get; } =
    [
        .. Consistency.Select(rule => rule.Family).Distinct(StringComparer.Ordinal)
    ];

    public static WorkLedgerRule? Find(string? ruleKey)
    {
        return ruleKey is not null && Rows.TryGetValue(ruleKey, out WorkLedgerRule? rule) ? rule : null;
    }

    public static AgentIssue Issue(string ruleKey, params string[] arguments)
    {
        return new AgentIssue(ruleKey, Find(ruleKey)?.Severity ?? AgentIssueSeverity.Warning)
        {
            Arguments = arguments
        };
    }

    public static string Message(AgentIssue issue)
    {
        return Find(issue.RuleKey)?.Message(issue.Arguments) ?? issue.RuleKey;
    }

    public static bool Rewrites(string? ruleKey)
    {
        return Find(ruleKey)?.Rewrites == true;
    }

    public static bool Blocks(string? ruleKey)
    {
        return Find(ruleKey)?.Blocking == true;
    }

    private static string At(IReadOnlyList<string> arguments, int index)
    {
        return index < arguments.Count ? arguments[index] : string.Empty;
    }

    private static int Number(IReadOnlyList<string> arguments, int index)
    {
        return int.TryParse(
            At(arguments, index),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out int value)
                ? value
                : 0;
    }
}
