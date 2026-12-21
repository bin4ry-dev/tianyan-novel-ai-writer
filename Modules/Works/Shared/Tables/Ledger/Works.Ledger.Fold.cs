using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Helpers.Json;

namespace TY.Modules.Works;

public sealed record WorkLedgerFolded(string Entity, WorkLedgerEntry Entry, IReadOnlyList<WorkLedgerEntry> Rows);

public static class WorkLedgerFold
{
    public static IReadOnlyList<WorkLedgerFolded> Of(WorkLedgerRow partition, IEnumerable<WorkLedgerEntry> rows)
    {
        if (WorkLedger.Anchor(partition.Key) is not { } anchor)
        {
            return [];
        }

        Dictionary<string, List<WorkLedgerEntry>> families = new(StringComparer.Ordinal);
        List<string> order = [];

        foreach (WorkLedgerEntry row in rows)
        {
            if (WorkLedgerStore.Text(row, anchor) is not { Length: > 0 } entity)
            {
                continue;
            }

            if (!families.TryGetValue(entity, out List<WorkLedgerEntry>? family))
            {
                family = [];
                families[entity] = family;
                order.Add(entity);
            }

            family.Add(row);
        }

        List<WorkLedgerFolded> folded = new(order.Count);

        foreach (string entity in order)
        {
            List<WorkLedgerEntry> family = families[entity];

            folded.Add(new WorkLedgerFolded(entity, Entry(partition, anchor, family), family));
        }

        return folded;
    }

    public static bool Declared(WorkLedgerRow partition, WorkLedgerEntry row)
    {
        string? anchor = WorkLedger.Anchor(partition.Key);
        string? alias = anchor is null ? null : Alias(partition, anchor);

        foreach ((string key, JsonElement value) in row.Fields)
        {
            if (key == anchor
                || key == alias
                || key == WorkLedger.ImportanceField
                || key == WorkLedger.OverdueField)
            {
                continue;
            }

            if (Stated(value))
            {
                return true;
            }
        }

        return false;
    }

    public static WorkLedgerEntry? Last(WorkLedgerRow partition, IReadOnlyList<WorkLedgerEntry> rows)
    {
        for (int index = rows.Count - 1; index >= 0; index--)
        {
            if (Declared(partition, rows[index]))
            {
                return rows[index];
            }
        }

        return null;
    }

    public static bool Closed(WorkLedgerRow partition, WorkLedgerEntry entry)
    {
        return WorkLedger.Ladder(partition.Key) is { Closing.Count: > 0 } ladder
            && ladder.Closing.Contains(WorkLedgerStore.Text(entry, ladder.Key), StringComparer.Ordinal);
    }

