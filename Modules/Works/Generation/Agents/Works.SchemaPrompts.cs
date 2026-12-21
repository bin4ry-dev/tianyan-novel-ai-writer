using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TY.Modules.Works;

public sealed class WorkSchemaPrompts
{
    private readonly Func<WorkSchemaInstructions?> _lines;

    private readonly Func<string, string> _describe;

    private readonly Func<string, string?, WorkFieldRow, string> _description;

    private readonly Func<WorkWordGates> _gates;

    public WorkSchemaPrompts(
        Func<WorkSchemaInstructions?> lines,
        Func<string, string> describe,
        Func<string, string?, WorkFieldRow, string> description,
        Func<WorkWordGates> gates)
    {
        _lines = lines;
        _describe = describe;
        _description = description;
        _gates = gates;
    }

    public static string Gated(string template)
    {
        return Gated(template, WorkWordGates.Default);
    }

    public static string Gated(string template, WorkWordGates gates)
    {
        return string.Format(
            template,
            gates.ProseFloor,
            gates.ProseCeiling);
    }

    private static bool Structured(string domainKey)
    {
        return domainKey is WorkDomains.OutlineKey
            or WorkDomains.VolumeKey
            or WorkDomains.ChapterKey
            or WorkDomains.BlueprintKey;
    }

    private static bool Slotted(string domainKey)
    {
        return domainKey is WorkDomains.PlotKey or WorkDomains.VolumeKey or WorkDomains.ChapterKey or WorkDomains.BlueprintKey;
    }

    private static bool Seamed(string domainKey)
    {
        return domainKey == WorkDomains.VolumeKey;
    }

    private static string Options(string domainKey)
    {
        return string.Join(
            "、",
            WorkCategories.Fixed(domainKey).Select(row => row.Key + "（" + row.Name + "）"));
    }

    public string BuildInstructions(string domainKey)
    {
        WorkSchemaInstructions? lines = _lines();

        if (domainKey == WorkDomains.PolishKey)
        {
            return lines?.Preamble is { Length: > 0 } opening
                ? string.Format(opening, _describe(domainKey))
                : string.Empty;
        }

        List<string> parts = [];

        if (lines?.Preamble is { Length: > 0 } preamble)
        {
            parts.Add(string.Format(preamble, _describe(domainKey)));
        }

        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];

        if (written.Count > 0 && lines?.Fields is { Length: > 0 } template)
        {
            parts.Add(string.Format(
                template,
                string.Join("、", written.Select(row => row.Key + "（" + _description(domainKey, null, row) + "）"))));
        }

        if (lines?.Boundary is { Length: > 0 } boundary)
        {
            parts.Add(boundary);
        }

        if (WorkAgentDomains.Downstream(domainKey) is { Count: > 0 } downstream
            && lines?.Downstream is { Length: > 0 } elsewhere)
        {
            parts.Add(string.Format(
                elsewhere,
                string.Join("、", downstream.Select(key => _describe(key)))));
        }

        if (WorkAgentDomains.Batch(domainKey) > WorkAgentDomains.Single
            && lines?.Batch is { Length: > 0 } batched)
        {
            parts.Add(batched);
        }

        if (WorkAgentDomains.Requires(domainKey).Count > 0 && lines?.Upstream is { Length: > 0 } upstream)
        {
            parts.Add(upstream);
        }

        if (WorkSchemas.Referencing(domainKey) && lines?.References is { Length: > 0 } references)
        {
            parts.Add(references);
        }

        if (WorkAgentDomains.Demands(domainKey) is { Count: > 0 } demanded
            && lines?.Prerequisite is { Length: > 0 } prerequisite)
        {
            parts.Add(string.Format(
                prerequisite,
                string.Join("、", demanded.Select(key => _describe(key)))));
        }

        if (Structured(domainKey) && lines?.Structure is { Length: > 0 } structure)
        {
            parts.Add(structure);
        }

        if (Slotted(domainKey) && lines?.Slots is { Length: > 0 } slots)
        {
            parts.Add(slots);
        }

