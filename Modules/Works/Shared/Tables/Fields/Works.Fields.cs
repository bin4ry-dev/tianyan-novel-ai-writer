using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public enum WorkFieldKind
{
    Text,
    Number,
    Choice,
    Reference,
    Table
}

public enum WorkFieldFill
{
    Input,
    System,
    Generated
}

public enum WorkFieldWidth
{
    Full,
    ThreeQuarters,
    TwoThirds,
    Half,
    Third,
    Quarter
}

public sealed record WorkFieldChoice(string Key, string Name);

public sealed record WorkFieldGroup(string Name, IReadOnlyList<WorkFieldRow> Rows);

public sealed record WorkReciprocalField(WorkFieldRow Row, WorkFieldRow? Table)
{
    public bool IsTabled => Table is not null;

    public string Key => Table?.Key ?? Row.Key;
}

public sealed record WorkFieldRow(
    string Key,
    string Name,
    string GroupName,
    WorkFieldKind Kind,
    WorkFieldFill Fill,
    string? ReferenceDomainKey,
    bool Multiple,
    IReadOnlyList<WorkFieldChoice> Choices,
    IReadOnlyList<WorkFieldRow> Children,
    WorkFieldWidth Width = WorkFieldWidth.Full,
    bool SingleLine = false,
    bool Backfilled = false,
    bool NonEmpty = false,
    bool Optional = false,
    bool Reciprocal = false);

public static class WorkFields
{
    private static readonly Dictionary<string, IReadOnlyList<WorkFieldRow>> ByDomain = new(StringComparer.Ordinal)
    {
        [WorkDomains.AnalysisKey] = WorkAnalysisFields.All,
        [WorkDomains.MaterialKey] = WorkMaterialFields.All,
        [WorkDomains.WorldKey] = WorkWorldFields.All,
        [WorkDomains.CharacterKey] = WorkCharacterFields.All,
        [WorkDomains.FactionKey] = WorkFactionFields.All,
        [WorkDomains.PlaceKey] = WorkPlaceFields.All,
        [WorkDomains.PlotKey] = WorkPlotFields.All,
        [WorkDomains.OutlineKey] = WorkOutlineFields.All,
        [WorkDomains.VolumeKey] = WorkVolumeFields.All,
        [WorkDomains.ChapterKey] = WorkChapterFields.All,
        [WorkDomains.BlueprintKey] = WorkBlueprintFields.All
    };

    private static readonly Dictionary<string, Dictionary<string, WorkFieldRow>> ByKey = Index();

    private static readonly ConcurrentDictionary<string, IReadOnlyList<WorkFieldGroup>> GroupsByDomain =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, IReadOnlyList<string>> ReferencesByDomain =
        new(StringComparer.Ordinal);

    private static readonly ConcurrentDictionary<string, IReadOnlyList<WorkReciprocalField>> ReciprocalsByDomain =
        new(StringComparer.Ordinal);

    public static IReadOnlyList<WorkFieldRow> For(string domainKey)
    {
        return ByDomain.TryGetValue(domainKey, out IReadOnlyList<WorkFieldRow>? rows) ? rows : [];
    }

    public static IReadOnlyList<WorkFieldGroup> Grouped(string domainKey)
    {
        return GroupsByDomain.GetOrAdd(domainKey, Group);
    }

    public static IReadOnlyList<string> ReferencedDomains(string domainKey)
    {
        return ReferencesByDomain.GetOrAdd(domainKey, Referenced);
    }

    public static IReadOnlyList<WorkReciprocalField> Reciprocals(string domainKey)
    {
        return ReciprocalsByDomain.GetOrAdd(domainKey, Paired);
    }

    public static bool Pairs(string domainKey)
    {
        return Reciprocals(domainKey).Count > 0;
    }

