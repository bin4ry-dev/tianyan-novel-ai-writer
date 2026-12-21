using System.Collections.Generic;
using System.Linq;
using System.Text;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public static class ConversationOutbound
{
    public static string Spoken(
        string body,
        IReadOnlyList<GenerationReference> references,
        IReadOnlyList<GenerationAttachment> attachments)
    {
        if (attachments.Count == 0)
        {
            return body;
        }

        StringBuilder builder = new(body);

        if (builder.Length > 0)
        {
            builder.AppendLine();
        }

        builder.Append(WorksText.SummaryAttachments(
            string.Join("、", attachments.Select(attachment => attachment.Name))));

        return builder.ToString();
    }

    public static IReadOnlyList<string> Mentions(IReadOnlyList<GenerationReference> references)
    {
        return [.. references.Select(reference => reference.Title)];
    }

    public static List<ConversationNoteEntry> Cited(IReadOnlyList<GenerationReference> references)
    {
        return
        [
            .. references.Select(reference => new ConversationNoteEntry
            {
                DomainKey = reference.DomainKey,
                EntryId = reference.EntryId,
                Title = reference.Title
            })
        ];
    }

    public static List<ConversationNoteAttachment> Carried(
        IReadOnlyList<GenerationAttachment> attachments)
    {
        return
        [
            .. attachments.Select(attachment => new ConversationNoteAttachment
            {
                Name = attachment.Name,
                Text = attachment.Text
            })
        ];
    }

    public static ConversationRecord Recorded(IReadOnlyList<GenerationMessage> history)
    {
        ConversationRecord record = new() { Version = ConversationRecord.FormatVersion };

        foreach (GenerationMessage message in history)
        {
            if (message.Diagnostic is { } diagnostic)
            {
                record.Notes.Add(new ConversationNote
                {
                    Kind = ConversationNoteKinds.Notice,
                    NoticeKey = ConversationNoticeKeys.Diagnostic,
                    Detail = GenerationDiagnostics.Pack(diagnostic),
                    At = message.CreatedAt,
                    Id = message.Id
                });
                continue;
            }

            switch (message.Role)
            {
                case GenerationRoles.User:
                    record.Notes.Add(new ConversationNote
                    {
                        Kind = ConversationNoteKinds.User,
                        Id = message.Id,
                        Body = message.Body,
                        At = message.CreatedAt,
                        Mentions = [.. message.Mentions],
                        References = Cited(message.References),
                        Attachments = Carried(message.Attachments)
                    });

                    break;

                case GenerationRoles.Assistant:
                    Noted(record, message);

                    break;
            }
        }

        record.TrimToLimit();

        return record;
    }

    private static void Noted(ConversationRecord record, GenerationMessage message)
    {
        if (message.Reasoning.Length > 0 || message.Steps.Count > 0)
        {
            ConversationNote activity = new()
            {
                Kind = ConversationNoteKinds.Activity,
                At = message.CreatedAt,
                Thought = message.Reasoning.Length > 0
            };

            if (message.Reasoning.Length > 0)
            {
                activity.Steps.Add(new ConversationNoteStep
                {
                    Kind = ConversationStepKinds.Note,
                    Body = message.Reasoning,
                    Seconds = message.ThoughtSeconds
                });
            }

            foreach (GenerationStep step in message.Steps)
            {
                activity.Steps.Add(new ConversationNoteStep
                {
                    Kind = step.Kind == GenerationStepKind.Search
                        ? ConversationStepKinds.Search
                        : ConversationStepKinds.Tool,
                    Name = step.Name,
                    Keywords = [.. step.Keywords],
                    Arguments = step.Arguments,
                    Body = step.Body
                });
            }

            record.Notes.Add(activity);
        }

        if (message.Body.Length == 0)
        {
            return;
        }

        record.Notes.Add(new ConversationNote
        {
            Kind = ConversationNoteKinds.Assistant,
            Id = message.Id,
            Body = message.Body,
            At = message.CreatedAt,
            ShowsName = message.Steps.Count == 0 && message.Reasoning.Length == 0,
            Mentions = [.. message.Mentions]
        });
    }

    public static IReadOnlyList<GenerationMessage> Replayable(IReadOnlyList<ConversationNote> notes)
    {
        List<GenerationMessage> replayable = [];
        List<GenerationStep> pending = [];
        StringBuilder thought = new();
        int seconds = 0;

        foreach (ConversationNote note in notes)
        {
            switch (note.Kind)
            {
                case ConversationNoteKinds.Notice when note.NoticeKey == ConversationNoticeKeys.Diagnostic:
                    if (pending.Count > 0 || thought.Length > 0)
                    {
                        replayable.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
                        {
                            Steps = [.. pending],
                            Reasoning = thought.ToString(),
                            ThoughtSeconds = seconds
                        });
                        pending.Clear();
                        thought.Clear();
                        seconds = 0;
                    }

                    replayable.Add(new GenerationMessage(GenerationRoles.System, string.Empty)
                    {
                        Diagnostic = GenerationDiagnostics.Unpack(note.Detail),
                        CreatedAt = note.At,
                        Id = note.Id
                    });
                    break;

                case ConversationNoteKinds.User:
                    pending.Clear();
                    thought.Clear();
                    seconds = 0;

                    replayable.Add(new GenerationMessage(GenerationRoles.User, note.Body)
                    {
                        Id = note.Id,
                        CreatedAt = note.At,
                        Mentions = [.. note.Mentions],
                        References = [.. note.References.Select(Sent)],
                        Attachments = [.. note.Attachments.Select(Sent)]
                    });

                    break;

                case ConversationNoteKinds.Activity:
                    pending.AddRange(note.Steps
                        .Where(step => step.Kind == ConversationStepKinds.Tool)
                        .Select(Ran));

                    foreach (ConversationNoteStep step in note.Steps)
                    {
                        if (step.Kind != ConversationStepKinds.Note
                            || step.Name.Length > 0
                            || step.Body.Length == 0)
                        {
                            continue;
                        }

                        if (thought.Length > 0)
                        {
                            thought.AppendLine();
                        }

                        thought.Append(step.Body);
                        seconds += step.Seconds;
                    }

                    break;

                case ConversationNoteKinds.Assistant:
                    replayable.Add(new GenerationMessage(GenerationRoles.Assistant, note.Body)
                    {
                        Id = note.Id,
                        CreatedAt = note.At,
                        Steps = [.. pending],
                        Reasoning = thought.ToString(),
                        ThoughtSeconds = seconds
                    });

                    pending.Clear();
                    thought.Clear();
                    seconds = 0;

                    break;
            }
        }

        if (pending.Count > 0 || thought.Length > 0)
        {
            replayable.Add(new GenerationMessage(GenerationRoles.Assistant, string.Empty)
            {
                Steps = [.. pending],
                Reasoning = thought.ToString(),
                ThoughtSeconds = seconds
            });
        }

        return replayable;
    }

    private static GenerationReference Sent(ConversationNoteEntry cited)
    {
        return new GenerationReference(cited.DomainKey, cited.EntryId, cited.Title);
    }

    private static GenerationAttachment Sent(ConversationNoteAttachment carried)
    {
        return new GenerationAttachment(carried.Name, carried.Text);
    }

    private static GenerationStep Ran(ConversationNoteStep step)
    {
        return new GenerationStep(GenerationStepKind.Tool, step.Name, step.Body)
        {
            Arguments = step.Arguments
        };
    }
}
