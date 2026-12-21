using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TY.Modules.Works;

public static class WorkBudgetDesign
{
    private static readonly string[] LeanCharacter = ["Identity", "HairColor", "Want", "FlawBelief"];

    private static readonly string[] LeanFaction = ["Goal"];

    public static string Render(WorkBudgetSource source, WorkSchemaInjection labels, bool lean, bool trimmed)
    {
        if (Bare(source))
        {
            return labels.Continue ?? labels.DesignEmpty ?? string.Empty;
        }

        if (source.DescriptiveOnDemand)
        {
            return Hybrid(source, labels, lean, trimmed);
        }

        StringBuilder body = new();

        body.AppendLine(labels.Design ?? string.Empty);

        Headed(body, labels.Outline, source.Design?.Outline, source, lean, trimmed, WorkDomains.OutlineKey);
        Headed(
            body,
            labels.VolumeDesign,
            source.Volume is null ? [] : [source.Volume],
            source,
            lean,
            trimmed,
            WorkDomains.VolumeKey);
        Headed(body, labels.Material, source.Design?.Materials, source, lean, trimmed, WorkDomains.MaterialKey);

        Family(body, source, WorkDomains.CharacterKey, Unsliced(source, WorkDomains.CharacterKey, source.Design?.Characters), lean, trimmed);
        Family(body, source, WorkDomains.WorldKey, source.Design?.Rules, lean, trimmed);
        Family(body, source, WorkDomains.PlaceKey, Unsliced(source, WorkDomains.PlaceKey, source.Design?.Places), lean, trimmed);

        foreach (string domainKey in source.Elements.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            Family(body, source, domainKey, source.Elements[domainKey], lean, trimmed);
        }

        if (lean)
        {
            body.AppendLine(labels.Trimmed ?? string.Empty);
        }

        return body.ToString();
    }

    private static IReadOnlyList<WorkPackageRow>? Unsliced(
        WorkBudgetSource source,
        string domainKey,
        IReadOnlyList<WorkPackageRow>? rows)
    {
        if (rows is null
            || rows.Count == 0
            || !source.Elements.TryGetValue(domainKey, out List<WorkPackageRow>? sliced)
            || sliced.Count == 0)
        {
            return rows;
        }

        HashSet<string> carried = new(sliced.Select(row => row.Id), StringComparer.Ordinal);

        return [.. rows.Where(row => !carried.Contains(row.Id))];
    }

    private static string Hybrid(WorkBudgetSource source, WorkSchemaInjection labels, bool lean, bool trimmed)
    {
        StringBuilder body = new();

        body.AppendLine(labels.Design ?? string.Empty);

        Headed(body, labels.Outline, source.Design?.Outline, source, lean, trimmed, WorkDomains.OutlineKey);
        Headed(
            body,
            labels.VolumeDesign,
            source.Volume is null ? [] : [source.Volume],
            source,
            lean,
            trimmed,
            WorkDomains.VolumeKey);
        Family(body, source, WorkDomains.WorldKey, source.Design?.Rules, lean, trimmed);

        if (source.Elements.TryGetValue(WorkDomains.FactionKey, out List<WorkPackageRow>? factions))
        {
            Family(body, source, WorkDomains.FactionKey, factions, lean, trimmed);
        }

        List<WorkPackageRow> readable =
        [
            .. Descriptive(source).Where(row =>
                !trimmed || !WorkIdentity.TryParse(row.Id, WorkDomains.MaterialKey, out _))
        ];

        List<WorkPackageRow> shown = [.. lean ? Needed(source, readable) : Shown(source, readable)];

        if (shown.Count > 0)
        {
            body.AppendLine(labels.DesignReadable ?? string.Empty);

            foreach (WorkPackageRow row in shown)
            {
                body.Append("- ");
                body.Append(row.Name);
                body.Append('（');
                body.Append(row.Id);
                body.Append('）');
                body.AppendLine();
            }
        }

        if (lean)
        {
            body.AppendLine(labels.Trimmed ?? string.Empty);
        }

        return body.ToString();
    }

    private static IEnumerable<WorkPackageRow> Shown(WorkBudgetSource source, IReadOnlyList<WorkPackageRow> readable)
    {
        if (readable.Count <= WorkLedgerThresholds.ReferenceCeiling)
        {
            return readable;
        }

        HashSet<string> assured = Assured(source);

        return readable.Where((row, index) =>
            index < WorkLedgerThresholds.ReferenceCeiling || assured.Contains(row.Id));
    }

