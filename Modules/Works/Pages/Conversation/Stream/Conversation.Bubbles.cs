using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Icons;

namespace TY.Modules.Works;

public sealed record ConversationCard(ChatBubble Bubble, ConversationNote Note);

public sealed class ConversationBubbles
{
    private const int EntriesPerGroup = 5;

    private readonly ConversationCards _cards;

    private readonly TimeProvider _clock;

    public ConversationBubbles(ConversationCards cards, TimeProvider clock)
    {
        _cards = cards;
        _clock = clock;
    }

    public bool Actionable { get; set; }

    public ChatBubble Said(
        string body,
        IReadOnlyList<string> mentions,
        string id = "",
        DateTimeOffset? started = null)
    {
        return new ChatBubble(ChatBubbleKind.User, _clock, body: body, started: started)
        {
            Id = id,
            CanCopy = Actionable,
            CanDelete = Actionable,
            Mentions = [.. mentions]
        };
    }

    public ChatBubble Replied(
        string body,
        IReadOnlyList<string> mentions,
        string id,
        bool showsName,
        DateTimeOffset? started,
        string? domainKey = null)
    {
        ChatBubble bubble = new(
            ChatBubbleKind.Assistant,
            _clock,
            body: WorkProseText.Display(body, domainKey),
            started: started)
        {
            Id = id,
            CanCopy = Actionable,
            CanDelete = Actionable,
            ShowsName = showsName,
            Mentions = [.. mentions]
        };

        bubble.Finish();

        return bubble;
    }

    public ChatBubble Domain(
        string workId,
        string domainKey,
        IReadOnlyList<AgentEntryRef> entries,
        long tokens)
    {
        ChatBubble bubble = new(
            ChatBubbleKind.Domain,
            _clock,
            Headline(domainKey, entries.Count, tokens))
        {
            BatchLabel = _cards.BatchLabel(domainKey),
            Batched = _cards.Batch(domainKey)
        };

        bubble.SetEntryGroupSize(EntriesPerGroup);
        bubble.AddEntries(entries.Select(entry => _cards.Card(workId, entry)));
        bubble.IsExpanded = true;

        return bubble;
    }

    public ConversationCard Opened(
        string workId,
        string domainKey,
        IReadOnlyList<AgentEntryRef> entries,
        long tokens)
    {
        return new ConversationCard(
            Domain(workId, domainKey, entries, tokens),
            Noted(domainKey, entries, tokens));
    }

    public ConversationCard? OpenedFor(string workId, string domainKey)
    {
        IReadOnlyList<AgentEntryRef> entries = _cards.Entries(workId, domainKey);

        return entries.Count == 0 ? null : Opened(workId, domainKey, entries, 0);
    }

    public void Widen(
        ConversationCard card,
        string workId,
        IReadOnlyList<AgentEntryRef> entries,
        long tokens)
    {
        List<ChatEntry> cards = new(entries.Count);

        foreach (AgentEntryRef entry in entries)
        {
            cards.Add(_cards.Card(workId, entry));

            card.Note.Entries.Add(new ConversationNoteEntry
            {
                DomainKey = entry.DomainKey,
                EntryId = entry.EntryId,
                Title = entry.Title
            });
        }

        card.Bubble.AddEntries(cards);
        card.Note.Tokens += tokens;

        card.Bubble.Header = Headline(card.Note.DomainKey, card.Bubble.Entries.Count, card.Note.Tokens);
    }

    public static ChatNotice Flagged(AgentIssue issue)
    {
        return new ChatNotice(
            Severity(issue.Severity),
            WorkLedgerRules.Message(issue),
            Toned(issue.Severity));
    }

    public ChatBubble Status(ChatNotice notice, DateTimeOffset? started = null)
    {
        return Posted(_clock, notice, started, true);
    }

    public static ChatBubble? Gathering(IReadOnlyList<ChatBubble> messages)
    {
        for (int index = messages.Count - 1; index >= 0; index--)
        {
            if (messages[index].Kind == ChatBubbleKind.Skeleton)
            {
                continue;
            }

            return messages[index].Gathers ? messages[index] : null;
        }

        return null;
    }

    public static void Widen(ChatBubble bubble, ChatNotice notice)
    {
        bubble.AddNotice(notice);

        bubble.Header = bubble.Notices.Count > 1
            ? WorksText.SummaryStatusCount(bubble.Notices.Count)
            : notice.Header;
    }

    public static ChatBubbleTone Toned(AgentIssueSeverity severity)
    {
        return severity switch
        {
            AgentIssueSeverity.Error => ChatBubbleTone.Danger,
            AgentIssueSeverity.Warning => ChatBubbleTone.Warning,
            _ => ChatBubbleTone.Notice
        };
    }

    public ChatBubble Noticed(string noticeKey, DateTimeOffset? started = null, string detail = "")
    {
        if (noticeKey == ConversationNoticeKeys.SessionLost)
        {
            return Lost(_clock, detail, started);
        }

        return Status(Told(noticeKey, detail), started);
    }

