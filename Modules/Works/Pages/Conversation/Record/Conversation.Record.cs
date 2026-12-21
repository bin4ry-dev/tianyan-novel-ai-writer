using System;
using System.Collections.Generic;

namespace TY.Modules.Works;

public static class ConversationNoteKinds
{
    public const string User = "User";

    public const string Assistant = "Assistant";

    public const string Activity = "Activity";

    public const string Domain = "Domain";

    public const string Approval = "Approval";

    public const string Progress = "Progress";

    public const string Issue = "Issue";

    public const string Notice = "Notice";
}

public static class ConversationNoticeKeys
{
    public const string Diagnostic = "Diagnostic";

    public const string Stalled = "Stalled";

    public const string Looped = "Looped";

    public const string DomainEmpty = "DomainEmpty";

    public const string Cancelled = "Cancelled";

    public const string Failed = "Failed";

    public const string SessionLost = "SessionLost";

    public const string Rebuilt = "Rebuilt";

    public const string Mended = "Mended";

    public const string RebuildTrimmed = "RebuildTrimmed";

    public const string RebuildFailed = "RebuildFailed";
}

public static class ConversationStepKinds
{
    public const string Note = "Note";

    public const string Tool = "Tool";

    public const string Search = "Search";
}

public static class ConversationAnswers
{
    public const string Pending = "";

    public const string Approved = "Approved";

    public const string Rejected = "Rejected";
}

public sealed class ConversationNoteStep
{
    public string Kind { get; set; } = ConversationStepKinds.Note;

    public string Name { get; set; } = string.Empty;

    public List<string> Keywords { get; set; } = [];

    public string Arguments { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public string Body { get; set; } = string.Empty;

    public int Seconds { get; set; }

    public bool Plain { get; set; }
}

public sealed class ConversationNoteEntry
{
    public string DomainKey { get; set; } = string.Empty;

    public string EntryId { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
}

public sealed class ConversationNoteLine
{
    public string DomainKey { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Reason { get; set; } = string.Empty;
}

public sealed class ConversationNoteAttachment
{
    public string Name { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

public sealed class ConversationNote
{
    public string Kind { get; set; } = string.Empty;

    public string Id { get; set; } = string.Empty;

    public DateTimeOffset At { get; set; }

    public string Body { get; set; } = string.Empty;

    public bool ShowsName { get; set; } = true;

    public List<string> Mentions { get; set; } = [];

    public List<ConversationNoteEntry> References { get; set; } = [];

    public List<ConversationNoteAttachment> Attachments { get; set; } = [];

    public List<ConversationNoteStep> Steps { get; set; } = [];

    public bool Thought { get; set; }

    public string Withheld { get; set; } = string.Empty;

    public int Waited { get; set; }

    public List<ConversationNoteEntry> Entries { get; set; } = [];

    public string DomainKey { get; set; } = string.Empty;

    public long Tokens { get; set; }

    public string RuleKey { get; set; } = string.Empty;

    public string Severity { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public List<string> Arguments { get; set; } = [];

    public string NoticeKey { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    public int Completed { get; set; }

    public int Total { get; set; }

    public string Label { get; set; } = string.Empty;

    public string Unit { get; set; } = string.Empty;

    public bool Resumable { get; set; }

    public string TargetKey { get; set; } = string.Empty;

    public List<string> EntryIds { get; set; } = [];

    public List<ConversationNoteLine> Lines { get; set; } = [];

    public string CallId { get; set; } = string.Empty;

    public string Header { get; set; } = string.Empty;

    public string Answer { get; set; } = ConversationAnswers.Pending;
}

public enum ConversationFormat
{
    Legacy,
    Current,
    Ahead
}

public sealed class ConversationRecord
{
    public const int TurnLimit = 200;

    public const int FormatVersion = 3;

    public int Version { get; set; }

    public List<ConversationNote> Notes { get; set; } = [];

    public string Draft { get; set; } = string.Empty;

    public List<ConversationDraftReference> DraftReferences { get; set; } = [];

    public long InputTokens { get; set; }

    public int InputBudget { get; set; }

    public ConversationFormat Format()
    {
        if (Version > FormatVersion)
        {
            return ConversationFormat.Ahead;
        }

        return Version == FormatVersion ? ConversationFormat.Current : ConversationFormat.Legacy;
    }

    public bool Forget(string messageId, bool includeReply)
    {
        if (messageId.Length == 0)
        {
            return false;
        }

        int found = Notes.FindIndex(note =>
            string.Equals(note.Id, messageId, StringComparison.Ordinal)
            && (note.Kind == ConversationNoteKinds.User || note.Kind == ConversationNoteKinds.Assistant));

        if (found < 0)
        {
            return false;
        }

        int last = found;

        if (includeReply)
        {
            while (last + 1 < Notes.Count && Notes[last + 1].Kind != ConversationNoteKinds.User)
            {
                last++;
            }
        }

        Notes.RemoveRange(found, last - found + 1);

        return true;
    }

    public void TrimToLimit()
    {
        int turns = 0;
        int oldestKept = -1;

        for (int index = Notes.Count - 1; index >= 0; index--)
        {
            if (Notes[index].Kind != ConversationNoteKinds.User)
            {
                continue;
            }

            turns++;

            if (turns == TurnLimit)
            {
                oldestKept = index;

                continue;
            }

            if (turns > TurnLimit)
            {
                if (oldestKept > 0)
                {
                    Notes.RemoveRange(0, oldestKept);
                }

                return;
            }
        }
    }
}