        if (Seamed(domainKey) && lines?.Seam is { Length: > 0 } seam)
        {
            parts.Add(seam);
        }

        if (lines?.Readers is { Length: > 0 } readers)
        {
            parts.Add(readers);
        }

        if (!WorkDomains.WritesProse(domainKey) && lines?.Editing is { Length: > 0 } editing)
        {
            parts.Add(editing);
        }

        return string.Join(Environment.NewLine, parts);
    }

    public string BuildContract(string domainKey)
    {
        WorkSchemaInstructions? lines = _lines();

        if (domainKey == WorkDomains.PolishKey)
        {
            return lines?.Polish is { Length: > 0 } polished
                ? WorkInjectionTask.Gated(polished, _gates())
                : string.Empty;
        }

        List<string> parts = [];

        if (domainKey == WorkDomains.ManuscriptKey)
        {
            if (lines?.Protocol is { Length: > 0 } protocol)
            {
                parts.Add(Gated(protocol, _gates()));
            }

            foreach (string? line in new[]
            {
                lines?.Text,
                lines?.Importance,
                lines?.Naming,
                lines?.Appending
            })
            {
                if (line is { Length: > 0 })
                {
                    parts.Add(line);
                }
            }

            return string.Join(Environment.NewLine, parts);
        }

        if (lines?.Output is { Length: > 0 } output)
        {
            IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];

            parts.Add(string.Format(output, written.Count + (WorkSchemas.Categorized(domainKey) ? 1 : 0)));

            if (lines.Skeleton is { Length: > 0 } intro
                && BuildSkeleton(domainKey, written) is { Length: > 0 } skeleton)
            {
                parts.Add(string.Concat(intro, Environment.NewLine, skeleton));
            }

            if (WorkSchemas.Categorized(domainKey) && lines.Category is { Length: > 0 } sorted)
            {
                parts.Add(string.Format(sorted, WorkArguments.Category, Options(domainKey)));
            }
        }

        return string.Join(Environment.NewLine, parts);
    }

    private static string BuildSkeleton(string domainKey, IReadOnlyList<WorkFieldRow> written)
    {
        if (written.Count == 0 && !WorkSchemas.Categorized(domainKey))
        {
            return string.Empty;
        }

        bool batched = WorkAgentDomains.Batch(domainKey) > WorkAgentDomains.Single;

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer, new JsonWriterOptions { Indented = true }))
        {
            if (batched)
            {
                writer.WriteStartObject();
                writer.WritePropertyName(WorkArguments.Entries);
                writer.WriteStartArray();
                WriteSkeleton(writer, domainKey, written);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            else
            {
                WriteSkeleton(writer, domainKey, written);
            }
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void WriteSkeleton(
        Utf8JsonWriter writer,
        string domainKey,
        IReadOnlyList<WorkFieldRow> written)
    {
        writer.WriteStartObject();
        writer.WriteString(WorkArguments.Title, string.Empty);

        foreach (WorkFieldRow row in written)
        {
            writer.WritePropertyName(row.Key);
            SkeletonValue(writer, row);
        }

        if (WorkSchemas.Categorized(domainKey))
        {
            writer.WriteString(WorkArguments.Category, string.Empty);
        }

        writer.WriteEndObject();
    }

    private static void SkeletonValue(Utf8JsonWriter writer, WorkFieldRow row)
    {
        switch (row.Kind)
        {
            case WorkFieldKind.Number:
                writer.WriteNumberValue(0);

                break;

            case WorkFieldKind.Reference when row.Multiple:
                writer.WriteStartArray();
                writer.WriteEndArray();

                break;

            case WorkFieldKind.Table:
                writer.WriteStartArray();
                writer.WriteStartObject();

                foreach (WorkFieldRow child in row.Children)
                {
                    writer.WritePropertyName(child.Key);
                    SkeletonValue(writer, child);
                }

                writer.WriteEndObject();
                writer.WriteEndArray();

                break;

            default:
                writer.WriteStringValue(string.Empty);

                break;
        }
    }
}