    private static IEnumerable<WorkPackageRow> Needed(WorkBudgetSource source, IReadOnlyList<WorkPackageRow> readable)
    {
        HashSet<string> assured = Assured(source);

        return readable.Where(row => assured.Contains(row.Id) || Named(source, row.Id));
    }

    private static HashSet<string> Assured(WorkBudgetSource source)
    {
        HashSet<string> assured = new(source.Cast, StringComparer.Ordinal);

        if (source.Slice is { } slice)
        {
            assured.UnionWith(slice.Places);
            assured.UnionWith(slice.Conflicts);
            assured.UnionWith(slice.ForeshadowSetups);
            assured.UnionWith(slice.ForeshadowPayoffs);
        }

        assured.UnionWith(
            (source.Design?.Materials ?? [])
                .Take(WorkLedgerThresholds.DesignMaterials)
                .Select(row => row.Id));

        return assured;
    }

    private static IEnumerable<WorkPackageRow> Descriptive(WorkBudgetSource source)
    {
        HashSet<string> told = new(StringComparer.Ordinal);

        foreach (WorkPackageRow row in source.Design?.Characters ?? [])
        {
            if (told.Add(row.Id))
            {
                yield return row;
            }
        }

        foreach (WorkPackageRow row in source.Design?.Places ?? [])
        {
            if (told.Add(row.Id))
            {
                yield return row;
            }
        }

        foreach (WorkPackageRow row in source.Design?.Materials ?? [])
        {
            if (told.Add(row.Id))
            {
                yield return row;
            }
        }

        foreach ((string domainKey, List<WorkPackageRow> rows) in source.Elements)
        {
            if (string.Equals(domainKey, WorkDomains.FactionKey, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (WorkPackageRow row in rows)
            {
                if (told.Add(row.Id))
                {
                    yield return row;
                }
            }
        }
    }

    private static bool Bare(WorkBudgetSource source)
    {
        if (source.Plan.Count > 0 || source.Blueprints.Count > 0 || source.Volume is not null)
        {
            return false;
        }

        if (source.Elements.Values.Any(rows => rows.Count > 0))
        {
            return false;
        }

        return source.Design is null
            || (source.Design.Characters.Count == 0
                && source.Design.Rules.Count == 0
                && source.Design.Places.Count == 0
                && source.Design.Outline.Count == 0
                && source.Design.Materials.Count == 0);
    }

    private static void Headed(
        StringBuilder body,
        string? label,
        IReadOnlyList<WorkPackageRow>? rows,
        WorkBudgetSource source,
        bool lean,
        bool trimmed,
        string domainKey)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        body.AppendLine(label ?? string.Empty);

        Family(body, source, domainKey, rows, lean, trimmed);
    }

    private static void Family(
        StringBuilder body,
        WorkBudgetSource source,
        string domainKey,
        IReadOnlyList<WorkPackageRow>? rows,
        bool lean,
        bool trimmed)
    {
        if (rows is null || rows.Count == 0)
        {
            return;
        }

        int quota = trimmed
            ? WorkLedgerThresholds.DesignTrimmed(domainKey)
            : WorkLedgerThresholds.Design(domainKey);

        foreach (WorkPackageRow row in rows
            .OrderByDescending(candidate => Named(source, candidate.Id))
            .Take(quota))
        {
            Append(body, row, domainKey, lean && !Named(source, row.Id));
        }
    }

    private static bool Named(WorkBudgetSource source, string entryId)
    {
        return source.Roster.Contains(entryId, StringComparer.Ordinal);
    }

    public static void Append(StringBuilder body, WorkPackageRow row, string domainKey, bool lean)
    {
        body.Append("- ");
        body.Append(row.Name);
        body.Append('（');
        body.Append(row.Id);
        body.Append('）');

        if (row.Kind.Length > 0)
        {
            body.Append(' ');
            body.Append(row.Kind);
        }

        IReadOnlyList<string>? slim = lean ? Slim(domainKey) : null;

        foreach ((string key, string value) in row.Fields)
        {
            if (slim is not null && !slim.Contains(key, StringComparer.Ordinal))
            {
                continue;
            }

            body.Append(' ');
            body.Append(key);
            body.Append('=');
            body.Append(WorkBudget.Cut(value));
        }

        body.AppendLine();
    }

    private static IReadOnlyList<string>? Slim(string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.CharacterKey => LeanCharacter,
            WorkDomains.FactionKey => LeanFaction,
            _ => null
        };
    }
}
