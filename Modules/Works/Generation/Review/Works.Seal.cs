using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkBlankRow(string DomainKey, string EntryId, string Title, string FieldKey, string TargetId)
{
    public string TargetTitle { get; init; } = string.Empty;
}

public sealed record WorkUncovered(string DomainKey, string EntryId, string Title);

public sealed record WorkShortfall(string DomainKey, int Counted, int Wanted, int Floor, int Ceiling)
{
    public int Short => Wanted - Counted;

    public bool IsThin => Counted < Floor;

    public bool IsThick => Counted > Ceiling;
}

public sealed record WorkSealReport(
    IReadOnlyList<WorkLagging> Lagging,
    IReadOnlyList<WorkBlankRow> Blanks,
    IReadOnlyList<WorkUncovered> Uncovered)
{
    public static WorkSealReport None { get; } = new([], [], []);

    public IReadOnlyList<AgentIssue> Blocked { get; init; } = [];

    public IReadOnlyList<WorkShortfall> Shortfalls { get; init; } = [];

    public bool Unplanned { get; init; }

    public bool IsEmpty =>
        Lagging.Count == 0 && Blanks.Count == 0 && Uncovered.Count == 0 && Blocked.Count == 0;
}

public sealed class WorkSeal
{
    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkWatermarks _watermarks;

    private readonly WorkScaleStore _scale;

    public WorkSeal(
        WorkStorage storage,
        WorkEntries entries,
        WorkWatermarks watermarks,
        WorkScaleStore scale)
    {
        _storage = storage;
        _entries = entries;
        _watermarks = watermarks;
        _scale = scale;
    }

    public WorkSealReport Before(string workId, string domainKey)
    {
        return domainKey switch
        {
            WorkDomains.PlotKey => new WorkSealReport(Lagging(workId), Blanks(workId), [])
            {
                Shortfalls = Shortfalls(workId),
                Unplanned = !_scale.Planned(workId)
            },
            WorkDomains.OutlineKey => new WorkSealReport(Lagging(workId), Blanks(workId), Uncovered(workId))
            {
                Blocked = Blocked(workId),
                Unplanned = !_scale.Planned(workId)
            },
            _ => WorkSealReport.None
        };
    }

    public IReadOnlyList<WorkShortfall> Shortfalls(string workId)
    {
        if (_scale.Read(workId) is not { IsPlanned: true } record)
        {
            return [];
        }

        List<WorkShortfall> shortfalls = [];

        foreach (WorkScaleValue row in record.Rows)
        {
            if (!WorkScale.Entities.Contains(row.Key, StringComparer.Ordinal))
            {
                continue;
            }

            int counted = _storage.Entries(workId, row.Key).Count;

            if (counted < row.Floor || counted > row.Ceiling)
            {
                shortfalls.Add(new WorkShortfall(row.Key, counted, row.Value, row.Floor, row.Ceiling));
            }
        }

        return shortfalls;
    }

    public IReadOnlyList<AgentIssue> Blocked(string workId)
    {
        WorkScaleRecord? record = _scale.Read(workId);
        IReadOnlyList<WorkPlotEvent> budgetEvents = _scale.PlotEvents(workId);

        if (record is { Plots.Count: > 0 } && !WorkScaleStore.FitsPlots(record, budgetEvents, true))
        {
            return [WorkLedgerRules.Issue(WorkLedgerRules.PlotBudgetConflict)];
        }

        IReadOnlyList<WorkIndexEntry> plots = _storage.Entries(workId, WorkDomains.PlotKey);

        if (plots.Count == 0)
        {
            return [];
        }

        List<WorkPlotEvent> events = new(plots.Count);

        foreach (WorkIndexEntry plot in plots)
        {
            events.Add(WorkAllocation.Event(plot, _entries.Read(workId, WorkDomains.PlotKey, plot.Id)));
        }

        return
        [
            .. WorkAllocation
                .Fit(_scale.Allocation(workId), events, _scale.Occupied(workId), Framed(workId))
                .Faults
                .Where(issue => WorkLedgerRules.Blocks(issue.RuleKey))
        ];
    }

    private WorkAllocationOptions Framed(string workId)
    {
        return _scale.Options(workId);
    }

    public void Settle(string workId)
    {
        _watermarks.SettleAll(workId);
    }

    public void Align(string workId, WorkLagging aligned)
    {
        _watermarks.Align(aligned, workId);
    }

    public void Declared(string workId, string domainKey, IReadOnlyList<string> entryIds)
    {
        if (entryIds.Count == 0)
        {
            return;
        }

        foreach (WorkDomainRow domain in Design)
        {
            if (!WorkDomains.Requires(domain.Key).Contains(domainKey, StringComparer.Ordinal)
                || _storage.Entries(workId, domain.Key).Count == 0)
            {
                continue;
            }

            _watermarks.Align(new WorkLagging(domain.Key, domainKey, entryIds), workId);
        }
    }

    private IReadOnlyList<WorkLagging> Lagging(string workId)
    {
        List<WorkLagging> lagging = [];

        foreach (WorkDomainRow domain in Design)
        {
            if (_storage.Entries(workId, domain.Key).Count == 0)
            {
                continue;
            }

            lagging.AddRange(_watermarks.Lagging(workId, domain.Key));
        }

        return lagging;
    }

