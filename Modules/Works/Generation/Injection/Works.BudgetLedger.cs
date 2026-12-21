using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TY.Modules.Works;

public static class WorkBudgetLedger
{
    public static bool Render(StringBuilder body, WorkBudgetSource source, WorkSchemaInjection labels)
    {
        bool any = false;
        HashSet<string> scope = Scope(source);
        int now = Number(source.Chapter);

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            IReadOnlyList<WorkLedgerEntry> rows = Rows(source, partition.Key);

            if (rows.Count == 0)
            {
                continue;
            }

            if (!any)
            {
                body.AppendLine(labels.LedgerLatest ?? string.Empty);
                any = true;
            }

            body.Append('[');
            body.Append(partition.Name);
            body.AppendLine("]");

            if (WorkLedger.Anchor(partition.Key) is null)
            {
                foreach (WorkLedgerEntry row in Unanchored(partition, rows, now))
                {
                    Bullet(body, row.Chapter, WorkLedgerLines.Line(row, partition, source.Names, WorkLedgerThresholds.FieldCeiling));
                }

                continue;
            }

            Anchored(body, source, labels, partition, rows, scope, now);
        }

        return any;
    }

    public static IReadOnlyList<WorkLedgerEntry> Rows(WorkBudgetSource source, string partitionKey)
    {
        if (source.Trail.TryGetValue(partitionKey, out IReadOnlyList<WorkLedgerEntry>? trail))
        {
            return trail;
        }

        return source.Ledger.TryGetValue(partitionKey, out WorkLedgerState? state) ? state.History : [];
    }

    private static void Anchored(
        StringBuilder body,
        WorkBudgetSource source,
        WorkSchemaInjection labels,
        WorkLedgerRow partition,
        IReadOnlyList<WorkLedgerEntry> rows,
        HashSet<string> scope,
        int now)
    {
        IReadOnlyList<WorkLedgerFolded> folded = WorkLedgerFold.Of(partition, rows);

        foreach (WorkLedgerFolded entity in folded
            .OrderBy(entity => entity.Entry.Chapter, StringComparer.Ordinal)
            .ThenBy(entity => entity.Entity, StringComparer.Ordinal))
        {
            Bullet(
                body,
                entity.Entry.Chapter,
                WorkLedgerLines.Line(
                    entity.Entry,
                    partition,
                    source.Names,
                    WorkLedgerThresholds.FieldCeiling,
                    WorkLedgerFold.Closed(partition, entity.Entry)));
        }

        if (partition.Merge != WorkLedgerMerge.Accumulate)
        {
            return;
        }

        List<WorkLedgerEntry> recent = Recent(partition, folded, scope, now);

        if (recent.Count == 0)
        {
            return;
        }

        body.AppendLine(labels.LedgerRecent ?? string.Empty);

        foreach (WorkLedgerEntry row in recent)
        {
            Bullet(body, row.Chapter, WorkLedgerLines.Line(row, partition, source.Names, WorkLedgerThresholds.FieldCeiling));
        }
    }

    private static List<WorkLedgerEntry> Recent(
        WorkLedgerRow partition,
        IReadOnlyList<WorkLedgerFolded> folded,
        HashSet<string> scope,
        int now)
    {
        List<WorkLedgerEntry> candidates = [];

        foreach (WorkLedgerFolded entity in folded)
        {
            if (!Scoped(partition, entity, scope))
            {
                continue;
            }

            candidates.AddRange(entity.Rows.Where(row => WorkLedgerFold.Declared(partition, row)));
        }

        return Windowed(candidates, now);
    }

    private static List<WorkLedgerEntry> Windowed(IReadOnlyList<WorkLedgerEntry> rows, int now)
    {
        int floor = Floor(rows, now);
        List<WorkLedgerEntry> windowed = [];
        List<WorkLedgerEntry> pinned = [];

        foreach (WorkLedgerEntry row in rows)
        {
            int number = Number(row.Chapter);

            if (now > 0 && number > now)
            {
                continue;
            }

            if (number >= floor)
            {
                windowed.Add(row);
            }
            else if (Critical(row))
            {
                pinned.Add(row);
            }
        }

        return
        [
            .. pinned
                .OrderBy(row => row.Chapter, StringComparer.Ordinal)
                .TakeLast(WorkLedgerThresholds.LedgerPinnedRows)
                .Concat(windowed)
                .OrderBy(row => row.Chapter, StringComparer.Ordinal)
        ];
    }

    private static int Floor(IReadOnlyList<WorkLedgerEntry> rows, int now)
    {
        if (now > 0)
        {
            return now - WorkLedgerThresholds.LedgerRecentChapters + 1;
        }

        List<int> chapters = [.. rows.Select(row => Number(row.Chapter)).Distinct().OrderDescending()];

        return chapters.Count > WorkLedgerThresholds.LedgerRecentChapters
            ? chapters[WorkLedgerThresholds.LedgerRecentChapters - 1]
            : int.MinValue;
    }

    private static List<WorkLedgerEntry> Unanchored(WorkLedgerRow partition, IReadOnlyList<WorkLedgerEntry> rows, int now)
    {
        List<WorkLedgerEntry> declared = [.. rows.Where(row => WorkLedgerFold.Declared(partition, row))];
        List<WorkLedgerEntry> shown = Windowed(declared, now);

        WorkLedgerEntry? last = declared.LastOrDefault(row => now <= 0 || Number(row.Chapter) <= now);

        if (last is not null && !shown.Contains(last))
        {
            shown.Add(last);
        }

        return shown;
    }

    private static bool Scoped(WorkLedgerRow partition, WorkLedgerFolded entity, HashSet<string> scope)
    {
        if (scope.Contains(entity.Entity))
        {
            return true;
        }

        foreach (WorkLedgerField field in partition.Fields)
        {
            if (field is not { Kind: WorkLedgerFieldKind.Reference, Multiple: true }
                || !entity.Entry.Fields.TryGetValue(field.Key, out JsonElement value)
                || value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { } id && scope.Contains(id))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static HashSet<string> Scope(WorkBudgetSource source)
    {
        HashSet<string> scope = new(source.Cast, StringComparer.Ordinal);

        scope.UnionWith(source.Roster);

        if (source.Slice is { } slice)
        {
            scope.UnionWith(slice.Characters);
            scope.UnionWith(slice.Factions);
            scope.UnionWith(slice.Places);
            scope.UnionWith(slice.Plots);
            scope.UnionWith(slice.Conflicts);
            scope.UnionWith(slice.ForeshadowSetups);
            scope.UnionWith(slice.ForeshadowPayoffs);
        }

        return scope;
    }

    private static int Number(string chapterId)
    {
        return WorkIdentity.ChapterNumber(chapterId);
    }

    private static bool Critical(WorkLedgerEntry row)
    {
        return WorkLedgerStore.Text(row, WorkLedger.ImportanceField) == nameof(WorkLedgerImportance.Critical);
    }

    private static void Bullet(StringBuilder body, string chapter, string line)
    {
        body.Append("- ");

        if (chapter.Length > 0)
        {
            body.Append(chapter);
            body.Append(' ');
        }

        body.AppendLine(line);
    }
}
