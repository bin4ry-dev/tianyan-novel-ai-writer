using System;
using System.Collections.Generic;
using System.Text.Json;

namespace TY.Modules.Works;

internal sealed class WorkPackageReading
{
    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly Dictionary<string, IReadOnlyDictionary<string, JsonElement>> _fields =
        new(StringComparer.Ordinal);

    private readonly Dictionary<string, HashSet<string>> _ids = new(StringComparer.Ordinal);

    private Dictionary<string, List<string>>? _planned;

    private IReadOnlyList<WorkPackagePlot>? _plots;

    private IReadOnlyList<WorkIndexEntry>? _plotEntries;

    internal sealed record WorkPackagePlot(string Id, IReadOnlyList<string> Characters, bool Conflicted, bool Setup, bool Payoff);

    public IReadOnlyList<WorkPackagePlot> Plots()
    {
        IReadOnlyList<WorkIndexEntry> entries = Entries(WorkDomains.PlotKey);

        if (_plots is not null && ReferenceEquals(_plotEntries, entries))
        {
            return _plots;
        }

        List<WorkPackagePlot> plots = [];

        foreach (WorkIndexEntry entry in entries)
        {
            IReadOnlyDictionary<string, JsonElement> fields = Fields(WorkDomains.PlotKey, entry.Id);
            List<string> characters = [.. WorkPackageFields.Words(fields, "Characters")];
            string pov = WorkPackageFields.Word(fields, "PovCharacter");

            if (pov.Length > 0)
            {
                characters.Add(pov);
            }

            string kind = WorkPackageFields.Word(fields, "EventType");
            bool resolved = kind.Length == 0 && WorkPackageFields.Resolved(fields);

            plots.Add(new WorkPackagePlot(
                entry.Id,
                characters,
                WorkPackageFields.Conflicted(fields),
                kind == WorkPlotFields.ForeshadowSetup || (kind.Length == 0 && !resolved),
                kind == WorkPlotFields.ForeshadowReveal || (kind.Length == 0 && resolved)));
        }

        _plots = plots;
        _plotEntries = entries;

        return plots;
    }

    public WorkPackageReading(WorkStorage storage, WorkEntries entries, string workId)
    {
        _storage = storage;
        _entries = entries;
        WorkId = workId;
    }

    public bool PlotAllocationMatches => _entries.PlotAllocationMatches(WorkId);

    public WorkAllocationPlan Frame => _entries.Allocation(WorkId);

    public string WorkId { get; }

    public IReadOnlyList<WorkIndexEntry> Entries(string domainKey)
    {
        return _storage.Entries(WorkId, domainKey);
    }

    public IReadOnlyDictionary<string, JsonElement> Fields(string domainKey, string entryId)
    {
        if (_fields.TryGetValue(entryId, out IReadOnlyDictionary<string, JsonElement>? cached))
        {
            return cached;
        }

        IReadOnlyDictionary<string, JsonElement> read = _entries.Read(WorkId, domainKey, entryId);

        _fields[entryId] = read;

        return read;
    }

    public bool Knows(string domainKey, string entryId)
    {
        if (!_ids.TryGetValue(domainKey, out HashSet<string>? ids))
        {
            ids = new HashSet<string>(StringComparer.Ordinal);

            foreach (WorkIndexEntry entry in Entries(domainKey))
            {
                ids.Add(entry.Id);
            }

            _ids[domainKey] = ids;
        }

        return ids.Contains(entryId);
    }

    public IReadOnlyList<string> Planned(string chapterId)
    {
        _planned ??= Owners();

        return _planned.TryGetValue(chapterId, out List<string>? rows) ? rows : [];
    }

    private Dictionary<string, List<string>> Owners()
    {
        Dictionary<string, List<string>> owners = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry blueprint in Entries(WorkDomains.BlueprintKey))
        {
            if (Chapter(Fields(WorkDomains.BlueprintKey, blueprint.Id)) is not { Length: > 0 } chapterId)
            {
                continue;
            }

            if (!owners.TryGetValue(chapterId, out List<string>? rows))
            {
                rows = [];
                owners[chapterId] = rows;
            }

            rows.Add(blueprint.Id);
        }

        return owners;
    }

    private static string Chapter(IReadOnlyDictionary<string, JsonElement> fields)
    {
        return fields.TryGetValue(WorkEntries.BlueprintChapterField, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString() ?? string.Empty
                : string.Empty;
    }
}
