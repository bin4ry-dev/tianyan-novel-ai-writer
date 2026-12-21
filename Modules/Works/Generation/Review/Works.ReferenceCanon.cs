using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TY.Modules.Works;

public sealed class WorkReferenceCanon
{
    private readonly WorkReferenceResolver _resolver;

    public WorkReferenceCanon(WorkStorage storage)
        : this(new WorkReferenceResolver(storage))
    {
    }

    public WorkReferenceCanon(WorkReferenceResolver resolver)
    {
        _resolver = resolver;
    }

    public WorkReferenceResolver Resolver => _resolver;

    public string? Canonical(string workId, string targetDomainKey, string value)
    {
        return _resolver.Canonical(workId, targetDomainKey, value);
    }

    public JsonElement Normalize(string workId, WorkFieldRow row, JsonElement value)
    {
        switch (row.Kind)
        {
            case WorkFieldKind.Reference when row.ReferenceDomainKey is { Length: > 0 } target:
                WorkReferenceResolver resolver = _resolver.ForBatch();

                return row.Multiple ? Many(resolver, workId, target, value) : One(resolver, workId, target, value);

            case WorkFieldKind.Table when row.Children.Count > 0:
                return Table(_resolver.ForBatch(), workId, row, value);

            default:
                return value;
        }
    }

    private static JsonElement One(WorkReferenceResolver resolver, string workId, string target, JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
        {
            return value;
        }

        string text = value.GetString() ?? string.Empty;

        return resolver.Canonical(workId, target, text) is { Length: > 0 } id && !string.Equals(id, text, StringComparison.Ordinal)
            ? WorkPlaceholders.Word(id)
            : value;
    }

    private static JsonElement Many(WorkReferenceResolver resolver, string workId, string target, JsonElement value)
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
                    && resolver.Canonical(workId, target, item.GetString() ?? string.Empty) is { Length: > 0 } id)
                {
                    writer.WriteStringValue(id);

                    continue;
                }

                item.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        return Parse(buffer);
    }

    private static JsonElement Table(WorkReferenceResolver resolver, string workId, WorkFieldRow table, JsonElement value)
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

                    WorkFieldRow? child = Child(table, property.Name);

                    if (child is { Kind: WorkFieldKind.Reference, ReferenceDomainKey: { Length: > 0 } target })
                    {
                        (child.Multiple
                            ? Many(resolver, workId, target, property.Value)
                            : One(resolver, workId, target, property.Value)).WriteTo(writer);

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

    private static WorkFieldRow? Child(WorkFieldRow table, string key)
    {
        foreach (WorkFieldRow child in table.Children)
        {
            if (string.Equals(child.Key, key, StringComparison.Ordinal))
            {
                return child;
            }
        }

        return null;
    }

    private static JsonElement Parse(MemoryStream buffer)
    {
        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
