using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkSlotPlan(
    IReadOnlyDictionary<int, WorkSlot> Bound,
    IReadOnlyList<int> Repeated,
    IReadOnlyList<int> Unknown)
{
    public bool Clean => Repeated.Count == 0 && Unknown.Count == 0;

    public static int Index(JsonElement item, int ordinal)
    {
        return WorkOutput.Whole(item, WorkArguments.Index) is > 0 and int declared ? declared : ordinal;
    }

    public static WorkSlotPlan Of(IReadOnlyList<int> indexes, IReadOnlyList<WorkSlot> slots)
    {
        Dictionary<int, WorkSlot> offered = [];

        foreach (WorkSlot slot in slots)
        {
            offered.TryAdd(slot.Index, slot);
        }

        Dictionary<int, int> claims = [];

        foreach (int index in indexes)
        {
            claims[index] = claims.GetValueOrDefault(index) + 1;
        }

        Dictionary<int, WorkSlot> bound = [];
        List<int> repeated = [];
        List<int> unknown = [];

        foreach ((int index, int count) in claims)
        {
            if (!offered.TryGetValue(index, out WorkSlot? slot))
            {
                unknown.Add(index);
            }
            else if (count > 1)
            {
                repeated.Add(index);
            }
            else
            {
                bound[index] = slot;
            }
        }

        repeated.Sort();
        unknown.Sort();

        return new WorkSlotPlan(bound, repeated, unknown);
    }

    public static string Join(IEnumerable<int> indexes)
    {
        return string.Join("、", indexes.Select(WorkAllocation.Count));
    }
}

public sealed class WorkSlotReview
{
    private readonly WorkDomainRow _domain;

    private readonly WorkStorage _storage;

    public WorkSlotReview(WorkDomainRow domain, WorkStorage storage)
    {
        _domain = domain;
        _storage = storage;
    }

    public IReadOnlyList<AgentIssue> Run(AgentDomainCall call)
    {
        if (call.Revises || !_domain.HasIndex)
        {
            return [];
        }

        IReadOnlyList<WorkSlot> slots = WorkInjection.Slots(call.Arguments);

        if (slots.Count == 0)
        {
            return [];
        }

        HashSet<string> known = new(
            _storage.Entries(call.WorkId, _domain.Key).Select(entry => entry.Id),
            StringComparer.Ordinal);

        List<int> fresh = [];
        int ordinal = 0;

        foreach (JsonElement item in WorkOutput.Produced(call.Generated))
        {
            if (!WorkEntryWriter.Substantial(_domain.Key, item))
            {
                continue;
            }

            ordinal++;

            string? asked = WorkOutput.Text(item, WorkArguments.Entry)
                ?? WorkOutput.Text(call.Arguments, WorkArguments.Entry);

            if (asked is not null && known.Contains(asked))
            {
                continue;
            }

            fresh.Add(WorkSlotPlan.Index(item, ordinal));
        }

        if (fresh.Count == 0)
        {
            return [];
        }

        WorkSlotPlan plan = WorkSlotPlan.Of(fresh, slots);
        string offered = WorkSlotPlan.Join(slots.Select(slot => slot.Index));
        List<AgentIssue> issues = [];

        if (plan.Repeated.Count > 0)
        {
            issues.Add(WorkLedgerRules.Issue(
                WorkLedgerRules.SlotRepeated,
                WorkSlotPlan.Join(plan.Repeated),
                offered));
        }

        if (plan.Unknown.Count > 0)
        {
            issues.Add(WorkLedgerRules.Issue(
                WorkLedgerRules.SlotUnknown,
                WorkSlotPlan.Join(plan.Unknown),
                offered));
        }

        return issues;
    }
}
