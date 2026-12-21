using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public static class WorkCompactionPrompts
{
    public static string Build(
        WorkSchemaCompaction? compaction,
        IReadOnlyDictionary<string, string>? descriptions,
        string domainKey,
        WorkWordGates gates)
    {
        if (compaction?.Template is not { Length: > 0 } template)
        {
            return string.Empty;
        }

        List<string> parts = [string.Format(template, Judged(compaction, domainKey, gates))];

        if (Roster(compaction, descriptions, domainKey) is { Length: > 0 } roster)
        {
            parts.Add(roster);
        }

        if (domainKey == WorkDomains.ManuscriptKey
            && compaction.Ledger is { Length: > 0 } ledger)
        {
            parts.Add(string.Format(ledger, string.Join("、", WorkLedger.Keys)));
        }

        return string.Join(Environment.NewLine, parts);
    }

    private static string Judged(WorkSchemaCompaction compaction, string domainKey, WorkWordGates gates)
    {
        string judged = compaction.Domains?.TryGetValue(domainKey, out string? text) == true
            ? text
            : compaction.Fallback ?? string.Empty;

        return domainKey == WorkDomains.PolishKey && judged.Length > 0 ? Gated(judged, gates) : judged;
    }

    public static string Gated(string template)
    {
        return Gated(template, WorkWordGates.Default);
    }

    public static string Gated(string template, WorkWordGates gates)
    {
        return string.Format(
            template,
            gates.PolishFloor,
            gates.PolishCeiling,
            gates.ProseFloor,
            gates.ProseCeiling);
    }

    private static string Roster(
        WorkSchemaCompaction compaction,
        IReadOnlyDictionary<string, string>? descriptions,
        string domainKey)
    {
        if (compaction.Fields is not { Length: > 0 } template)
        {
            return string.Empty;
        }

        IReadOnlyList<WorkFieldRow> written = [.. WorkFields.Filled(domainKey, WorkFieldFill.Generated)];

        return written.Count == 0
            ? string.Empty
            : string.Format(
                template,
                string.Join("、", written.Select(row => Named(descriptions, domainKey, row))));
    }

    private static string Named(
        IReadOnlyDictionary<string, string>? descriptions,
        string domainKey,
        WorkFieldRow row)
    {
        string described = Description(descriptions, domainKey, null, row);

        if (described.Length == 0)
        {
            return row.Key;
        }

        string children = row.Kind == WorkFieldKind.Table && row.Children.Count > 0
            ? "：" + string.Join("/", row.Children.Select(child => child.Key))
            : string.Empty;

        return string.Concat(row.Key, "（", described, children, "）");
    }

    private static string Description(
        IReadOnlyDictionary<string, string>? descriptions,
        string domainKey,
        string? tableKey,
        WorkFieldRow row)
    {
        string path = tableKey is null
            ? string.Concat(domainKey, ".", row.Key)
            : string.Concat(domainKey, ".", tableKey, ".", row.Key);

        return descriptions?.TryGetValue(path, out string? text) == true ? text : string.Empty;
    }
}
