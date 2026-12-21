using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TY.Modules.Works;

public enum WorkSealKind
{
    Aligning,
    Filling,
    Covering
}

public sealed record WorkSealCall(string DomainKey, JsonElement Arguments, int Batch)
{
    public WorkSealKind Kind { get; init; }

    public IReadOnlyList<string> Fields { get; init; } = [];

    public IReadOnlyList<string> Touched { get; init; } = [];
}

public static class WorkSealing
{
    public const string FieldArgument = "fieldKey";

    public static IReadOnlyList<string> Keys { get; } =
    [
        WorkArguments.Blanks,
        WorkArguments.Lagging,
        WorkArguments.Uncovered,
        WorkArguments.Editable
    ];

    public static bool Patching(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && arguments.TryGetProperty(WorkArguments.Patch, out JsonElement value)
            && value.ValueKind == JsonValueKind.True;
    }

    public static bool Sealing(JsonElement arguments)
    {
        return arguments.ValueKind == JsonValueKind.Object
            && (arguments.TryGetProperty(WorkArguments.Lagging, out _)
                || arguments.TryGetProperty(WorkArguments.Uncovered, out _));
    }

    public static WorkLagging? Aligned(string domainKey, JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty(WorkArguments.Lagging, out JsonElement lagging)
            || lagging.ValueKind != JsonValueKind.Object
            || !lagging.TryGetProperty(WorkArguments.Domain, out JsonElement upstream)
            || upstream.ValueKind != JsonValueKind.String
            || upstream.GetString() is not { Length: > 0 } upstreamKey)
        {
            return null;
        }

        List<string> entryIds = [];

        if (lagging.TryGetProperty(WorkArguments.Entries, out JsonElement entries)
            && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement entry in entries.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } entryId)
                {
                    entryIds.Add(entryId);
                }
            }
        }

        return entryIds.Count == 0 ? null : new WorkLagging(domainKey, upstreamKey, entryIds);
    }

    public static IReadOnlyList<WorkSealCall> Calls(WorkSealReport report)
    {
        List<WorkSealCall> calls = [];

        foreach (WorkLagging lagging in report.Lagging)
        {
            calls.Add(new WorkSealCall(lagging.DomainKey, Aligning(lagging), lagging.EntryIds.Count)
            {
                Kind = WorkSealKind.Aligning
            });
        }

        foreach (IGrouping<string, WorkBlankRow> group in report.Blanks.GroupBy(
            row => row.DomainKey,
            StringComparer.Ordinal))
        {
            WorkBlankRow[] rows = [.. group];

            calls.Add(new WorkSealCall(group.Key, Filling(rows), rows.Length)
            {
                Kind = WorkSealKind.Filling,
                Fields = [.. rows.Select(row => row.FieldKey).Distinct(StringComparer.Ordinal)],
                Touched = [.. rows.Select(row => row.EntryId).Distinct(StringComparer.Ordinal)]
            });
        }

        if (report.Uncovered.Count > 0)
        {
            calls.Add(new WorkSealCall(WorkDomains.PlotKey, Covering(report.Uncovered), report.Uncovered.Count)
            {
                Kind = WorkSealKind.Covering
            });
        }

        return calls;
    }

    private static JsonElement Aligning(WorkLagging lagging)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(WorkArguments.Domain, lagging.UpstreamKey);
            writer.WriteStartArray(WorkArguments.Entries);

            foreach (string entryId in lagging.EntryIds)
            {
                writer.WriteStringValue(entryId);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Merged(WorkArguments.Lagging, WorkInjectionJson.Parse(buffer), false);
    }

    private static JsonElement Filling(IReadOnlyList<WorkBlankRow> blanks)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (WorkBlankRow blank in blanks)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkArguments.Entry, blank.EntryId);
                writer.WriteString(WorkArguments.Title, blank.Title);
                writer.WriteString(FieldArgument, blank.FieldKey);
                writer.WriteString("targetId", blank.TargetId);
                writer.WriteString("targetTitle", blank.TargetTitle);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Merged(WorkArguments.Blanks, WorkInjectionJson.Parse(buffer), true);
    }

    private static JsonElement Covering(IReadOnlyList<WorkUncovered> uncovered)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (WorkUncovered row in uncovered)
            {
                writer.WriteStartObject();
                writer.WriteString(WorkArguments.Domain, row.DomainKey);
                writer.WriteString(WorkArguments.Entry, row.EntryId);
                writer.WriteString(WorkArguments.Title, row.Title);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Merged(WorkArguments.Uncovered, WorkInjectionJson.Parse(buffer), false);
    }

    private static JsonElement Merged(string name, JsonElement payload, bool patch)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WritePropertyName(name);

            payload.WriteTo(writer);

            if (patch)
            {
                writer.WriteBoolean(WorkArguments.Patch, true);
            }

            writer.WriteEndObject();
        }

        return WorkInjectionJson.Parse(buffer);
    }
}
