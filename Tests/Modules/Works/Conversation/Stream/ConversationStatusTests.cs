using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Tokens;
using global::TY.Framework.UI.Chat;
using global::TY.Modules.Works;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Modules.Works.Conversation;

public class ConversationStatusTests
{
    [Fact]
    public void ProblemsInARowShareOneFoldedCardAndAnythingInBetweenStartsANewOne()
    {
        using WorksFixture fixture = new();

        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> messages);

        Ran(live,
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused)),
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.PolishShrunk, "21", "2874")),
            new GenerationUpdate.Domain(
                WorkDomains.PolishKey,
                [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0002", "关掉机器，声音还在")]),
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.PolishMerged, "1", "79")));

        Assert.Equal(
            [(ChatBubbleKind.Issue, 2), (ChatBubbleKind.Domain, 0), (ChatBubbleKind.Issue, 1)],
            Shape(messages));

        ChatBubble merged = messages[0];

        Assert.Equal(WorksText.SummaryStatusCount(2), merged.Header);
        Assert.False(merged.IsExpanded);
        Assert.Equal(
            [
                WorkLedgerRules.Message(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused)),
                WorkLedgerRules.Message(WorkLedgerRules.Issue(WorkLedgerRules.PolishShrunk, "21", "2874"))
            ],
            merged.Notices.Select(notice => notice.Body));

        Assert.Equal(WorksText.StatusIssueError, messages[2].Header);
    }

    [Fact]
    public void AReopenedConversationGroupsItsProblemsExactlyAsTheLiveRunDid()
    {
        using WorksFixture fixture = new();

        ConversationTranscript live = Transcript(fixture, out ObservableCollection<ChatBubble> shown);

        Ran(live,
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused)),
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.PolishShrunk, "21", "2874")),
            new GenerationUpdate.Domain(
                WorkDomains.PolishKey,
                [new AgentEntryRef(WorkDomains.PolishKey, "Chapter-0002", "关掉机器，声音还在")]),
            Raised(WorkLedgerRules.Issue(WorkLedgerRules.PolishMerged, "1", "79")));

        ConversationTranscript reopened = Transcript(fixture, out ObservableCollection<ChatBubble> restored);

        reopened.Restore("Work-0001", live.Capture());

        Assert.Equal(Shape(shown), Shape(restored));
        Assert.Equal(
            shown.Select(bubble => bubble.Header),
            restored.Select(bubble => bubble.Header));
        Assert.Equal(
            shown.Select(bubble => bubble.Body),
            restored.Select(bubble => bubble.Body));
    }

    [Fact]
    public void ANoticeRaisedRightAfterReopeningJoinsTheRestoredCardAndTheNextReopenAgrees()
    {
        using WorksFixture fixture = new();

        ConversationTranscript loaded = Transcript(fixture, out ObservableCollection<ChatBubble> shown);

        loaded.Restore("Work-0001", new ConversationRecord
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                Said("生成一个角色"),
                Noted(ConversationNoticeKeys.DomainEmpty)
            ]
        });

        loaded.Notice(ConversationNoticeKeys.Rebuilt, "2");

        Assert.Equal([(ChatBubbleKind.User, 0), (ChatBubbleKind.Issue, 2)], Shape(shown));
        Assert.Equal(WorksText.SummaryStatusCount(2), shown[1].Header);

        ConversationTranscript again = Transcript(fixture, out ObservableCollection<ChatBubble> restored);

        again.Restore("Work-0001", loaded.Capture());

        Assert.Equal(Shape(shown), Shape(restored));
        Assert.Equal(
            shown.Select(bubble => bubble.Header),
            restored.Select(bubble => bubble.Header));
    }

    [Fact]
    public void ALostSessionKeepsItsOwnCardAndNeverAbsorbsTheNoticesAroundIt()
    {
        using WorksFixture fixture = new();

        ConversationTranscript reopened = Transcript(fixture, out ObservableCollection<ChatBubble> restored);

        reopened.Restore("Work-0001", new ConversationRecord
        {
            Version = ConversationRecord.FormatVersion,
            Notes =
            [
                Noted(ConversationNoticeKeys.Rebuilt, "4"),
                Noted(ConversationNoticeKeys.RebuildTrimmed),
                Noted(ConversationNoticeKeys.SessionLost, WorkDomains.CharacterKey),
                Noted(ConversationNoticeKeys.Failed)
            ]
        });

        Assert.Equal(
            [(ChatBubbleKind.Issue, 2), (ChatBubbleKind.Issue, 1), (ChatBubbleKind.Issue, 1)],
            Shape(restored));

        Assert.Equal(WorksText.StatusSessionLostTitle, restored[1].Header);
        Assert.False(restored[1].Gathers);
        Assert.Equal(WorksText.StatusTurnFailedTitle, restored[2].Header);
    }

    private static ConversationTranscript Transcript(
        WorksFixture fixture,
        out ObservableCollection<ChatBubble> messages)
    {
        messages = [];

        FixedClock clock = new();

        return new ConversationTranscript(
            messages,
            new UsageMeter(new TokenCounter(), clock),
            new ConversationCards(fixture.Navigator),
            clock,
            NullLogger.Instance,
            _ => { },
            (_, _, _, _) => Task.CompletedTask,
            _ => true);
    }

    private static void Ran(ConversationTranscript transcript, params GenerationUpdate[] updates)
    {
        transcript.Await();
        transcript.Begin(new GenerationTurn.Message(string.Empty));

        foreach (GenerationUpdate update in updates)
        {
            transcript.Absorb("Work-0001", update);
        }

        transcript.Settle();
        transcript.FinishStreaming();
    }

    private static GenerationUpdate.Issue Raised(AgentIssue issue)
    {
        return new GenerationUpdate.Issue(WorkDomains.PolishKey, issue);
    }

    private static ConversationNote Said(string body)
    {
        return new ConversationNote
        {
            Kind = ConversationNoteKinds.User,
            Id = "u1",
            Body = body
        };
    }

    private static ConversationNote Noted(string noticeKey, string detail = "")
    {
        return new ConversationNote
        {
            Kind = ConversationNoteKinds.Notice,
            NoticeKey = noticeKey,
            Detail = detail
        };
    }

    private static List<(ChatBubbleKind Kind, int Notices)> Shape(IEnumerable<ChatBubble> messages)
    {
        return [.. messages.Select(bubble => (bubble.Kind, bubble.Notices.Count))];
    }
}
