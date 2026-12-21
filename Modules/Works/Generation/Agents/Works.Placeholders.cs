using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public static class WorkPlaceholders
{
    public const char Marker = '#';

    public static JsonElement Resolve(
        string domainKey,
        WorkFieldRow row,
        JsonElement value,
        IReadOnlyDictionary<int, string> byIndex)
    {
        if (byIndex.Count == 0)
        {
            return value;
        }

        switch (row.Kind)
        {
            case WorkFieldKind.Reference when Points(domainKey, row) && row.Multiple:
                return Words(value, byIndex);

            case WorkFieldKind.Reference when Points(domainKey, row):
                return Named(value, byIndex);

            case WorkFieldKind.Table when Carries(domainKey, row):
                return Rows(domainKey, row, value, byIndex);

            default:
                return value;
        }
    }

    public static IReadOnlyList<KeyValuePair<string, JsonElement>> Structure(JsonElement plan)
    {
        List<KeyValuePair<string, JsonElement>> written = [];

        if (!Positive(plan, "totalVolumes", out JsonElement volumes)
            || !Positive(plan, "totalChapters", out JsonElement chapters)
            || !plan.TryGetProperty("volumes", out JsonElement rows)
            || rows.ValueKind != JsonValueKind.Array
            || rows.GetArrayLength() == 0)
        {
            return written;
        }

        written.Add(new KeyValuePair<string, JsonElement>(WorkAllocationPlan.VolumesField, volumes.Clone()));
        written.Add(new KeyValuePair<string, JsonElement>(WorkAllocationPlan.ChaptersField, chapters.Clone()));
        written.Add(new KeyValuePair<string, JsonElement>(WorkAllocationPlan.RowsField, Allocation(rows)));

        return written;
    }

    private static bool Positive(JsonElement plan, string name, out JsonElement value)
    {
        return plan.TryGetProperty(name, out value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
            && number > 0;
    }

    public static JsonElement Scope(JsonElement arguments, string chapterId)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(WorkArguments.Scope, chapterId);

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    if (property.NameEquals(WorkArguments.Scope)
                        || property.NameEquals(WorkArguments.Notice))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);

                    property.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    public static JsonElement Slice(JsonElement arguments, int count, IReadOnlyList<string> produced)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber(WorkArguments.Batch, count);

            if (produced.Count > 0)
            {
                writer.WriteStartArray(WorkArguments.Produced);

                foreach (string title in produced)
                {
                    writer.WriteStringValue(title);
                }

                writer.WriteEndArray();
            }

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    if (property.NameEquals(WorkArguments.Batch)
                        || property.NameEquals(WorkArguments.Produced)
                        || property.NameEquals(WorkArguments.Count))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);

                    property.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    public static JsonElement Polish(
        JsonElement arguments,
        string chapterId,
        string prose,
        IReadOnlyList<string> keep)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(WorkArguments.Scope, chapterId);
            writer.WriteString(WorkArguments.Source, prose);

            if (keep.Count > 0)
            {
                writer.WriteString(WorkArguments.Keep, string.Join("、", keep));
            }

            if (arguments.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty property in arguments.EnumerateObject())
                {
                    if (property.NameEquals(WorkArguments.Scope)
                        || property.NameEquals(WorkArguments.Entry)
                        || property.NameEquals(WorkArguments.Source)
                        || property.NameEquals(WorkArguments.Keep)
                        || property.NameEquals(WorkArguments.Notice))
                    {
                        continue;
                    }

                    writer.WritePropertyName(property.Name);

                    property.Value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    public static JsonElement Number(int value)
    {
        return JsonValues.Of(value);
    }

    public static JsonElement Truth()
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteBooleanValue(true);
        }

        return Parse(buffer);
    }

    public static JsonElement Word(string value)
    {
        return JsonValues.Of(value);
    }

    public static JsonElement Words(IReadOnlyList<string> values)
    {
        return JsonValues.Of(values);
    }

    private static JsonElement Allocation(JsonElement rows)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                writer.WriteStartObject();

                Copy(writer, row, "number", "Number");
                Copy(writer, row, "startChapter", "StartChapter");
                Copy(writer, row, "endChapter", "EndChapter");

                writer.WriteStartArray("Plots");

                if (row.TryGetProperty("plots", out JsonElement plots)
                    && plots.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement plot in plots.EnumerateArray())
                    {
                        plot.WriteTo(writer);
                    }
                }

                writer.WriteEndArray();
                writer.WriteString("ChapterQuota", Quota(row));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Parse(buffer);
    }

    private static string Quota(JsonElement row)
    {
        if (!row.TryGetProperty("quota", out JsonElement quotas) || quotas.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        List<WorkChapterQuota> packed = [];

        foreach (JsonElement quota in quotas.EnumerateArray())
        {
            if (quota.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string plot = quota.TryGetProperty("plotId", out JsonElement id)
                && id.ValueKind == JsonValueKind.String
                    ? id.GetString() ?? string.Empty
                    : string.Empty;

            int chapters = quota.TryGetProperty("chapters", out JsonElement count)
                && count.ValueKind == JsonValueKind.Number
                && count.TryGetInt32(out int value)
                    ? value
                    : 0;

            if (plot.Length > 0)
            {
                packed.Add(new WorkChapterQuota(plot, chapters));
            }
        }

        return WorkAllocationPlan.Quota(packed);
    }

    private static void Copy(Utf8JsonWriter writer, JsonElement row, string from, string to)
    {
        writer.WriteNumber(
            to,
            row.TryGetProperty(from, out JsonElement value)
                && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out int number)
                    ? number
                    : 0);
    }

    private static bool Points(string domainKey, WorkFieldRow row)
    {
        return string.Equals(row.ReferenceDomainKey, domainKey, StringComparison.Ordinal);
    }

    private static bool Carries(string domainKey, WorkFieldRow row)
    {
        foreach (WorkFieldRow child in row.Children)
        {
            if (child.Kind == WorkFieldKind.Reference && Points(domainKey, child))
            {
                return true;
            }
        }

        return false;
    }

    private static JsonElement Rows(
        string domainKey,
        WorkFieldRow row,
        JsonElement value,
        IReadOnlyDictionary<int, string> byIndex)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return value;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    item.WriteTo(writer);

                    continue;
                }

                writer.WriteStartObject();

                foreach (JsonProperty property in item.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);

                    WorkFieldRow? child = Child(row, property.Name);

                    if (child is not null && child.Kind == WorkFieldKind.Reference && Points(domainKey, child))
                    {
                        (child.Multiple
                            ? Words(property.Value, byIndex)
                            : Named(property.Value, byIndex)).WriteTo(writer);

                        continue;
                    }

                    property.Value.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Parse(buffer);
    }

    private static WorkFieldRow? Child(WorkFieldRow row, string key)
    {
        foreach (WorkFieldRow child in row.Children)
        {
            if (string.Equals(child.Key, key, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    private static JsonElement Named(JsonElement value, IReadOnlyDictionary<int, string> byIndex)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return value;
        }

        string? text = value.GetString();

        return Translate(text, byIndex) is { } found ? Word(found) : value;
    }

    private static JsonElement Words(JsonElement value, IReadOnlyDictionary<int, string> byIndex)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            return value;
        }

        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && Translate(item.GetString(), byIndex) is { } found)
                {
                    writer.WriteStringValue(found);

                    continue;
                }

                item.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return Parse(buffer);
    }

    private static string? Translate(string? text, IReadOnlyDictionary<int, string> byIndex)
    {
        if (text is null || text.Length < 2 || text[0] != Marker)
        {
            return null;
        }

        return int.TryParse(text[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            && byIndex.TryGetValue(index, out string? entryId)
                ? entryId
                : null;
    }

    private static JsonElement Parse(MemoryStream buffer)
    {
        return JsonValues.Parse(buffer);
    }
}