    public IReadOnlyList<WorkBlankRow> Blanks(string workId)
    {
        List<WorkBlankRow> blanks = [];

        foreach (WorkDomainRow domain in Design)
        {
            if (!WorkFields.Pairs(domain.Key))
            {
                continue;
            }

            IReadOnlyDictionary<string, string> titles = Titles(workId, domain.Key);

            foreach (WorkIndexEntry entry in _storage.Entries(workId, domain.Key))
            {
                IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(workId, domain.Key, entry.Id);

                foreach (WorkReciprocalField field in WorkFields.Reciprocals(domain.Key))
                {
                    if (!fields.TryGetValue(field.Key, out JsonElement value))
                    {
                        continue;
                    }

                    blanks.AddRange(field.IsTabled
                        ? Tabled(domain.Key, entry, field, value, titles)
                        : Flat(domain.Key, entry, field, value, fields, titles));
                }
            }
        }

        return blanks;
    }

    private static IEnumerable<WorkBlankRow> Tabled(
        string domainKey,
        WorkIndexEntry entry,
        WorkReciprocalField field,
        JsonElement value,
        IReadOnlyDictionary<string, string> titles)
    {
        if (value.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (JsonElement row in value.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object
                || row.TryGetProperty(field.Row.Key, out JsonElement held) is false
                || WorkMerge.Words(held).FirstOrDefault() is not { Length: > 0 } target)
            {
                continue;
            }

            if (Said(field, row))
            {
                continue;
            }

            yield return new WorkBlankRow(domainKey, entry.Id, entry.Title, field.Key, target)
            {
                TargetTitle = titles.TryGetValue(target, out string? named) ? named : string.Empty
            };
        }
    }

    private static bool Said(WorkReciprocalField field, JsonElement row)
    {
        foreach (WorkFieldRow child in field.Table!.Children)
        {
            if (child.Kind != WorkFieldKind.Text
                || !row.TryGetProperty(child.Key, out JsonElement held)
                || held.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            if (held.GetString()?.Trim() is { Length: > 0 })
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<WorkBlankRow> Flat(
        string domainKey,
        WorkIndexEntry entry,
        WorkReciprocalField field,
        JsonElement value,
        IReadOnlyDictionary<string, JsonElement> fields,
        IReadOnlyDictionary<string, string> titles)
    {
        if (Notes(domainKey) is not { Length: > 0 } notesKey)
        {
            yield break;
        }

        string notes = fields.TryGetValue(notesKey, out JsonElement held) && held.ValueKind == JsonValueKind.String
            ? held.GetString() ?? string.Empty
            : string.Empty;

        foreach (string target in WorkMerge.Words(value))
        {
            if (!titles.TryGetValue(target, out string? named) || named.Length == 0)
            {
                continue;
            }

            if (notes.Contains(named, StringComparison.Ordinal))
            {
                continue;
            }

            yield return new WorkBlankRow(domainKey, entry.Id, entry.Title, notesKey, target)
            {
                TargetTitle = named
            };
        }
    }

    private static string Notes(string domainKey)
    {
        return domainKey == WorkDomains.FactionKey ? "RelationNotes" : string.Empty;
    }

    public IReadOnlyList<WorkUncovered> Uncovered(string workId)
    {
        HashSet<string> cast = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry plot in _storage.Entries(workId, WorkDomains.PlotKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = _entries.Read(workId, WorkDomains.PlotKey, plot.Id);

            foreach (WorkFieldRow row in WorkFields.For(WorkDomains.PlotKey))
            {
                if (row.Kind != WorkFieldKind.Reference
                    || row.ReferenceDomainKey is not { Length: > 0 } pointed
                    || pointed == WorkDomains.PlotKey
                    || !fields.TryGetValue(row.Key, out JsonElement value))
                {
                    continue;
                }

                foreach (string id in WorkMerge.Words(value))
                {
                    cast.Add(id);
                }
            }
        }

        List<WorkUncovered> uncovered = [];

        foreach (string domainKey in Covered)
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
            {
                if (entry.Background || Extra(domainKey, entry) || cast.Contains(entry.Id))
                {
                    continue;
                }

                uncovered.Add(new WorkUncovered(domainKey, entry.Id, entry.Title));
            }
        }

        return uncovered;
    }

    private static bool Extra(string domainKey, WorkIndexEntry entry)
    {
        return domainKey == WorkDomains.CharacterKey
            && string.Equals(entry.CategoryKey, ExtraCategory, StringComparison.Ordinal);
    }

    private IReadOnlyDictionary<string, string> Titles(string workId, string domainKey)
    {
        Dictionary<string, string> titles = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
        {
            titles[entry.Id] = entry.Title;
        }

        return titles;
    }

    public const string ExtraCategory = "Extra";

    public static IReadOnlyList<string> Covered { get; } =
    [
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey
    ];

    private static IReadOnlyList<WorkDomainRow> Design { get; } =
    [
        .. new[] { WorkDomains.WorldKey, WorkDomains.CharacterKey, WorkDomains.FactionKey, WorkDomains.PlaceKey }
            .Select(WorkDomains.Find)
            .OfType<WorkDomainRow>()
    ];
}
