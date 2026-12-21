using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public static class WorksLedgerText
{
    public static string NoticeFrameChanged => Manager.Text();

    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Works.Resources.WorksLedgerText");

    public static string LeafTracking => Manager.Text();

    public static string HintTracking => Manager.Text();

    public static string HintTrackingEntities => Manager.Text();

    public static string HintTrackingMerge => Manager.Text();

    public static string HintTrackingPromote => Manager.Text();

    public static string HintTrackingRecords => Manager.Text();

    public static string HintTrackingGaps => Manager.Text();

    public static string HintTrackingFaults => Manager.Text();

    public static string HintTrackingUnbooked => Manager.Text();

    public static string HintTrackingLoose => Manager.Text();

    public static string HintTrackingShaky => Manager.Text();

    public static string HintLedgerStale => Manager.Text();

    public static string SectionLedgerEntities => Manager.Text();

    public static string SectionLedgerRecords => Manager.Text();

    public static string SectionLedgerFaults => Manager.Text();

    public static string SectionLedgerGaps => Manager.Text();

    public static string SectionLedgerUnbooked => Manager.Text();

    public static string SectionLedgerLoose => Manager.Text();

    public static string SectionLedgerShaky => Manager.Text();

    public static string SectionLedgerStale => Manager.Text();

    public static string SectionLedgerDigests => Manager.Text();

    public static string SectionLedgerIndexes => Manager.Text();

    public static string ButtonLedgerIndex => Manager.Text();

    public static string StatusLedgerIndexEmpty => Manager.Text();

    public static string StatusLedgerIndexOff => Manager.Text();

    public static string StatusLedgerIndexStopped => Manager.Text();

    public static string HintTrackingIndexes => Manager.Text();

    public static string StatusLedgerIndexed(string count)
    {
        return Manager.Format(nameof(StatusLedgerIndexed), count);
    }

    public static string StatusIndexStaleTitle => Manager.Text();

    public static string StatusIndexStaleMessage(string count)
    {
        return Manager.Format(nameof(StatusIndexStaleMessage), count);
    }

    public static string HintTrackingDigests => Manager.Text();

    public static string StatusLedgerMended(string count)
    {
        return Manager.Format(nameof(StatusLedgerMended), count);
    }

    public static string NoneLedgerEntities => Manager.Text();

    public static string NoneLedgerRecords => Manager.Text();

    public static string NoneLedgerFaults => Manager.Text();

    public static string FieldLedgerName => Manager.Text();

    public static string FieldLedgerTarget => Manager.Text();

    public static string ButtonLedgerRename => Manager.Text();

    public static string ButtonLedgerMerge => Manager.Text();

    public static string ButtonLedgerPromote => Manager.Text();

    public static string ButtonLedgerRemove => Manager.Text();

    public static string ButtonLedgerCreate => Manager.Text();

    public static string ButtonLedgerAdopt => Manager.Text();

    public static string ButtonLedgerRevise => Manager.Text();

    public static string ButtonLedgerDeclare => Manager.Text();

    public static string AccessLedgerEntities => Manager.Text();

    public static string AccessLedgerPartitions => Manager.Text();

    public static string AccessLedgerFaults => Manager.Text();

    public static string SummaryLedgerElided(string count)
    {
        return Manager.Format(nameof(SummaryLedgerElided), count);
    }

    public static string SummaryLedgerAuthored => Manager.Text();

    public static string SummaryLedgerDeclared => Manager.Text();

    public static string SummaryLedgerBooked => Manager.Text();

    public static string SummaryLedgerPending => Manager.Text();

    public static string SummaryLedgerFailed => Manager.Text();

    public static string SummaryLedgerStale => Manager.Text();

    public static string StatusLedgerMergeRefused => Manager.Text();

    public static string StatusLedgerPromoteRefused => Manager.Text();

    public static string StatusLedgerRemoveRefused => Manager.Text();

    public static string StatusLedgerAdoptNoVolume => Manager.Text();

    public static string StatusLedgerAdoptNothing => Manager.Text();

    public static string StatusLedgerDeclaring(string chapter)
    {
        return Manager.Format(nameof(StatusLedgerDeclaring), chapter);
    }

    public static string StatusLedgerDeclared(string chapter)
    {
        return Manager.Format(nameof(StatusLedgerDeclared), chapter);
    }

    public static string StatusLedgerDeclareRefused(string chapter)
    {
        return Manager.Format(nameof(StatusLedgerDeclareRefused), chapter);
    }

    public static string StatusLedgerDeclareStopped(string chapter)
    {
        return Manager.Format(nameof(StatusLedgerDeclareStopped), chapter);
    }

    public static string StatusLedgerRevising(string name)
    {
        return Manager.Format(nameof(StatusLedgerRevising), name);
    }

    public static string StatusLedgerRevised(string name)
    {
        return Manager.Format(nameof(StatusLedgerRevised), name);
    }

    public static string StatusLedgerReviseStopped(string name)
    {
        return Manager.Format(nameof(StatusLedgerReviseStopped), name);
    }

    public static string StatusLedgerReviseRefused(string name)
    {
        return Manager.Format(nameof(StatusLedgerReviseRefused), name);
    }

    public static string StatusLedgerAdopted(string count, string volume)
    {
        return Manager.Format(nameof(StatusLedgerAdopted), count, volume);
    }

    public static string StatusLedgerRenamed(string name)
    {
        return Manager.Format(nameof(StatusLedgerRenamed), name);
    }

    public static string StatusLedgerPromoted(string name, string entry)
    {
        return Manager.Format(nameof(StatusLedgerPromoted), name, entry);
    }

    public static string StatusLedgerMerged(string source, string target)
    {
        return Manager.Format(nameof(StatusLedgerMerged), source, target);
    }

    public static string StatusLedgerRemoved(string name)
    {
        return Manager.Format(nameof(StatusLedgerRemoved), name);
    }

    public static string StatusLedgerCreated(string entity)
    {
        return Manager.Format(nameof(StatusLedgerCreated), entity);
    }

    public static string MessageLedgerRemove(string name)
    {
        return Manager.Format(nameof(MessageLedgerRemove), name);
    }

    public static string LedgerCharacterStates => Manager.Text();

    public static string LedgerCharacterPlaces => Manager.Text();

    public static string LedgerConflicts => Manager.Text();

    public static string LedgerForeshadowings => Manager.Text();

    public static string LedgerPlotPoints => Manager.Text();

    public static string LedgerPlaceStates => Manager.Text();

    public static string LedgerFactionStates => Manager.Text();

    public static string LedgerTimeline => Manager.Text();

    public static string LedgerProps => Manager.Text();

    public static string LedgerSecrets => Manager.Text();

    public static string LedgerPledges => Manager.Text();

    public static string LedgerDeadlines => Manager.Text();

    public static string LedgerEntityProp => Manager.Text();

    public static string LedgerEntitySecret => Manager.Text();

    public static string LedgerEntityPledge => Manager.Text();

    public static string LedgerEntityDeadline => Manager.Text();

    public static string LedgerEntityDraftCharacter => Manager.Text();

    public static string LedgerEntityDraftFaction => Manager.Text();

    public static string LedgerEntityDraftPlace => Manager.Text();

    public static string NoticeFieldsMissing(string fields)
    {
        return Manager.Format(nameof(NoticeFieldsMissing), fields);
    }

    public static string NoticeReferenceDangling(string owner, string reference)
    {
        return Manager.Format(nameof(NoticeReferenceDangling), owner, reference);
    }

    public static string NoticeReferenceDomainMismatch(string owner, string field, string reference, string domain)
    {
        return Manager.Format(nameof(NoticeReferenceDomainMismatch), owner, field, reference, domain);
    }

    public static string NoticeReferenceProse(string owner, string field, string reference)
    {
        return Manager.Format(nameof(NoticeReferenceProse), owner, field, reference);
    }

    public static string NoticeReferencePacked(string owner, string field, string count)
    {
        return Manager.Format(nameof(NoticeReferencePacked), owner, field, count);
    }

    public static string NoticeReferenceAmbiguous(string owner, string field, string reference)
    {
        return Manager.Format(nameof(NoticeReferenceAmbiguous), owner, field, reference);
    }

    public static string NoticeSiblingDuplicate(string name)
    {
        return Manager.Format(nameof(NoticeSiblingDuplicate), name);
    }

    public static string NoticeOutputShapeBroken(string domain)
    {
        return Manager.Format(nameof(NoticeOutputShapeBroken), domain);
    }

    public static string NoticeSlotRepeated(string indexes, string offered)
    {
        return Manager.Format(nameof(NoticeSlotRepeated), indexes, offered);
    }

    public static string NoticeSlotUnknown(string indexes, string offered)
    {
        return Manager.Format(nameof(NoticeSlotUnknown), indexes, offered);
    }

    public static string NoticePackageChapterGap(string volume, string chapters)
    {
        return Manager.Format(nameof(NoticePackageChapterGap), volume, chapters);
    }

    public static string NoticePackageBlueprintRepeated(string chapter, string blueprints)
    {
        return Manager.Format(nameof(NoticePackageBlueprintRepeated), chapter, blueprints);
    }

    public static string NoticePackageChapterWithoutBlueprint(string chapter)
    {
        return Manager.Format(nameof(NoticePackageChapterWithoutBlueprint), chapter);
    }

    public static string NoticePackageBlueprintVolume(string blueprint, string placed, string chapter, string owner)
    {
        return Manager.Format(nameof(NoticePackageBlueprintVolume), blueprint, placed, chapter, owner);
    }

    public static string NoticeAllocationNoPlots => Manager.Text();

    public static string NoticeScaleUnplanned => Manager.Text();

    public static string NoticeScaleUnframed => Manager.Text();

    public static string NoticeReferenceOffStage(string chapter, string entity)
    {
        return Manager.Format(nameof(NoticeReferenceOffStage), chapter, entity);
    }

    public static string NoticePackagePlotUnplaced(string plot)
    {
        return Manager.Format(nameof(NoticePackagePlotUnplaced), plot);
    }

    public static string NoticePackageEntityUnused(string domain, string entry)
    {
        return Manager.Format(nameof(NoticePackageEntityUnused), domain, entry);
    }

    public static string NoticeAllocationUnknownStage(string plot)
    {
        return Manager.Format(nameof(NoticeAllocationUnknownStage), plot);
    }

    public static string NoticeAllocationCycle(string plots)
    {
        return Manager.Format(nameof(NoticeAllocationCycle), plots);
    }

    public static string NoticeAllocationEmptyVolume(string number)
    {
        return Manager.Format(nameof(NoticeAllocationEmptyVolume), number);
    }

    public static string NoticeAllocationNoClimax(string number)
    {
        return Manager.Format(nameof(NoticeAllocationNoClimax), number);
    }

    public static string NoticeAllocationTooManyPlots(string number, string chapters, string plots)
    {
        return Manager.Format(nameof(NoticeAllocationTooManyPlots), number, chapters, plots);
    }

    public static string NoticeAllocationTooManyVolumes(string volumes, string chapters)
    {
        return Manager.Format(nameof(NoticeAllocationTooManyVolumes), volumes, chapters);
    }

    public static string NoticeAllocationChapterMismatch(string allotted, string chapters)
    {
        return Manager.Format(nameof(NoticeAllocationChapterMismatch), allotted, chapters);
    }

    public static string NoticeAllocationOutOfOrder(string plot, string prerequisite)
    {
        return Manager.Format(nameof(NoticeAllocationOutOfOrder), plot, prerequisite);
    }

    public static string NoticeLedgerForeshadowRepeatedSetup(string foreshadow)
    {
        return Manager.Format(nameof(NoticeLedgerForeshadowRepeatedSetup), foreshadow);
    }

    public static string NoticeLedgerForeshadowRevealBeforeSetup(string foreshadow)
    {
        return Manager.Format(nameof(NoticeLedgerForeshadowRevealBeforeSetup), foreshadow);
    }

    public static string NoticeLedgerConflictBackward(string conflict, string from, string to)
    {
        return Manager.Format(nameof(NoticeLedgerConflictBackward), conflict, from, to);
    }

    public static string NoticeLedgerTrustDeltaTooLarge(
        string character,
        string target,
        string delta,
        string limit)
    {
        return Manager.Format(nameof(NoticeLedgerTrustDeltaTooLarge), character, target, delta, limit);
    }

    public static string NoticeLedgerLevelChangedWithoutEvent(string character, string from, string to)
    {
        return Manager.Format(nameof(NoticeLedgerLevelChangedWithoutEvent), character, from, to);
    }

    public static string NoticeLedgerAbilityLostWithoutEvent(string character, string ability)
    {
        return Manager.Format(nameof(NoticeLedgerAbilityLostWithoutEvent), character, ability);
    }

    public static string NoticeLedgerMovementChainBreak(string character, string previous, string next)
    {
        return Manager.Format(nameof(NoticeLedgerMovementChainBreak), character, previous, next);
    }

    public static string NoticeLedgerPropHolderMismatch(string prop, string holder, string claimed)
    {
        return Manager.Format(nameof(NoticeLedgerPropHolderMismatch), prop, holder, claimed);
    }

    public static string NoticeLedgerRelationContradiction(string left, string right)
    {
        return Manager.Format(nameof(NoticeLedgerRelationContradiction), left, right);
    }

    public static string NoticeLedgerPledgeStatusBackward(string pledge, string from, string to)
    {
        return Manager.Format(nameof(NoticeLedgerPledgeStatusBackward), pledge, from, to);
    }

    public static string NoticeLedgerDeadlineWithoutDue(string deadline)
    {
        return Manager.Format(nameof(NoticeLedgerDeadlineWithoutDue), deadline);
    }

    public static string NoticeLedgerDeadlineStatusBackward(string deadline, string from, string to)
    {
        return Manager.Format(nameof(NoticeLedgerDeadlineStatusBackward), deadline, from, to);
    }

    public static string NoticeLedgerSecretKnowerRepeated(string knower, string secret)
    {
        return Manager.Format(nameof(NoticeLedgerSecretKnowerRepeated), knower, secret);
    }

    public static string NoticeLedgerSecretStatusBackward(string secret, string from, string to)
    {
        return Manager.Format(nameof(NoticeLedgerSecretStatusBackward), secret, from, to);
    }

    public static string NoticeLedgerEntityMissing(string entity)
    {
        return Manager.Format(nameof(NoticeLedgerEntityMissing), entity);
    }

    public static string NoticeLedgerEntityAppended(string name, string domain, string kind, string entity)
    {
        return Manager.Format(nameof(NoticeLedgerEntityAppended), name, domain, kind, entity);
    }

    public static string NoticeProseDropped(string wanted, string domain)
    {
        return Manager.Format(nameof(NoticeProseDropped), wanted, domain);
    }

    public static string NoticeProseMismatched(string wanted, string named, string other)
    {
        return Manager.Format(nameof(NoticeProseMismatched), wanted, named, other);
    }

    public static string NoticePackageVolumeReference(string volume, string reference)
    {
        return Manager.Format(nameof(NoticePackageVolumeReference), volume, reference);
    }

    public static string NoticePackageChapterReference(string chapter, string reference)
    {
        return Manager.Format(nameof(NoticePackageChapterReference), chapter, reference);
    }

    public static string NoticePackageBlueprintReference(string blueprint, string reference)
    {
        return Manager.Format(nameof(NoticePackageBlueprintReference), blueprint, reference);
    }

    public static string NoticePackageChapterWithoutVolume(string chapter)
    {
        return Manager.Format(nameof(NoticePackageChapterWithoutVolume), chapter);
    }

    public static string NoticePackageBlueprintWithoutChapter(string blueprint)
    {
        return Manager.Format(nameof(NoticePackageBlueprintWithoutChapter), blueprint);
    }

    public static string NoticePackageDuplicateNumber(string number, string chapters)
    {
        return Manager.Format(nameof(NoticePackageDuplicateNumber), number, chapters);
    }

    public static string NoticePackageBeyondChapter(string blueprint, string reference)
    {
        return Manager.Format(nameof(NoticePackageBeyondChapter), blueprint, reference);
    }

    public static string NoticePackageChapterOutsideVolume(
        string chapter,
        string number,
        string volume,
        string range)
    {
        return Manager.Format(
            nameof(NoticePackageChapterOutsideVolume),
            chapter,
            number,
            volume,
            range);
    }

    public static string NoticePackageStagingMismatch(string volume, string reference)
    {
        return Manager.Format(nameof(NoticePackageStagingMismatch), volume, reference);
    }

    public static string NoticePackageForeshadowNeverPaid(string plot)
    {
        return Manager.Format(nameof(NoticePackageForeshadowNeverPaid), plot);
    }

    public static string NoticePackageConflictNeverTouched(string plot)
    {
        return Manager.Format(nameof(NoticePackageConflictNeverTouched), plot);
    }

    public static string NoticePackageEmptyChapter(string chapter)
    {
        return Manager.Format(nameof(NoticePackageEmptyChapter), chapter);
    }

    public static string NoticePackageEmptyWork => Manager.Text();

    public static string NoticePackageNothingToPack => Manager.Text();

    public static string NoticeProseShapeBroken => Manager.Text();

    public static string NoticeProseHalvesRepeated => Manager.Text();

    public static string NoticeProseRefused => Manager.Text();

    public static string NoticeProseOpeningRepeated => Manager.Text();

    public static string NoticeProseMissedReport(string entity, string partition)
    {
        return Manager.Format(nameof(NoticeProseMissedReport), entity, partition);
    }

    public static string NoticeProsePatched(string entity, string partition)
    {
        return Manager.Format(nameof(NoticeProsePatched), entity, partition);
    }

    public static string NoticeProsePartitionMissing(string partitions)
    {
        return Manager.Format(nameof(NoticeProsePartitionMissing), partitions);
    }

    public static string NoticeProseUnknownEntity(string entity)
    {
        return Manager.Format(nameof(NoticeProseUnknownEntity), entity);
    }

    public static string NoticeProseResolved(string wanted, string resolved)
    {
        return Manager.Format(nameof(NoticeProseResolved), wanted, resolved);
    }

    public static string NoticeProseWordCount(string written, string target)
    {
        return Manager.Format(nameof(NoticeProseWordCount), written, target);
    }

    public static string NoticeProseEmpty => Manager.Text();

    public static string NoticePolishOverflow(string polished, string original, string over)
    {
        return Manager.Format(nameof(NoticePolishOverflow), polished, original, over);
    }

    public static string NoticePolishShrunk(string polished, string original)
    {
        return Manager.Format(nameof(NoticePolishShrunk), polished, original);
    }

    public static string NoticePolishDropped(string entity, string polished, string original)
    {
        return Manager.Format(nameof(NoticePolishDropped), entity, polished, original);
    }

    public static string NoticePolishMerged(string polished, string original)
    {
        return Manager.Format(nameof(NoticePolishMerged), polished, original);
    }

    public static string NoticePolishUnchanged => Manager.Text();

    public static string NoticePolishWriteFailed => Manager.Text();

    public static string NoticeProseParagraphRepeated(string left, string right)
    {
        return Manager.Format(nameof(NoticeProseParagraphRepeated), left, right);
    }

    public static string StatusSessionLostMessage(string session)
    {
        return Manager.Format(nameof(StatusSessionLostMessage), session);
    }
}
