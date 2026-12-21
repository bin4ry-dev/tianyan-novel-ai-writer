using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public static class WorkLedgerTrim
{
    public static bool Trims(WorkLedgerRow partition)
    {
        return partition.Merge != WorkLedgerMerge.Replace && WorkLedger.Anchor(partition.Key) is not null;
    }

    public static IReadOnlyList<WorkLedgerEntry> Keep(
        WorkLedgerRow partition,
        IReadOnlyList<WorkLedgerEntry> rows)
    {
        if (!Trims(partition) || rows.Count == 0)
        {
            return rows;
        }

        string anchor = WorkLedger.Anchor(partition.Key)!;
        HashSet<WorkLedgerEntry> kept = [];

        foreach (IGrouping<string, WorkLedgerEntry> family in rows.GroupBy(
            row => WorkLedgerStore.Text(row, anchor),
            StringComparer.Ordinal))
        {
            foreach (WorkLedgerEntry row in Ranked(family).Take(WorkLedgerThresholds.TrimEntityHistory))
            {
                kept.Add(row);
            }
        }

        if (kept.Count > WorkLedgerThresholds.TrimPartitionRows)
        {
            kept = [.. Ranked(kept).Take(WorkLedgerThresholds.TrimPartitionRows)];
        }

        return [.. rows.Where(kept.Contains)];
    }

    private static IEnumerable<WorkLedgerEntry> Ranked(IEnumerable<WorkLedgerEntry> rows)
    {
        return rows
            .OrderByDescending(Weight)
            .ThenByDescending(row => row.Chapter, StringComparer.Ordinal);
    }

    private static int Weight(WorkLedgerEntry row)
    {
        return Enum.TryParse(
            WorkLedgerStore.Text(row, WorkLedger.ImportanceField),
            true,
            out WorkLedgerImportance said)
                ? (int)said
                : (int)WorkLedgerImportance.Normal;
    }
}