    public static ChatNotice Told(string noticeKey, string detail = "")
    {
        if (noticeKey == ConversationNoticeKeys.SessionLost)
        {
            return Missing(detail);
        }

        (string header, string body) = Sentence(noticeKey, detail);

        return new ChatNotice(header, body, ChatBubbleTone.Danger);
    }

    public static ChatBubble Lost(TimeProvider clock, string sessionKey, DateTimeOffset? started = null)
    {
        return Posted(clock, Missing(sessionKey), started, false);
    }

    private static ChatBubble Posted(TimeProvider clock, ChatNotice notice, DateTimeOffset? started, bool gathers)
    {
        ChatBubble bubble = new(ChatBubbleKind.Issue, clock, notice.Header, started: started)
        {
            Tone = notice.Tone,
            Gathers = gathers
        };

        bubble.AddNotice(notice);

        return bubble;
    }

    private static ChatNotice Missing(string sessionKey)
    {
        return new ChatNotice(
            WorksText.StatusSessionLostTitle,
            WorkLedgerRules.Message(WorkLedgerRules.Issue(WorkLedgerRules.SessionLost, sessionKey)),
            ChatBubbleTone.Danger);
    }

    public ConversationNote NoticeNote(string noticeKey, string detail = "")
    {
        return new ConversationNote
        {
            Kind = ConversationNoteKinds.Notice,
            NoticeKey = noticeKey,
            Detail = detail,
            At = _clock.GetUtcNow()
        };
    }

    private static string Detailed(string body, string detail)
    {
        if (detail.Length == 0)
        {
            return body;
        }

        return string.Concat(body, Environment.NewLine, WorksText.SummaryFailureDetail(detail));
    }

    private ConversationNote Noted(
        string domainKey,
        IReadOnlyList<AgentEntryRef> entries,
        long tokens)
    {
        return new ConversationNote
        {
            Kind = ConversationNoteKinds.Domain,
            At = _clock.GetUtcNow(),
            DomainKey = domainKey,
            Tokens = tokens,
            Entries =
            [
                .. entries.Select(entry => new ConversationNoteEntry
                {
                    DomainKey = entry.DomainKey,
                    EntryId = entry.EntryId,
                    Title = entry.Title
                })
            ]
        };
    }

    private static readonly Dictionary<string, (string Name, string Icon)> Named =
        new(StringComparer.Ordinal)
        {
            [GenerationTools.List] = (WorksText.ToolListName, IconKeys.Grid),
            [GenerationTools.Read] = (WorksText.ToolReadName, IconKeys.Page),
            [GenerationTools.Search] = (WorksText.ToolSearchName, IconKeys.Lens),
            [GenerationTools.Brief] = (WorksText.ToolBriefName, IconKeys.Document),
            [GenerationTools.Submit] = (WorksText.ToolSubmitName, IconKeys.Pen),
            [GenerationTools.Compose] = (WorksText.ToolComposeName, IconKeys.Cards),
            [WorkLocateTool.ToolName] = (WorksText.ToolLocateName, IconKeys.Books),
            [WorkFetchTool.ToolName] = (WorksText.ToolFetchName, IconKeys.Globe),
            [WorkRemoveTool.ToolName] = (WorksText.ToolDeleteName, IconKeys.Trash),
            [WebTools.Search] = (WorksText.ToolWebSearchName, IconKeys.Lens),
            [WebTools.Fetch] = (WorksText.ToolWebFetchName, IconKeys.Globe)
        };

    public static string ToolName(string toolName)
    {
        if (WorkDomains.Find(toolName) is { } domain)
        {
            return domain.Name;
        }

        return Named.TryGetValue(toolName, out (string Name, string Icon) known) ? known.Name : toolName;
    }

    public static string ToolIcon(string toolName)
    {
        if (WorkDomains.Find(toolName) is not null)
        {
            return IconKeys.Pen;
        }

        return Named.TryGetValue(toolName, out (string Name, string Icon) known) ? known.Icon : IconKeys.Cards;
    }

    private static readonly HashSet<string> Readers = new(StringComparer.Ordinal)
    {
        GenerationTools.List,
        GenerationTools.Read,
        GenerationTools.Search,
        GenerationTools.Brief
    };

    public static string ToolAsk(string toolName, string arguments, string preview)
    {
        JsonElement? fields = Parsed(arguments);

        if (Readers.Contains(toolName))
        {
            return fields is { } read ? Reader(toolName, read) : string.Empty;
        }

        string line = ChatStepText.FirstLine(preview);

        if (line.Length == 0 || (fields is { } given && Echoed(line, given)))
        {
            return string.Empty;
        }

        string name = ToolName(toolName);

        return line.Length > name.Length + 1
            && line.StartsWith(name, StringComparison.Ordinal)
            && char.IsPunctuation(line[name.Length])
                ? line[(name.Length + 1)..].Trim()
                : line;
    }