    public static bool Stated(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => !string.IsNullOrWhiteSpace(value.GetString()),
            JsonValueKind.Number => !value.TryGetDouble(out double number) || number != 0,
            JsonValueKind.True or JsonValueKind.False => true,
            JsonValueKind.Array => value.GetArrayLength() > 0,
            JsonValueKind.Object => value.EnumerateObject().Any(),
            _ => false
        };
    }

    private static WorkLedgerEntry Entry(WorkLedgerRow partition, string anchor, IReadOnlyList<WorkLedgerEntry> family)
    {
        WorkLedgerEntry? declared = Last(partition, family);
        WorkLedgerEntry folded = new() { Chapter = (declared ?? family[^1]).Chapter };

        folded.Fields[anchor] = family[^1].Fields[anchor];

        foreach (WorkLedgerField field in partition.Fields)
        {
            if (field.Key == anchor || field.Key == WorkLedger.ImportanceField)
            {
                continue;
            }

            if (Cell(partition, field, family, declared) is { } value)
            {
                folded.Fields[field.Key] = value;
            }
        }

        return folded;
    }

    private static JsonElement? Cell(
        WorkLedgerRow partition,
        WorkLedgerField field,
        IReadOnlyList<WorkLedgerEntry> family,
        WorkLedgerEntry? declared)
    {
        if (field.Momentary)
        {
            return declared is not null
                && declared.Fields.TryGetValue(field.Key, out JsonElement told)
                && Stated(told)
                    ? told
                    : null;
        }

        if (partition.Key == WorkLedger.CharacterStatesKey
            && field.Key is WorkLedger.GainedAbilitiesField or WorkLedger.LostAbilitiesField)
        {
            (List<string> held, List<string> lost) = Held(family);
            List<string> kept = field.Key == WorkLedger.GainedAbilitiesField ? held : lost;

            return kept.Count > 0 ? JsonValues.Of(kept) : null;
        }

        if (field.Kind == WorkLedgerFieldKind.Table)
        {
            return Table(field, family);
        }

        if (field is { Kind: WorkLedgerFieldKind.Reference, Multiple: true })
        {
            List<string> union = Union(family, field.Key);

            return union.Count > 0 ? JsonValues.Of(union) : null;
        }

        return Latest(family, field.Key);
    }

    private static JsonElement? Latest(IReadOnlyList<WorkLedgerEntry> family, string key)
    {
        for (int index = family.Count - 1; index >= 0; index--)
        {
            if (family[index].Fields.TryGetValue(key, out JsonElement value) && Stated(value))
            {
                return value;
            }
        }

        return null;
    }

    private static List<string> Union(IReadOnlyList<WorkLedgerEntry> family, string key)
    {
        List<string> union = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in family)
        {
            foreach (string word in Words(row, key))
            {
                if (seen.Add(word))
                {
                    union.Add(word);
                }
            }
        }

        return union;
    }

    private static (List<string> Held, List<string> Lost) Held(IReadOnlyList<WorkLedgerEntry> family)
    {
        List<string> held = [];
        List<string> lost = [];

        foreach (WorkLedgerEntry row in family)
        {
            foreach (string gained in Words(row, WorkLedger.GainedAbilitiesField))
            {
                lost.Remove(gained);

                if (!held.Contains(gained, StringComparer.Ordinal))
                {
                    held.Add(gained);
                }
            }

            foreach (string gone in Words(row, WorkLedger.LostAbilitiesField))
            {
                held.Remove(gone);

                if (!lost.Contains(gone, StringComparer.Ordinal))
                {
                    lost.Add(gone);
                }
            }
        }

        return (held, lost);
    }

    private static JsonElement? Table(WorkLedgerField field, IReadOnlyList<WorkLedgerEntry> family)
    {
        string? key = field.Children
            .FirstOrDefault(child => child is { Kind: WorkLedgerFieldKind.Reference, Required: true, Multiple: false })
            ?.Key;

        if (key is null)
        {
            return Latest(family, field.Key);
        }

        List<JsonElement> kept = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        for (int index = family.Count - 1; index >= 0; index--)
        {
            if (!family[index].Fields.TryGetValue(field.Key, out JsonElement value)
                || value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            JsonElement[] items = [.. value.EnumerateArray()];

            for (int item = items.Length - 1; item >= 0; item--)
            {
                if (items[item].ValueKind == JsonValueKind.Object
                    && items[item].TryGetProperty(key, out JsonElement target)
                    && target.ValueKind == JsonValueKind.String
                    && target.GetString() is { Length: > 0 } id
                    && seen.Add(id))
                {
                    kept.Add(items[item]);
                }
            }
        }

        return kept.Count > 0 ? Listed(kept) : null;
    }

    private static IEnumerable<string> Words(WorkLedgerEntry row, string key)
    {
        if (!row.Fields.TryGetValue(key, out JsonElement value))
        {
            yield break;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            if (value.GetString()?.Trim() is { Length: > 0 } single)
            {
                yield return single;
            }

            yield break;
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString()?.Trim() is { Length: > 0 } word)
            {
                yield return word;
            }
        }
    }

    private static JsonElement Listed(IReadOnlyList<JsonElement> items)
    {
        using MemoryStream buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();

            foreach (JsonElement item in items)
            {
                item.WriteTo(writer);
            }

            writer.WriteEndArray();
        }

        using JsonDocument document = JsonDocument.Parse(buffer.ToArray());

        return document.RootElement.Clone();
    }

    private static string? Alias(WorkLedgerRow partition, string anchor)
    {
        foreach (WorkLedgerField field in partition.Fields)
        {
            if (field.Key == anchor)
            {
                return field.NameKey;
            }
        }

        return null;
    }
}
