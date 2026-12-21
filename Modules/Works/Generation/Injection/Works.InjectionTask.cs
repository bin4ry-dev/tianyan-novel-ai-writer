using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkInjectionTask
{
    private readonly WorkSchemas _schemas;

    private readonly WorkSource _source;

    private readonly WorkManuscript _manuscript;

    private readonly WorkReview _review;

    private readonly IPromptCatalog _prompts;

    private readonly ILogger<WorkInjectionTask> _logger;

    public WorkInjectionTask(
        WorkSchemas schemas,
        WorkSource source,
        WorkManuscript manuscript,
        WorkReview review,
        IPromptCatalog prompts,
        ILogger<WorkInjectionTask> logger)
    {
        _schemas = schemas;
        _source = source;
        _manuscript = manuscript;
        _review = review;
        _prompts = prompts;
        _logger = logger;
    }

    public AgentPreparation Polishing(AgentDomainCall call)
    {
        if (WorkInjection.Chapter(call) is not { } chapterId)
        {
            _logger.LogWarning("润色要一个合法的章节标识才动得了：{ScopeId}", call.ScopeId);

            return Stopped(call, WorkGate.Say(_schemas.Notices.PolishScopeMissing));
        }

        string prose = _manuscript.Read(call.WorkId, chapterId).Trim();

        if (prose.Length == 0)
        {
            _logger.LogWarning("章节 {ChapterId} 还没有正文，这一次不调润色", chapterId);

            return Stopped(call, WorkGate.Say(_schemas.Notices.ProseMissing, chapterId));
        }

        IReadOnlyList<string> guarded = _review.Guarded(call.WorkId, prose);

        call = call with
        {
            ScopeId = chapterId,
            Arguments = WorkPlaceholders.Polish(call.Arguments, chapterId, prose, guarded)
        };

        WorkSchemaInjection labels = _schemas.Labels;
        StringBuilder body = new();

        body.Append(labels.PolishTask ?? string.Empty);
        body.Append('：');
        body.AppendLine(chapterId);

        body.Append(Gated(labels.PolishWords, _schemas.Gates));
        body.Append('：');
        body.AppendLine(WorkAllocation.Count(WorkManuscript.Words(prose)));

        if (_prompts.TargetWords(WorkDomains.ManuscriptKey) is > 0 and int target)
        {
            body.Append(Gated(labels.PolishTarget, _schemas.Gates));
            body.Append('：');
            body.AppendLine(WorkAllocation.Count(target));
        }

        if (guarded.Count > 0)
        {
            body.Append(labels.PolishKeep ?? string.Empty);
            body.Append('：');
            body.AppendLine(string.Join("、", guarded));
        }

        body.AppendLine(labels.PolishSource ?? string.Empty);
        body.AppendLine("<source>");
        body.AppendLine(prose);
        body.AppendLine("</source>");

        return new AgentPreparation(call)
        {
            Injection = new AgentInjection(string.Empty, string.Empty, string.Empty, body.ToString())
        };
    }

    private static AgentPreparation Stopped(AgentDomainCall call, string notice)
    {
        return new AgentPreparation(call with
        {
            Arguments = WorkInjectionJson.Merge(
                call.Arguments,
                new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [WorkArguments.Notice] = WorkPlaceholders.Word(notice)
                })
        });
    }

    public static string Gated(string? template)
    {
        return Gated(template, WorkWordGates.Default);
    }

    public static string Gated(string? template, WorkWordGates gates)
    {
        return template is { Length: > 0 }
            ? string.Format(
                template,
                gates.PolishFloor,
                gates.PolishCeiling,
                gates.ProseFloor,
                gates.ProseCeiling)
            : string.Empty;
    }

    public AgentPreparation Analysing(AgentDomainCall call)
    {
        IReadOnlyList<WorkSourceChapter> chapters = _source.Chapters(call.WorkId);
        IReadOnlyList<GenerationAttachment> attachments =
        [
            .. call.Attachments.Where(attachment => !string.IsNullOrWhiteSpace(attachment.Text))
        ];

        if (chapters.Count == 0 && attachments.Count == 0)
        {
            return new AgentPreparation(call);
        }

        StringBuilder body = new();

        if (_schemas.Labels.AnalysisSource is { Length: > 0 } header)
        {
            body.AppendLine(header);
        }

        int total = attachments.Count + chapters.Count;
        int taken = 0;
        int index = 1;
        int contentLimit = Math.Max(0, WorkInjection.AnalysisBudget - 256);

        foreach (GenerationAttachment attachment in attachments)
        {
            string title = _schemas.Labels.AnalysisAttachment is { Length: > 0 } label
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture, label, attachment.Name)
                : attachment.Name;

            if (!AppendDocument(
                    body,
                    contentLimit,
                    index,
                    title,
                    attachment.Text,
                    attachment.Text.Length))
            {
                break;
            }

            taken++;
            index++;
        }

        if (taken == attachments.Count)
        {
            foreach (WorkSourceChapter chapter in chapters)
            {
                if (!AppendDocument(
                        body,
                        contentLimit,
                        index,
                        chapter.Title,
                        chapter.Body,
                        WorkInjection.AnalysisPerChapter))
                {
                    break;
                }

                taken++;
                index++;
            }
        }

        if (taken < total && _schemas.Labels.AnalysisSourceTruncated is { Length: > 0 } note)
        {
            body.AppendLine();
            body.AppendLine(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                note,
                total - taken,
                taken));
        }

        return new AgentPreparation(call)
        {
            Injection = new AgentInjection(string.Empty, string.Empty, string.Empty, body.ToString())
        };
    }

    private static bool AppendDocument(
        StringBuilder body,
        int contentLimit,
        int index,
        string title,
        string source,
        int sourceLimit)
    {
        string separator = body.Length > 0 ? Environment.NewLine : string.Empty;
        string opening = string.Concat(
            "<document index=\"",
            index,
            "\" title=\"",
            title.Replace('"', '\''),
            "\">",
            Environment.NewLine);
        string ending = string.Concat(Environment.NewLine, "</document>", Environment.NewLine);
        int available = contentLimit - body.Length - separator.Length - opening.Length - ending.Length;

        if (available < 0)
        {
            return false;
        }

        int expected = Math.Min(source.Length, sourceLimit);
        int maximum = Math.Min(expected, available);
        string clipped = Clip(source, maximum);

        body.Append(separator);
        body.Append(opening);
        body.AppendLine(clipped);
        body.AppendLine("</document>");

        return maximum >= expected;
    }

    private static string Clip(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        for (int index = max - 1; index >= 0; index--)
        {
            if (IsEnder(text[index]))
            {
                return text[..(index + 1)];
            }
        }

        return text[..max];
    }

    private static bool IsEnder(char value)
    {
        return value is '。' or '！' or '？' or '…' or '!' or '?' or '\n';
    }
}