    public static bool Mutual(string holderKey, string pointedKey)
    {
        if (!string.Equals(holderKey, pointedKey, StringComparison.Ordinal))
        {
            return false;
        }

        bool any = false;

        foreach (WorkFieldRow row in For(holderKey).Concat(For(holderKey).SelectMany(row => row.Children)))
        {
            if (row.Kind != WorkFieldKind.Reference
                || !string.Equals(row.ReferenceDomainKey, pointedKey, StringComparison.Ordinal))
            {
                continue;
            }

            if (!row.Reciprocal)
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    private static IReadOnlyList<WorkReciprocalField> Paired(string domainKey)
    {
        List<WorkReciprocalField> paired = [];

        foreach (WorkFieldRow row in For(domainKey))
        {
            if (row.Kind == WorkFieldKind.Reference && row.Reciprocal)
            {
                paired.Add(new WorkReciprocalField(row, null));

                continue;
            }

            foreach (WorkFieldRow child in row.Children)
            {
                if (child.Kind == WorkFieldKind.Reference && child.Reciprocal)
                {
                    paired.Add(new WorkReciprocalField(child, row));
                }
            }
        }

        return paired;
    }

    private static IReadOnlyList<WorkFieldGroup> Group(string domainKey)
    {
        List<string> names = [];
        List<List<WorkFieldRow>> buckets = [];

        foreach (WorkFieldRow row in For(domainKey))
        {
            int spot = names.IndexOf(row.GroupName);

            if (spot < 0)
            {
                names.Add(row.GroupName);
                buckets.Add([]);

                spot = names.Count - 1;
            }

            buckets[spot].Add(row);
        }

        List<WorkFieldGroup> groups = new(names.Count);

        for (int index = 0; index < names.Count; index++)
        {
            groups.Add(new WorkFieldGroup(names[index], [.. buckets[index]]));
        }

        return groups;
    }

    private static IReadOnlyList<string> Referenced(string domainKey)
    {
        List<string> referenced = [];

        Collect(For(domainKey), referenced);

        return referenced;
    }

    private static void Collect(IReadOnlyList<WorkFieldRow> rows, List<string> into)
    {
        for (int index = 0; index < rows.Count; index++)
        {
            WorkFieldRow row = rows[index];

            if (row.Kind == WorkFieldKind.Reference
                && row.ReferenceDomainKey is { Length: > 0 } key
                && !into.Contains(key))
            {
                into.Add(key);
            }

            Collect(row.Children, into);
        }
    }

    public static WorkFieldRow? Find(string domainKey, string fieldKey)
    {
        return ByKey.TryGetValue(domainKey, out Dictionary<string, WorkFieldRow>? rows)
            && rows.TryGetValue(fieldKey, out WorkFieldRow? row)
                ? row
                : null;
    }

    public static bool Declares(string domainKey, string fieldKey)
    {
        return Find(domainKey, fieldKey) is not null;
    }

    public static IEnumerable<WorkFieldRow> Filled(string domainKey, WorkFieldFill fill)
    {
        foreach (WorkFieldRow row in For(domainKey))
        {
            if (row.Fill == fill)
            {
                yield return row;
            }
        }
    }

    public static WorkFieldRow Text(
        string key,
        string name,
        string groupName,
        WorkFieldFill fill = WorkFieldFill.Generated,
        WorkFieldWidth width = WorkFieldWidth.Full,
        bool singleLine = false,
        bool backfilled = false)
    {
        return new WorkFieldRow(
            key,
            name,
            groupName,
            WorkFieldKind.Text,
            fill,
            null,
            false,
            [],
            [],
            width,
            singleLine,
            backfilled);
    }

    public static IEnumerable<WorkFieldRow> Backfilled(string domainKey)
    {
        foreach (WorkFieldRow row in Filled(domainKey, WorkFieldFill.Input))
        {
            if (row.Backfilled)
            {
                yield return row;
            }
        }
    }

    public static IEnumerable<WorkFieldRow> Optional(string domainKey)
    {
        foreach (WorkFieldRow row in Filled(domainKey, WorkFieldFill.Input))
        {
            if (row.Optional)
            {
                yield return row;
            }
        }
    }

    public static bool Demanded(WorkFieldRow row)
    {
        return !row.Backfilled && !row.Optional;
    }

    public static WorkFieldRow Number(
        string key,
        string name,
        string groupName,
        WorkFieldFill fill = WorkFieldFill.Generated,
        WorkFieldWidth width = WorkFieldWidth.Full,
        bool singleLine = false)
    {
        return new WorkFieldRow(key, name, groupName, WorkFieldKind.Number, fill, null, false, [], [], width, singleLine);
    }

    public static WorkFieldRow Choice(
        string key,
        string name,
        string groupName,
        IReadOnlyList<WorkFieldChoice> choices,
        WorkFieldFill fill = WorkFieldFill.Generated,
        WorkFieldWidth width = WorkFieldWidth.Full)
    {
        return new WorkFieldRow(key, name, groupName, WorkFieldKind.Choice, fill, null, false, choices, [], width);
    }

    public static WorkFieldRow Reference(
        string key,
        string name,
        string groupName,
        string domainKey,
        bool multiple = false,
        WorkFieldFill fill = WorkFieldFill.Generated,
        WorkFieldWidth width = WorkFieldWidth.Full,
        bool optional = false,
        bool reciprocal = false)
    {
        return new WorkFieldRow(
            key,
            name,
            groupName,
            WorkFieldKind.Reference,
            fill,
            domainKey,
            multiple,
            [],
            [],
            width,
            Optional: optional,
            Reciprocal: reciprocal);
    }

    public static WorkFieldRow Table(
        string key,
        string name,
        string groupName,
        IReadOnlyList<WorkFieldRow> children,
        WorkFieldFill fill = WorkFieldFill.Generated,
        WorkFieldWidth width = WorkFieldWidth.Full,
        bool nonEmpty = false)
    {
        return new WorkFieldRow(
            key,
            name,
            groupName,
            WorkFieldKind.Table,
            fill,
            null,
            false,
            [],
            children,
            width,
            NonEmpty: nonEmpty);
    }

    private static Dictionary<string, Dictionary<string, WorkFieldRow>> Index()
    {
        Dictionary<string, Dictionary<string, WorkFieldRow>> index = new(StringComparer.Ordinal);

        foreach ((string domainKey, IReadOnlyList<WorkFieldRow> rows) in ByDomain)
        {
            Dictionary<string, WorkFieldRow> byKey = new(rows.Count, StringComparer.Ordinal);

            for (int position = 0; position < rows.Count; position++)
            {
                byKey[rows[position].Key] = rows[position];
            }

            index[domainKey] = byKey;
        }

        return index;
    }
}