    private static string Reader(string toolName, JsonElement fields)
    {
        string domainKey = JsonValues.Word(fields, WorkArguments.Domain);
        string domain = domainKey.Length == 0 ? string.Empty : WorkDomains.Find(domainKey)?.Name ?? domainKey;

        if (toolName != GenerationTools.Search)
        {
            return domain;
        }

        string query = JsonValues.Word(fields, WorkArguments.Query);

        return domain.Length > 0 && query.Length > 0 ? WorksText.SummaryToolQuery(domain, query) : domain + query;
    }

    private static bool Echoed(string line, JsonElement fields)
    {
        bool any = false;

        foreach (string part in line.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!fields.TryGetProperty(part, out _))
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    private static JsonElement? Parsed(string arguments)
    {
        if (arguments.Length == 0)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(arguments);

            return document.RootElement.ValueKind == JsonValueKind.Object ? document.RootElement.Clone() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static GenerationProgressUnit Unit(string stored)
    {
        return Enum.TryParse(stored, out GenerationProgressUnit unit) ? unit : GenerationProgressUnit.Chapter;
    }

    public static string ProgressHeader(GenerationProgressUnit unit, int completed, int total, string label)
    {
        return unit == GenerationProgressUnit.Step
            ? WorksPlanText.SummaryPlanStep(completed, total, label)
            : WorksText.SummaryProgressStep(completed, total, label);
    }

    public static string ProgressStop(GenerationProgressUnit unit)
    {
        return unit == GenerationProgressUnit.Step ? WorksPlanText.MenuStopStep : WorksText.MenuStopHere;
    }

    public static string ProgressSummary(GenerationProgressUnit unit, int completed, int total)
    {
        return unit == GenerationProgressUnit.Step
            ? WorksPlanText.SummaryPlanProgress(completed, total)
            : WorksText.SummaryProgress(completed, total);
    }

    public static string Headline(string domainKey, int count, long tokens)
    {
        return WorksText.SummaryDomainResult(
            WorkDomains.Find(domainKey)?.Name ?? domainKey,
            count,
            tokens > 0 ? string.Concat(" · ", ChatText.SummaryUsage(UsageMeter.Short(tokens))) : string.Empty);
    }

    private static (string Header, string Body) Sentence(string noticeKey, string detail)
    {
        return noticeKey switch
        {
            ConversationNoticeKeys.Diagnostic =>
                (WorkFeedback.Title, WorkFeedback.Body(GenerationDiagnostics.Unpack(detail))),
            ConversationNoticeKeys.DomainEmpty =>
                (WorksText.StatusDomainEmptyTitle, WorksText.StatusDomainEmptyBody),
            ConversationNoticeKeys.Cancelled =>
                (WorksText.StatusRunCancelledTitle, WorksText.StatusRunCancelledBody),
            ConversationNoticeKeys.Looped =>
                (WorksText.StatusRunLoopedTitle, WorksText.StatusRunLoopedBody),
            ConversationNoticeKeys.Failed =>
                (WorksText.StatusTurnFailedTitle, Detailed(WorksText.StatusTurnFailedBody, detail)),
            ConversationNoticeKeys.Rebuilt =>
                (WorksText.StatusRebuiltTitle, WorksText.StatusRebuiltBody(detail)),
            ConversationNoticeKeys.Mended =>
                (WorksText.StatusMendedTitle, WorksText.StatusMendedBody(detail)),
            ConversationNoticeKeys.RebuildTrimmed =>
                (WorksText.StatusRebuildTrimmedTitle,
                    WorksText.StatusRebuildTrimmedBody(ConversationRecord.TurnLimit)),
            ConversationNoticeKeys.RebuildFailed =>
                (WorksText.StatusRebuildFailedTitle, WorksText.StatusRebuildFailedBody),
            ConversationNoticeKeys.Stalled => (WorksText.StatusRunStalledTitle, WorksText.StatusRunStalledBody),
            _ => (WorkFeedback.Title, WorkFeedback.Body(new(GenerationCause.Unknown)))
        };
    }

    private static string Severity(AgentIssueSeverity severity)
    {
        return severity switch
        {
            AgentIssueSeverity.Error => WorksText.StatusIssueError,
            AgentIssueSeverity.Warning => WorksText.StatusIssueWarning,
            _ => WorksText.StatusIssueNotice
        };
    }

    public static ChatStep Recalled(string body, int seconds)
    {
        return new ChatStep(
            ChatStepKind.Note,
            header: ChatText.Thought,
            body: body,
            iconKey: IconKeys.Think)
        {
            Seconds = seconds,
            Suffix = ChatText.SummarySeconds(seconds)
        };
    }

    public static string Pondered(string domainKey)
    {
        return WorksText.SummaryDomainThinking(ToolName(domainKey));
    }

    public static string Withheld(ConversationThinkingStance stance)
    {
        return stance == ConversationThinkingStance.NoTier
            ? ChatText.NoticeThoughtAbsent
            : ChatText.NoticeThoughtWithheld;
    }

    public static string SearchKey(IReadOnlyList<string> keywords)
    {
        return "search:" + string.Join("\u0001", keywords);
    }

    public static DateTimeOffset? Moment(DateTimeOffset at)
    {
        return at == default ? null : at;
    }
}
