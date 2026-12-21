using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public static class WorksText
{
    private static readonly ResourceManager Manager =
        TextResources.Table("TY.Modules.Works.Resources.WorksText");

    public static string StatusPositionRefused => Manager.Text();

    public static string ToolScaleVolumesArgument => Manager.Text();

    public static string NavigationTitle => Manager.Text();

    public static string PanelHeader => Manager.Text();

    public static string AccessTree => Manager.Text();

    public static string AccessModes => Manager.Text();

    public static string AccessWorks => Manager.Text();

    public static string AccessConversationMenu => Manager.Text();

    public static string StatusConversationEmpty => Manager.Text();

    public static string ModeConcept => Manager.Text();

    public static string ModeLedger => Manager.Text();

    public static string LeafConfig => Manager.Text();

    public static string LeafPackage => Manager.Text();

    public static string LeafPreview => Manager.Text();

    public static string LeafAudit => Manager.Text();

    public static string ExportLedger => Manager.Text();

    public static string ModeManuscript => Manager.Text();

    public static string BranchDesign => Manager.Text();

    public static string BranchWriting => Manager.Text();

    public static string BranchProse => Manager.Text();

    public static string BranchReadOnly(string name)
    {
        return Manager.Format(nameof(BranchReadOnly), name);
    }

    public static string DomainAnalysis => Manager.Text();

    public static string DomainMaterial => Manager.Text();

    public static string DomainWorld => Manager.Text();

    public static string DomainCharacter => Manager.Text();

    public static string DomainFaction => Manager.Text();

    public static string DomainPlace => Manager.Text();

    public static string DomainPlot => Manager.Text();

    public static string DomainOutline => Manager.Text();

    public static string DomainVolume => Manager.Text();

    public static string DomainChapter => Manager.Text();

    public static string DomainBlueprint => Manager.Text();

    public static string DomainManuscript => Manager.Text();

    public static string DomainPolish => Manager.Text();

    public static string DomainConversation => Manager.Text();

    public static string CategoryAnalysisRecord => Manager.Text();

    public static string CategoryMaterialConstruct => Manager.Text();

    public static string CategoryWorldSystem => Manager.Text();

    public static string CategoryCharacterProtagonist => Manager.Text();

    public static string CategoryCharacterMajor => Manager.Text();

    public static string CategoryCharacterKeySupporting => Manager.Text();

    public static string CategoryCharacterMinorSupporting => Manager.Text();

    public static string CategoryCharacterExtra => Manager.Text();

    public static string CategoryFactionGovernance => Manager.Text();

    public static string CategoryFactionCommercial => Manager.Text();

    public static string CategoryFactionMilitary => Manager.Text();

    public static string CategoryFactionAcademic => Manager.Text();

    public static string CategoryFactionBelief => Manager.Text();

    public static string CategoryFactionCommunity => Manager.Text();

    public static string CategoryFactionKinship => Manager.Text();

    public static string CategoryFactionUnderground => Manager.Text();

    public static string CategoryFactionAlliance => Manager.Text();

    public static string CategoryFactionOther => Manager.Text();

    public static string CategoryPlaceRegion => Manager.Text();

    public static string CategoryPlaceCity => Manager.Text();

    public static string CategoryPlaceBuilding => Manager.Text();

    public static string CategoryPlaceNature => Manager.Text();

    public static string CategoryPlaceRoute => Manager.Text();

    public static string CategoryPlaceWorkplace => Manager.Text();

    public static string CategoryPlaceHidden => Manager.Text();

    public static string CategoryPlaceVirtual => Manager.Text();

    public static string CategoryPlaceOther => Manager.Text();

    public static string CategoryPlotBeginning => Manager.Text();

    public static string CategoryPlotRising => Manager.Text();

    public static string CategoryPlotClimax => Manager.Text();

    public static string CategoryPlotEnding => Manager.Text();

    public static string CategoryOutlineWhole => Manager.Text();

    public static string CategoryVolumeBook => Manager.Text();

    public static string CategoryUnassigned => Manager.Text();

    public static string MenuNewWork => Manager.Text();

    public static string MenuNewChild => Manager.Text();

    public static string MenuRename => Manager.Text();

    public static string MenuRecategorize => Manager.Text();

    public static string MenuMoveUp => Manager.Text();

    public static string MenuMoveDown => Manager.Text();

    public static string MenuDelete => Manager.Text();

    public static string MenuExport => Manager.Text();

    public static string ExportFolder => Manager.Text();

    public static string ExportManuscript => Manager.Text();

    public static string ExportDesign => Manager.Text();

    public static string ExportSeparator => Manager.Text();

    public static string ExportJoin => Manager.Text();

    public static string MenuPickEntry => Manager.Text();

    public static string MenuReading => Manager.Text();

    public static string MenuEditing => Manager.Text();

    public static string MenuAddRow => Manager.Text();

    public static string MenuRemoveRow => Manager.Text();

    public static string MenuToggleRow => Manager.Text();

    public static string MenuUnlink => Manager.Text();

    public static string NoneReference => Manager.Text();

    public static string NoneRowSummary => Manager.Text();

    public static string AccessSheet => Manager.Text();

    public static string AccessProse => Manager.Text();

    public static string StatusProseNoChapter => Manager.Text();

    public static string StatusProseRefreshFailed => Manager.Text();

    public static string StatusProseStale => Manager.Text();

    public static string AccessCandidates => Manager.Text();

    public static string StatusEntryEmpty => Manager.Text();

    public static string StatusEntryLost => Manager.Text();

    public static string StatusEntryRefreshFailed => Manager.Text();

    public static string StatusEntryRevisionsFailed => Manager.Text();

    public static string StatusEntrySaved => Manager.Text();

    public static string StatusEntryUnsaved => Manager.Text();

    public static string StatusEmpty => Manager.Text();

    public static string StatusNoWork => Manager.Text();

    public static string DefaultWorkName(int number)
    {
        return Manager.Format(nameof(DefaultWorkName), number);
    }

    public static string LabelVolume(int number, string title) => Manager.Format(nameof(LabelVolume), number, title);

    public static string DefaultVolumeName(int number)
    {
        return Manager.Format(nameof(DefaultVolumeName), number);
    }

    public static string DefaultChapterName(int number)
    {
        return Manager.Format(nameof(DefaultChapterName), number);
    }

    public static string LabelChapter(int number, string title)
    {
        return Manager.Format(nameof(LabelChapter), number, title);
    }

    public static string DefaultEntryName(string domain, int number)
    {
        return Manager.Format(nameof(DefaultEntryName), domain, number);
    }

    public static string DirectiveMain => Manager.Text();

    public static string DirectiveStep => Manager.Text();

    public static string DirectivePlan => Manager.Text();

    public static string DirectiveList => Manager.Text();

    public static string DirectiveRead => Manager.Text();

    public static string DirectiveSearch => Manager.Text();

    public static string DirectiveBrief => Manager.Text();

    public static string DirectiveSubmit => Manager.Text();

    public static string DirectiveSubmitAck => Manager.Text();

    public static string DirectiveCompose => Manager.Text();

    public static string DirectiveResume => Manager.Text();

    public static string DirectiveExpired => Manager.Text();

    public static string DirectiveMissing(string domain, string fields)
    {
        return Manager.Format(nameof(DirectiveMissing), domain, fields);
    }

    public static string DirectiveSerial(string domain, string order)
    {
        return Manager.Format(nameof(DirectiveSerial), domain, order);
    }

    public static string DirectiveRepeated(string domain)
    {
        return Manager.Format(nameof(DirectiveRepeated), domain);
    }

    public static string DirectiveUnfinished(string domain)
    {
        return Manager.Format(nameof(DirectiveUnfinished), domain);
    }

    public static string DirectiveUnfinishedDetail(string domain, string issues)
    {
        return Manager.Format(nameof(DirectiveUnfinishedDetail), domain, issues);
    }

    public static string DirectiveFaulted(string domain, string reason)
    {
        return Manager.Format(nameof(DirectiveFaulted), domain, reason);
    }

    public static string DirectiveRefaulted(string domain, string reason)
    {
        return Manager.Format(nameof(DirectiveRefaulted), domain, reason);
    }

    public static string DirectiveInterrupted(string tool)
    {
        return Manager.Format(nameof(DirectiveInterrupted), tool);
    }

    public static string NoticeDomainWaiting(int seconds, int limit)
    {
        return Manager.Format(nameof(NoticeDomainWaiting), seconds, limit);
    }

    public static string StatusModelWaiting(int seconds, int limit)
    {
        return Manager.Format(nameof(StatusModelWaiting), seconds, limit);
    }

    public static string NoticeDomainStalled(int seconds)
    {
        return Manager.Format(nameof(NoticeDomainStalled), seconds);
    }

    public static string ToolListName => Manager.Text();

    public static string ToolReadName => Manager.Text();

    public static string ToolSearchName => Manager.Text();

    public static string ToolBriefName => Manager.Text();

    public static string ToolSubmitName => Manager.Text();

    public static string ToolComposeName => Manager.Text();

    public static string ToolLocateName => Manager.Text();

    public static string ToolFetchName => Manager.Text();

    public static string ToolDeleteName => Manager.Text();

    public static string ToolWebSearchName => Manager.Text();

    public static string ToolWebFetchName => Manager.Text();

    public static string SummaryToolQuery(string domain, string query)
    {
        return Manager.Format(nameof(SummaryToolQuery), domain, query);
    }

    public static string ToolLocateDescription => Manager.Text();

    public static string ToolScaleDescription => Manager.Text();

    public static string ToolScaleGenreArgument => Manager.Text();

    public static string ToolScaleChaptersArgument => Manager.Text();

    public static string PreviewPlanScale => Manager.Text();

    public static string ToolFetchDescription => Manager.Text();

    public static string ToolSourceUrlArgument => Manager.Text();

    public static string ToolDeleteDescription => Manager.Text();

    public static string ToolDeleteDomainArgument => Manager.Text();

    public static string ToolDeleteEntryArgument => Manager.Text();

    public static string StatusDeleteBadArguments => Manager.Text();

    public static string StatusDeleteBadDomain => Manager.Text();

    public static string PreviewDeleteEntry(string domain, string entryId)
    {
        return Manager.Format(nameof(PreviewDeleteEntry), domain, entryId);
    }

    public static string StatusDeleteMissing(string domain, string entryId)
    {
        return Manager.Format(nameof(StatusDeleteMissing), domain, entryId);
    }

    public static string StatusDeleteFailed(string domain, string title)
    {
        return Manager.Format(nameof(StatusDeleteFailed), domain, title);
    }

    public static string SummaryDeleteEntry(string domain, string title)
    {
        return Manager.Format(nameof(SummaryDeleteEntry), domain, title);
    }

    public static string SummaryDeleteScope(string domain, string title, int total, int words)
    {
        return Manager.Format(nameof(SummaryDeleteScope), domain, title, total, words);
    }

    public static string SummaryDeleteReferrers(int count, int patched, string referrers)
    {
        return Manager.Format(nameof(SummaryDeleteReferrers), count, patched, referrers);
    }

    public static string SummaryDeleteReferrer(string domain, string title, string fields)
    {
        return Manager.Format(nameof(SummaryDeleteReferrer), domain, title, fields);
    }

    public static string PreviewLocateBook(string query)
    {
        return Manager.Format(nameof(PreviewLocateBook), query);
    }

    public static string PreviewFetchSource(string query)
    {
        return Manager.Format(nameof(PreviewFetchSource), query);
    }

    public static string StatusSourceBadUrl => Manager.Text();

    public static string StatusSourceLocateFailed => Manager.Text();

    public static string StatusSourceFetchFailed => Manager.Text();

    public static string SummarySourceLocated(string title, string author, long words, int chapters)
    {
        return Manager.Format(nameof(SummarySourceLocated), title, author, words, chapters);
    }

    public static string StatusSourceFetched(string title, int chapters)
    {
        return Manager.Format(nameof(StatusSourceFetched), title, chapters);
    }

    public static string StatusSourcePartial(string title, int chapters)
    {
        return Manager.Format(nameof(StatusSourcePartial), title, chapters);
    }

    public static string StatusSourceReused(string title, int chapters)
    {
        return Manager.Format(nameof(StatusSourceReused), title, chapters);
    }

    public static string StatusIssueNotice => Manager.Text();

    public static string StatusIssueWarning => Manager.Text();

    public static string StatusIssueError => Manager.Text();

    public static string StatusSessionLostTitle => Manager.Text();

    public static string StatusRunStalledTitle => Manager.Text();

    public static string StatusRunStalledBody => Manager.Text();

    public static string StatusRunLoopedTitle => Manager.Text();

    public static string StatusRunLoopedBody => Manager.Text();

    public static string StatusTurnFailedTitle => Manager.Text();

    public static string StatusTurnFailedBody => Manager.Text();

    public static string StatusDomainEmptyTitle => Manager.Text();

    public static string StatusDomainEmptyBody => Manager.Text();

    public static string StatusRunCancelledTitle => Manager.Text();

    public static string StatusRunCancelledBody => Manager.Text();

    public static string StatusTranscriptAhead => Manager.Text();

    public static string StatusDraftSaveFailed => Manager.Text();

    public static string StatusRebuiltTitle => Manager.Text();

    public static string StatusRebuiltBody(string messages)
    {
        return Manager.Format(nameof(StatusRebuiltBody), messages);
    }

    public static string StatusRebuildTrimmedTitle => Manager.Text();

    public static string StatusRebuildTrimmedBody(int turns)
    {
        return Manager.Format(nameof(StatusRebuildTrimmedBody), turns);
    }

    public static string StatusMendedTitle => Manager.Text();

    public static string StatusMendedBody(string count)
    {
        return Manager.Format(nameof(StatusMendedBody), count);
    }

    public static string StatusRebuildFailedTitle => Manager.Text();

    public static string StatusRebuildFailedBody => Manager.Text();

    public static string MessageRebuildFailed => Manager.Text();

    public static string MenuRebuildAnyway => Manager.Text();

    public static string NoticeTranscriptAhead => Manager.Text();

    public static string NoticeTranscriptBehind => Manager.Text();

    public static string NoticeTranscriptDrift => Manager.Text();

    public static string NoticeTranscriptCarries => Manager.Text();

    public static string StatusBatchIssuesTitle => Manager.Text();

    public static string StatusBatchIssuesMessage(int chapters, int issues)
    {
        return Manager.Format(nameof(StatusBatchIssuesMessage), chapters, issues);
    }

    public static string MenuNewConversation => Manager.Text();

    public static string MenuDeleteConversation => Manager.Text();

    public static string MenuConversationGroup => Manager.Text();

    public static string MenuWorkGroup => Manager.Text();

    public static string MenuClearAll => Manager.Text();

    public static string MessageClearAll(string title)
    {
        return Manager.Format(nameof(MessageClearAll), title);
    }

    public static string MenuSwitchWork => Manager.Text();

    public static string StatusSwitchBlockedTitle => Manager.Text();

    public static string MessageSwitchBlocked => Manager.Text();

    public static string StatusWorkBusyTitle => Manager.Text();

    public static string MessageWorkBusy(string title)
    {
        return Manager.Format(nameof(MessageWorkBusy), title);
    }

    public static string StatusWorkOrphanedTitle => Manager.Text();

    public static string MessageWorkOrphaned(string workId)
    {
        return Manager.Format(nameof(MessageWorkOrphaned), workId);
    }

    public static string OrphanedWorkName(string workId)
    {
        return Manager.Format(nameof(OrphanedWorkName), workId);
    }

    public static string StatusWorkCreateFailed => Manager.Text();

    public static string StatusRestoreBusy => Manager.Text();

    public static string MenuStopHere => Manager.Text();

    public static string MenuResumeHere => Manager.Text();

    public static string ActionPolishChapter => Manager.Text();

    public static string ActionPolishEveryChapter => Manager.Text();

    public static string MenuPolishEveryChapter => Manager.Text();

    public static string MessagePolishEveryChapter(int chapters)
    {
        return Manager.Format(nameof(MessagePolishEveryChapter), chapters);
    }

    public static string PreviewProse => Manager.Text();

    public static string PreviewTarget(string target)
    {
        return Manager.Format(nameof(PreviewTarget), target);
    }

    public static string PreviewRequest(string request)
    {
        return Manager.Format(nameof(PreviewRequest), request);
    }

    public static string MenuRenameConversation => Manager.Text();

    public static string MenuDeleteWork => Manager.Text();

    public static string MessageDeleteConversation(string title)
    {
        return Manager.Format(nameof(MessageDeleteConversation), title);
    }

    public static string NoticeDomainReadOnly => Manager.Text();

    public static string NoticeNoChatModel => Manager.Text();

    public static string NoticeNoDomainModel => Manager.Text();

    public static string NoticeModelGone => Manager.Text();

    public static string StatusNoConversation => Manager.Text();

    public static string MessageSwitchWork(string title)
    {
        return Manager.Format(nameof(MessageSwitchWork), title);
    }

    public static string MessageDeleteWorkConversation(
        string title,
        int volumes,
        int chapters,
        int entries,
        int words)
    {
        return Manager.Format(
            nameof(MessageDeleteWorkConversation),
            title,
            volumes,
            chapters,
            entries,
            words);
    }

    public static string MessageDeleteWork(string title, int volumes, int chapters, int entries, int words)
    {
        return Manager.Format(nameof(MessageDeleteWork), title, volumes, chapters, entries, words);
    }

    public static string MessageDeleteEntry(string title, int total, int words)
    {
        return Manager.Format(nameof(MessageDeleteEntry), title, total, words);
    }

    public static string MessageDeleteLedger(string title, int records)
    {
        return Manager.Format(nameof(MessageDeleteLedger), title, records);
    }

    public static string MessageDeleteReferrers(int count)
    {
        return Manager.Format(nameof(MessageDeleteReferrers), count);
    }

    public static string StatusExported(int chapters, int entries)
    {
        return Manager.Format(nameof(StatusExported), chapters, entries);
    }

    public static string StatusRecategorized(string title, string category)
    {
        return Manager.Format(nameof(StatusRecategorized), title, category);
    }

    public static string DefaultConversationName(int number)
    {
        return Manager.Format(nameof(DefaultConversationName), number);
    }

    public static string SummaryWords(int words)
    {
        return Manager.Format(nameof(SummaryWords), words);
    }

    public static string SummaryStatusCount(int count)
    {
        return Manager.Format(nameof(SummaryStatusCount), count);
    }

    public static string NoticeActiveWork(string title)
    {
        return Manager.Format(nameof(NoticeActiveWork), title);
    }

    public static string SummaryFailureDetail(string detail)
    {
        return Manager.Format(nameof(SummaryFailureDetail), detail);
    }

    public static string SummaryDomainResult(string domain, int count, string usage)
    {
        return Manager.Format(nameof(SummaryDomainResult), domain, count, usage);
    }

    public static string SummaryDomainThinking(string domain)
    {
        return Manager.Format(nameof(SummaryDomainThinking), domain);
    }

    public static string SummaryProgress(int completed, int total)
    {
        return Manager.Format(nameof(SummaryProgress), completed, total);
    }

    public static string SummaryProgressStep(int completed, int total, string title)
    {
        return Manager.Format(nameof(SummaryProgressStep), completed, total, title);
    }

    public static string SummaryAttachments(string names)
    {
        return Manager.Format(nameof(SummaryAttachments), names);
    }

    public static string NoticeAttachmentLimitTitle => Manager.Text();

    public static string NoticeAttachmentCountLimit(int limit)
    {
        return Manager.Format(nameof(NoticeAttachmentCountLimit), limit);
    }

    public static string NoticeAttachmentCharacterLimit(int limit)
    {
        return Manager.Format(nameof(NoticeAttachmentCharacterLimit), limit);
    }

    public static string AccessReference => Manager.Text();

    public static string AccessAttach => Manager.Text();

    public static string StatusReferenceEmpty => Manager.Text();
}
