using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed record WorkPolishResult(string Prose, IReadOnlyList<AgentIssue> Issues)
{
    public bool Landed => Prose.Length > 0;
}

public sealed class WorkPolish
{
    private const string StateField = "state";

    private const string MeaningField = "meaning";

    private const string AtField = "at";

    private const string WordsField = "words";

    private const string BeforeField = "before";

    private const string AfterField = "after";

    private const string ReasonsField = "reasons";

    private readonly WorkReview _review;

    public WorkPolish(WorkReview review)
    {
        _review = review;
    }

    public static string Strip(JsonElement generated)
    {
        string body = generated.ValueKind switch
        {
            JsonValueKind.String => generated.GetString() ?? string.Empty,
            JsonValueKind.Object => generated.TryGetProperty(WorkChanges.TextField, out JsonElement prose)
                && prose.ValueKind == JsonValueKind.String
                    ? prose.GetString() ?? string.Empty
                    : string.Empty,
            _ => string.Empty
        };

        return WorkProseText.Unwrap(body);
    }

    public WorkPolishResult Run(
        string workId,
        string chapterId,
        string original,
        IReadOnlyList<string> keep,
        JsonElement generated)
    {
        string polished = Strip(generated);

        if (original.Length == 0 || polished.Length == 0)
        {
            return new WorkPolishResult(string.Empty, []);
        }

        AgentReview verdict = _review.Polished(workId, chapterId, original, polished, keep);

        return verdict.Passed
            ? new WorkPolishResult(WorkHumanize.Apply(polished), verdict.Issues)
            : new WorkPolishResult(string.Empty, verdict.Issues);
    }

    public static IReadOnlyList<WorkPolishIssue> Marked(IReadOnlyList<AgentIssue> issues)
    {
        return
        [
            .. issues
                .Where(issue => issue.Severity == AgentIssueSeverity.Error)
                .Select(issue => new WorkPolishIssue
                {
                    RuleKey = issue.RuleKey,
                    Arguments = [.. issue.Arguments]
                })
        ];
    }

    public static JsonElement Report(WorkIndexEntry chapter, WorkSchemaNotices notices)
    {
        WorkPolishMark? mark = chapter.Polish;
        WorkPolishState state = mark?.State ?? WorkPolishState.None;

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, JsonText.Options))
        {
            writer.WriteStartObject();
            writer.WriteString(StateField, state.ToString());
            writer.WriteString(MeaningField, Meaning(state, notices));
            writer.WriteNumber(WordsField, chapter.Words);

            if (mark is not null)
            {
                writer.WriteString(AtField, mark.At);
                writer.WriteNumber(BeforeField, mark.Before);

                if (mark.After > 0)
                {
                    writer.WriteNumber(AfterField, mark.After);
                }

                if (mark.Issues.Count > 0)
                {
                    writer.WriteStartArray(ReasonsField);

                    foreach (WorkPolishIssue issue in mark.Issues)
                    {
                        writer.WriteStringValue(
                            WorkLedgerRules.Message(WorkLedgerRules.Issue(issue.RuleKey, [.. issue.Arguments])));
                    }

                    writer.WriteEndArray();
                }
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static string Meaning(WorkPolishState state, WorkSchemaNotices notices)
    {
        return state switch
        {
            WorkPolishState.Running => notices.PolishRunning,
            WorkPolishState.Rejected => notices.PolishRejected,
            WorkPolishState.Polished => notices.PolishDone,
            _ => notices.PolishNone
        } ?? string.Empty;
    }
}
