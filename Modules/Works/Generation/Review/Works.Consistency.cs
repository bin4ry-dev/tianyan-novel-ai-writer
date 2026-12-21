using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public static class WorkConsistency
{
    private static readonly FrozenDictionary<string, string> Backward =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [WorkLedger.ConflictsKey] = WorkLedgerRules.ConflictBackward,
            [WorkLedger.ForeshadowingsKey] = WorkLedgerRules.ForeshadowRepeatedSetup,
            [WorkLedger.SecretsKey] = WorkLedgerRules.SecretStatusBackward,
            [WorkLedger.PledgesKey] = WorkLedgerRules.PledgeStatusBackward,
            [WorkLedger.DeadlinesKey] = WorkLedgerRules.DeadlineStatusBackward
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Judged = new[]
    {
        WorkLedger.CharacterStatesKey,
        WorkLedger.CharacterPlacesKey,
        WorkLedger.ConflictsKey,
        WorkLedger.ForeshadowingsKey,
        WorkLedger.PropsKey,
        WorkLedger.SecretsKey,
        WorkLedger.PledgesKey,
        WorkLedger.DeadlinesKey
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly IReadOnlyDictionary<string, WorkLedgerEntry> Unseen =
        new Dictionary<string, WorkLedgerEntry>(StringComparer.Ordinal);

    public static IReadOnlyList<AgentIssue> Check(
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        IReadOnlyDictionary<string, WorkLedgerState> prior,
        Func<string, IReadOnlyList<string>> prerequisites)
    {
        List<AgentIssue> issues = [];

        foreach (WorkLedgerRow partition in WorkLedger.All)
        {
            if (!Judged.Contains(partition.Key)
                || WorkLedger.Anchor(partition.Key) is not { } anchor
                || !changes.TryGetValue(partition.Key, out IReadOnlyList<WorkLedgerEntry>? declared))
            {
                continue;
            }

            WorkLedgerEntry[] rows = [.. declared.Where(row => WorkLedgerFold.Declared(partition, row))];

            if (rows.Length == 0)
            {
                continue;
            }

            if (partition.Key == WorkLedger.CharacterPlacesKey)
            {
                Movement(rows, issues);

                continue;
            }

            WorkLedgerState state = prior.TryGetValue(partition.Key, out WorkLedgerState? kept)
                ? kept
                : new WorkLedgerState();
            IReadOnlyDictionary<string, WorkLedgerEntry> earlier = Earlier(partition, anchor, rows, state);

            Ladder(partition, anchor, rows, earlier, issues);

            switch (partition.Key)
            {
                case WorkLedger.CharacterStatesKey:
                    Characters(anchor, rows, earlier, issues);
                    break;
                case WorkLedger.ForeshadowingsKey:
                    Reveals(anchor, rows, state, prerequisites, issues);
                    break;
                case WorkLedger.PropsKey:
                    Holders(anchor, rows, earlier, issues);
                    break;
                case WorkLedger.SecretsKey:
                    Knowers(anchor, rows, earlier, issues);
                    break;
                case WorkLedger.DeadlinesKey:
                    Deadlines(partition, anchor, rows, earlier, issues);
                    break;
            }
        }

        return issues;
    }

    private static IReadOnlyDictionary<string, WorkLedgerEntry> Earlier(
        WorkLedgerRow partition,
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        WorkLedgerState state)
    {
        if (state.History.Count == 0)
        {
            return Unseen;
        }

        HashSet<string> touched = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            if (WorkLedgerStore.Text(row, anchor) is { Length: > 0 } entity)
            {
                touched.Add(entity);
            }
        }

        return WorkLedgerFold
            .Of(partition, state.History.Where(entry => touched.Contains(WorkLedgerStore.Text(entry, anchor))))
            .ToDictionary(folded => folded.Entity, folded => folded.Entry, StringComparer.Ordinal);
    }

    private static void Ladder(
        WorkLedgerRow partition,
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyDictionary<string, WorkLedgerEntry> earlier,
        List<AgentIssue> issues)
    {
        if (!Backward.TryGetValue(partition.Key, out string? rule)
            || WorkLedger.Ladder(partition.Key) is not { } ladder)
        {
            return;
        }

        Dictionary<string, string> reached = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);
            string now = WorkLedgerStore.Text(row, ladder.Key);

            if (entity.Length == 0 || Rung(ladder, now) < 0)
            {
                continue;
            }

            if (!reached.TryGetValue(entity, out string? was))
            {
                was = earlier.TryGetValue(entity, out WorkLedgerEntry? folded)
                    ? WorkLedgerStore.Text(folded, ladder.Key)
                    : string.Empty;
            }

            if (Rung(ladder, was) >= 0 && Retreats(ladder, was, now))
            {
                issues.Add(WorkLedgerRules.Issue(rule, entity, was, now));
            }

            reached[entity] = now;
        }
    }

    private static bool Retreats(WorkLedgerField ladder, string was, string now)
    {
        if (string.Equals(was, now, StringComparison.Ordinal))
        {
            return false;
        }

        return ladder.Final.Contains(was, StringComparer.Ordinal) || Rung(ladder, now) < Rung(ladder, was);
    }

    private static int Rung(WorkLedgerField ladder, string value)
    {
        for (int index = 0; index < ladder.Values.Count; index++)
        {
            if (string.Equals(ladder.Values[index], value, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    private static void Characters(
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyDictionary<string, WorkLedgerEntry> earlier,
        List<AgentIssue> issues)
    {
        Dictionary<string, string> levels = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<string>> gone = new(StringComparer.Ordinal);
        Dictionary<(string Entity, string Target), Swing> swings = [];
        List<(string Entity, string Target)> order = [];

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);

            if (entity.Length == 0)
            {
                continue;
            }

            earlier.TryGetValue(entity, out WorkLedgerEntry? folded);

            bool caused = Caused(row);
            string level = WorkLedgerStore.Text(row, WorkLedger.LevelField).Trim();

            if (!levels.TryGetValue(entity, out string? was))
            {
                was = folded is null ? string.Empty : WorkLedgerStore.Text(folded, WorkLedger.LevelField).Trim();
            }

            if (level.Length > 0)
            {
                if (was.Length > 0 && !string.Equals(was, level, StringComparison.Ordinal) && !caused)
                {
                    issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.LevelChangedWithoutEvent, entity, was, level));
                }

                levels[entity] = level;
            }

            if (!gone.TryGetValue(entity, out HashSet<string>? lost))
            {
                lost = new HashSet<string>(StringComparer.Ordinal);

                if (folded is not null)
                {
                    lost.UnionWith(Words(folded, WorkLedger.LostAbilitiesField));
                }

                gone[entity] = lost;
            }

            foreach (string regained in Words(row, WorkLedger.GainedAbilitiesField))
            {
                lost.Remove(regained);
            }

            foreach (string ability in Words(row, WorkLedger.LostAbilitiesField))
            {
                if (lost.Add(ability) && !caused)
                {
                    issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.AbilityLostWithoutEvent, entity, ability));
                }
            }

            foreach ((string target, int delta) in Relations(row))
            {
                if (delta == 0)
                {
                    continue;
                }

                if (!swings.TryGetValue((entity, target), out Swing? swing))
                {
                    swing = new Swing();
                    swings[(entity, target)] = swing;
                    order.Add((entity, target));
                }

                swing.Sum += delta;
                swing.Rose |= delta > 0;
                swing.Fell |= delta < 0;
            }
        }

        foreach ((string entity, string target) in order)
        {
            Swing swing = swings[(entity, target)];

            if (swing.Rose && swing.Fell)
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.RelationContradiction, entity, target));
            }

            if (Math.Abs(swing.Sum) > WorkLedgerThresholds.TrustDeltaPerChapter)
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.TrustDeltaTooLarge,
                    entity,
                    target,
                    WorkAllocation.Count(swing.Sum),
                    WorkAllocation.Count(WorkLedgerThresholds.TrustDeltaPerChapter)));
            }
        }
    }

    private static IEnumerable<(string Target, int Delta)> Relations(WorkLedgerEntry row)
    {
        if (!row.Fields.TryGetValue(WorkLedger.RelationsField, out JsonElement value)
            || value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string target = item.TryGetProperty(WorkLedger.TargetField, out JsonElement named)
                && named.ValueKind == JsonValueKind.String
                    ? named.GetString() ?? string.Empty
                    : string.Empty;

            int delta = item.TryGetProperty(WorkLedger.TrustDeltaField, out JsonElement moved)
                && moved.ValueKind == JsonValueKind.Number
                && moved.TryGetInt32(out int number)
                    ? number
                    : 0;

            yield return (target, delta);
        }
    }

    private static bool Caused(WorkLedgerEntry row)
    {
        return WorkLedgerStore.Text(row, WorkLedger.KeyEventField).Trim().Length > 0
            || WorkLedgerStore.Text(row, WorkLedger.CausedByField).Trim().Length > 0;
    }

    private static void Movement(IReadOnlyList<WorkLedgerEntry> rows, List<AgentIssue> issues)
    {
        Dictionary<string, string> arrived = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            string character = WorkLedgerStore.Text(row, WorkLedger.CharacterField);
            string from = WorkLedgerStore.Text(row, WorkLedger.FromField);
            string to = WorkLedgerStore.Text(row, WorkLedger.ToField);

            if (character.Length > 0
                && arrived.TryGetValue(character, out string? previous)
                && from.Length > 0
                && !string.Equals(previous, from, StringComparison.Ordinal))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.MovementChainBreak, character, previous, from));
            }

            if (character.Length > 0 && to.Length > 0)
            {
                arrived[character] = to;
            }
        }
    }

    private static void Holders(
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyDictionary<string, WorkLedgerEntry> earlier,
        List<AgentIssue> issues)
    {
        Dictionary<string, string> holders = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);

            if (entity.Length == 0)
            {
                continue;
            }

            if (!holders.TryGetValue(entity, out string? holder))
            {
                holder = earlier.TryGetValue(entity, out WorkLedgerEntry? folded)
                    ? WorkLedgerStore.Text(folded, WorkLedger.ToField)
                    : string.Empty;
            }

            string from = WorkLedgerStore.Text(row, WorkLedger.FromField);
            string to = WorkLedgerStore.Text(row, WorkLedger.ToField);

            if (from.Length > 0 && holder.Length > 0 && !string.Equals(holder, from, StringComparison.Ordinal))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PropHolderMismatch, entity, holder, from));
            }

            holders[entity] = from.Length > 0 || to.Length > 0 ? to : holder;
        }
    }

    private static void Knowers(
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyDictionary<string, WorkLedgerEntry> earlier,
        List<AgentIssue> issues)
    {
        Dictionary<string, HashSet<string>> known = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);

            if (entity.Length == 0)
            {
                continue;
            }

            if (!known.TryGetValue(entity, out HashSet<string>? seen))
            {
                seen = new HashSet<string>(StringComparer.Ordinal);

                if (earlier.TryGetValue(entity, out WorkLedgerEntry? folded))
                {
                    seen.UnionWith(Words(folded, WorkLedger.KnowersField));
                }

                known[entity] = seen;
            }

            foreach (string knower in Words(row, WorkLedger.KnowersField))
            {
                if (!seen.Add(knower))
                {
                    issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.SecretKnowerRepeated, knower, entity));
                }
            }
        }
    }

    private static void Deadlines(
        WorkLedgerRow partition,
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        IReadOnlyDictionary<string, WorkLedgerEntry> earlier,
        List<AgentIssue> issues)
    {
        if (WorkLedger.Ladder(partition.Key) is not { } ladder)
        {
            return;
        }

        Dictionary<string, (int Due, string Status)> standing = new(StringComparer.Ordinal);
        List<string> order = [];

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);

            if (entity.Length == 0)
            {
                continue;
            }

            if (!standing.TryGetValue(entity, out (int Due, string Status) kept))
            {
                kept = earlier.TryGetValue(entity, out WorkLedgerEntry? folded)
                    ? (Number(folded, WorkLedger.DueField), WorkLedgerStore.Text(folded, ladder.Key))
                    : (0, string.Empty);

                order.Add(entity);
            }

            int due = Number(row, WorkLedger.DueField);
            string status = WorkLedgerStore.Text(row, ladder.Key);

            standing[entity] = (due > 0 ? due : kept.Due, status.Length > 0 ? status : kept.Status);
        }

        foreach (string entity in order)
        {
            (int due, string status) = standing[entity];

            if (due <= 0 && !ladder.Final.Contains(status, StringComparer.Ordinal))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.DeadlineWithoutDue, entity));
            }
        }
    }

    private static void Reveals(
        string anchor,
        IReadOnlyList<WorkLedgerEntry> rows,
        WorkLedgerState state,
        Func<string, IReadOnlyList<string>> prerequisites,
        List<AgentIssue> issues)
    {
        HashSet<string> planted = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            if (string.Equals(WorkLedgerStore.Text(row, WorkLedger.ActionField), WorkLedger.Setup, StringComparison.Ordinal)
                && WorkLedgerStore.Text(row, anchor) is { Length: > 0 } entity)
            {
                planted.Add(entity);
            }
        }

        HashSet<string> flagged = new(StringComparer.Ordinal);

        foreach (WorkLedgerEntry row in rows)
        {
            string entity = WorkLedgerStore.Text(row, anchor);

            if (entity.Length == 0
                || !string.Equals(WorkLedgerStore.Text(row, WorkLedger.ActionField), WorkLedger.Reveal, StringComparison.Ordinal)
                || Seen(entity, planted, state)
                || prerequisites(entity).Any(required => Seen(required, planted, state))
                || !flagged.Add(entity))
            {
                continue;
            }

            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ForeshadowRevealBeforeSetup, entity));
        }
    }

    private static bool Seen(string entity, IReadOnlySet<string> planted, WorkLedgerState state)
    {
        return planted.Contains(entity) || state.Current.ContainsKey(entity);
    }

    private static IEnumerable<string> Words(WorkLedgerEntry entry, string key)
    {
        if (!entry.Fields.TryGetValue(key, out JsonElement value))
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

    private static int Number(WorkLedgerEntry entry, string key)
    {
        return entry.Fields.TryGetValue(key, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : 0;
    }

    private sealed class Swing
    {
        public int Sum { get; set; }

        public bool Rose { get; set; }

        public bool Fell { get; set; }
    }
}
