using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkRewrite
{
    private readonly WorkSchemas _schemas;

    public WorkRewrite(WorkSchemas schemas)
    {
        _schemas = schemas;
    }

    public static bool Prose(AgentReview review)
    {
        return Blocking(review).Any(issue => WorkLedgerRules.Rewrites(issue.RuleKey));
    }

    public static JsonElement Keep(JsonElement generated, string prose)
    {
        if (generated.ValueKind != JsonValueKind.Object)
        {
            return generated;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(WorkChanges.TextField, prose);

            foreach (JsonProperty property in generated.EnumerateObject())
            {
                if (property.NameEquals(WorkChanges.TextField))
                {
                    continue;
                }

                writer.WritePropertyName(property.Name);

                property.Value.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    public string Repolish(AgentReview review)
    {
        if (review.Passed)
        {
            return string.Empty;
        }

        IReadOnlyList<AgentIssue> blocking = Blocking(review);

        if (blocking.Count == 0)
        {
            return string.Empty;
        }

        WorkSchemaRewrite words = _schemas.Rewrite;
        StringBuilder body = new();

        body.AppendLine(words.PolishPreamble ?? string.Empty);
        body.AppendLine(words.Issues ?? string.Empty);

        foreach (AgentIssue issue in blocking.Take(WorkLedgerThresholds.RewriteIssues))
        {
            body.Append("- ");
            body.Append(issue.RuleKey);

            if (issue.Arguments.Count > 0)
            {
                body.Append('（');
                body.Append(string.Join("、", issue.Arguments));
                body.Append('）');
            }

            body.AppendLine();
        }

        body.AppendLine(words.PolishContract ?? string.Empty);

        return body.ToString();
    }

    public string Ask(AgentReview review, bool kept)
    {
        if (review.Passed)
        {
            return string.Empty;
        }

        IReadOnlyList<AgentIssue> blocking = Blocking(review);

        if (blocking.Count == 0)
        {
            return string.Empty;
        }

        WorkSchemaRewrite words = _schemas.Rewrite;
        StringBuilder body = new();

        body.AppendLine(words.Preamble ?? string.Empty);
        body.AppendLine(words.Issues ?? string.Empty);

        foreach (AgentIssue issue in blocking.Take(WorkLedgerThresholds.RewriteIssues))
        {
            body.Append("- ");
            body.Append(issue.RuleKey);

            if (issue.Arguments.Count > 0)
            {
                body.Append('（');
                body.Append(string.Join("、", issue.Arguments));
                body.Append('）');
            }

            body.AppendLine();
        }

        if (Prose(review))
        {
            body.AppendLine(words.Baseline ?? string.Empty);
            body.AppendLine(words.Contract ?? string.Empty);

            return body.ToString();
        }

        body.AppendLine((kept ? words.ChangesOnly : words.Whole) ?? string.Empty);
        body.AppendLine(words.Baseline ?? string.Empty);
        body.AppendLine(words.Contract ?? string.Empty);

        return body.ToString();
    }

    public string Refill(AgentReview review)
    {
        if (review.Passed)
        {
            return string.Empty;
        }

        if (review.Issues.Any(issue => issue.RuleKey == WorkLedgerRules.OutputShapeBroken))
        {
            return _schemas.Rewrite.Reshape ?? string.Empty;
        }

        string fields = string.Join(
            "、",
            review.Issues
                .Where(issue => issue.RuleKey == WorkLedgerRules.FieldsMissing)
                .SelectMany(issue => issue.Arguments));

        List<string> asked = [];

        if (fields.Length > 0)
        {
            asked.Add(string.Concat(_schemas.Rewrite.Refill ?? string.Empty, fields));
        }

        if (Reslot(review) is { Length: > 0 } reslot)
        {
            asked.Add(reslot);
        }

        return string.Join(Environment.NewLine, asked);
    }

    private string Reslot(AgentReview review)
    {
        AgentIssue? repeated = review.Issues.FirstOrDefault(issue => issue.RuleKey == WorkLedgerRules.SlotRepeated);

        if (repeated is null || _schemas.Rewrite.Reslot is not { Length: > 0 } template)
        {
            return string.Empty;
        }

        return WorkGate.Say(
            template,
            repeated.Arguments.Count > 0 ? repeated.Arguments[0] : string.Empty,
            repeated.Arguments.Count > 1 ? repeated.Arguments[1] : string.Empty);
    }

    private static IReadOnlyList<AgentIssue> Blocking(AgentReview review)
    {
        return
        [
            .. review.Issues.Where(issue =>
                issue.Severity == AgentIssueSeverity.Error && issue.State == AgentIssueState.Open)
        ];
    }
}
