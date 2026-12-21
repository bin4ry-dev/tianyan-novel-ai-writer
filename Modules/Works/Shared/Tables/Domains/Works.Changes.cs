using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace TY.Modules.Works;

public static class WorkChanges
{
    public const string TextField = "text";

    public const string ChangesField = "changes";

    private static readonly JsonElement Cached = Build();

    public static JsonElement Schema => Cached;

    private static JsonElement Build()
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "object");
            writer.WriteStartObject("properties");

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                writer.WritePropertyName(row.Key);

                if (row.Single)
                {
                    Entry(writer, row.Fields);

                    continue;
                }

                writer.WriteStartObject();
                writer.WriteString("type", "array");
                writer.WritePropertyName("items");

                Entry(writer, row.Fields);

                writer.WriteEndObject();
            }

            writer.WriteEndObject();

            writer.WriteStartArray("required");

            foreach (WorkLedgerRow row in WorkLedger.All)
            {
                writer.WriteStringValue(row.Key);
            }

            writer.WriteEndArray();
            writer.WriteBoolean("additionalProperties", false);
            writer.WriteEndObject();
        }

        return Parse(buffer);
    }

    private static void Entry(Utf8JsonWriter writer, IReadOnlyList<WorkLedgerField> fields)
    {
        writer.WriteStartObject();
        writer.WriteString("type", "object");
        writer.WriteStartObject("properties");

        foreach (WorkLedgerField field in fields)
        {
            writer.WritePropertyName(field.Key);

            Shape(writer, field);
        }

        writer.WriteEndObject();

        writer.WriteStartArray("required");

        foreach (WorkLedgerField field in fields)
        {
            writer.WriteStringValue(field.Key);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("additionalProperties", false);
        writer.WriteEndObject();
    }

    private static void Shape(Utf8JsonWriter writer, WorkLedgerField field)
    {
        if (field.Kind == WorkLedgerFieldKind.Table)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "array");
            writer.WritePropertyName("items");

            Entry(writer, field.Children);

            writer.WriteEndObject();

            return;
        }

        if (field.Multiple)
        {
            writer.WriteStartObject();
            writer.WriteString("type", "array");
            writer.WriteStartObject("items");

            Scalar(writer, field);

            writer.WriteEndObject();
            writer.WriteEndObject();

            return;
        }

        writer.WriteStartObject();

        Scalar(writer, field);

        writer.WriteEndObject();
    }

    private static void Scalar(Utf8JsonWriter writer, WorkLedgerField field)
    {
        if (field.Kind == WorkLedgerFieldKind.Number)
        {
            writer.WriteString("type", "integer");

            return;
        }

        writer.WriteString("type", "string");

        if (field.Values.Count == 0)
        {
            return;
        }

        writer.WriteStartArray("enum");

        foreach (string value in field.Values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static JsonElement Parse(MemoryStream buffer)
    {
        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }
}
