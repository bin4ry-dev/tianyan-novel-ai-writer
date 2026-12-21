using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkPackageProgress(int Done, int Total);

public sealed record WorkPackageReport(bool Packed, int Chapters, IReadOnlyList<AgentIssue> Issues)
{
    public static WorkPackageReport Empty { get; } = new(false, 0, []);

    public int Trimmed { get; init; }

    public bool Blocked => Issues.Any(issue => issue.Severity == AgentIssueSeverity.Error);
}

public sealed class WorkPackager
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkPackages _packages;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkScope _scope;

    public WorkPackager(
        WorkStorage storage,
        WorkEntries entries,
        WorkPackages packages,
        WorkLedgerStore ledger,
        WorkScope scope)
    {
        _storage = storage;
        _entries = entries;
        _packages = packages;
        _ledger = ledger;
        _scope = scope;
    }

    public IReadOnlyList<AgentIssue> Check(string workId)
    {
        return Check(new WorkPackageReading(_storage, _entries, workId));
    }

    private IReadOnlyList<AgentIssue> Check(WorkPackageReading reading)
    {
        List<AgentIssue> issues = [];

        IReadOnlyList<WorkIndexEntry> volumes = reading.Entries(WorkDomains.VolumeKey);
        IReadOnlyList<WorkIndexEntry> chapters = reading.Entries(WorkDomains.ChapterKey);
        IReadOnlyList<WorkIndexEntry> blueprints = reading.Entries(WorkDomains.BlueprintKey);

        if (!WorkFrame.Valid(_packages.Positions.Frame(reading.WorkId))
            || volumes.Any(volume => !_packages.Positions.Valid(reading.WorkId, WorkDomains.VolumeKey, volume))
            || chapters.Any(chapter => !_packages.Positions.Valid(reading.WorkId, WorkDomains.ChapterKey, chapter))
            || blueprints.Any(blueprint => !_packages.Positions.Valid(reading.WorkId, WorkDomains.BlueprintKey, blueprint)))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.FrameChanged));
        }

        if (chapters.Count == 0)
        {
            issues.Add(WorkLedgerRules.Issue(Bare(reading)
                ? WorkLedgerRules.PackageEmptyWork
                : WorkLedgerRules.PackageNothingToPack));
        }

        References(reading, WorkDomains.VolumeKey, volumes, WorkLedgerRules.PackageVolumeReference, issues);
        References(reading, WorkDomains.ChapterKey, chapters, WorkLedgerRules.PackageChapterReference, issues);
        References(reading, WorkDomains.BlueprintKey, blueprints, WorkLedgerRules.PackageBlueprintReference, issues);

        Dictionary<int, string> numbered = [];
        Dictionary<string, WorkIndexEntry> byChapter = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in chapters)
        {
            byChapter.TryAdd(chapter.Id, chapter);

            if (chapter.ParentId is not { Length: > 0 } parent || !reading.Knows(WorkDomains.VolumeKey, parent))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageChapterWithoutVolume, chapter.Id));
            }

            int number = WorkChapterNumbers.Of(chapter);

            if (number <= 0)
            {
                continue;
            }

            if (numbered.TryGetValue(number, out string? taken))
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageDuplicateNumber,
                    WorkAllocation.Count(number),
                    string.Join("、", taken, chapter.Id)));

                continue;
            }

            numbered[number] = chapter.Id;
        }

        Dictionary<string, List<string>> planned = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry blueprint in blueprints)
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(
                WorkDomains.BlueprintKey,
                blueprint.Id);

            string chapterId = WorkPackageFields.Word(fields, WorkEntries.BlueprintChapterField);

            if (chapterId.Length == 0 || !byChapter.TryGetValue(chapterId, out WorkIndexEntry? chapter))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageBlueprintWithoutChapter, blueprint.Id));

                continue;
            }

            if (!planned.TryGetValue(chapterId, out List<string>? owned))
            {
                owned = [];
                planned[chapterId] = owned;
            }

            owned.Add(blueprint.Id);

            if (!string.Equals(blueprint.ParentId, chapter.ParentId, StringComparison.Ordinal))
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageBlueprintVolume,
                    blueprint.Id,
                    blueprint.ParentId ?? string.Empty,
                    chapterId,
                    chapter.ParentId ?? string.Empty));
            }

            IReadOnlyDictionary<string, JsonElement> owner = reading.Fields(WorkDomains.ChapterKey, chapterId);

            Contained(blueprint.Id, fields, "Pov", owner, "Characters", issues);
        }

        foreach ((string chapterId, List<string> owned) in planned)
        {
            if (owned.Count > 1)
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageBlueprintRepeated,
                    chapterId,
                    string.Join("、", owned)));
            }
        }

        foreach (WorkIndexEntry chapter in chapters)
        {
            if (!planned.ContainsKey(chapter.Id))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageChapterWithoutBlueprint, chapter.Id));
            }
        }

        Orphans(reading, chapters, issues);

        Ranged(reading, chapters, issues);

        issues.AddRange(Allocated(reading));

        return issues;
    }

    private static bool Bare(WorkPackageReading reading)
    {
        foreach (string domainKey in WorkPackages.Compiled)
        {
            if (reading.Entries(domainKey).Count > 0)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<AgentIssue> Allocated(WorkPackageReading reading)
    {
        if (!reading.PlotAllocationMatches)
        {
            return [WorkLedgerRules.Issue(WorkLedgerRules.PlotBudgetConflict)];
        }

        IReadOnlyList<WorkIndexEntry> plots = reading.Entries(WorkDomains.PlotKey);

        if (plots.Count == 0)
        {
            return [];
        }

        List<WorkPlotEvent> events = new(plots.Count);

        foreach (WorkIndexEntry plot in plots)
        {
            events.Add(WorkAllocation.Event(plot, reading.Fields(WorkDomains.PlotKey, plot.Id)));
        }

        List<AgentIssue> issues = [];
        WorkAllocationPlan? existing = Stored(reading);

        if (existing is not null)
        {
            foreach (WorkVolumePlan row in existing.Volumes)
            {
                if (row.Quotas.Any(quota => quota.Chapters < 0) || row.Settled + row.Spare != row.Chapters)
                {
                    issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.FrameChanged));
                }

                if (row.Plots.Count(id => events.Any(plot => plot.Id == id && WorkAllocation.Weight(plot, Standing(reading)) > 0)) > row.Chapters)
                {
                    issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.AllocationTooManyPlots,
                        WorkAllocation.Count(row.Number), WorkAllocation.Count(row.Chapters), WorkAllocation.Count(row.Plots.Count)));
                }
            }
        }

        issues.AddRange(Unplaced(reading, plots));

        return issues;
    }

    private static IEnumerable<AgentIssue> Unused(
        WorkPackageReading reading,
        IReadOnlyDictionary<string, HashSet<string>> staged)
    {
        foreach ((string domainKey, HashSet<string> used) in staged)
        {
            foreach (WorkIndexEntry entry in reading.Entries(domainKey))
            {
                if (entry.Background || used.Contains(entry.Id))
                {
                    continue;
                }

                yield return WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageEntityUnused,
                    WorkDomains.Find(domainKey)?.Name ?? domainKey,
                    entry.Title.Length > 0 ? entry.Title : entry.Id);
            }
        }
    }

    private static IEnumerable<AgentIssue> Unplaced(
        WorkPackageReading reading,
        IReadOnlyList<WorkIndexEntry> plots)
    {
        if (Stored(reading) is not { Volumes.Count: > 0 } stored || !stored.Volumes.Any(row => row.Plots.Count > 0))
        {
            yield break;
        }

        HashSet<string> placed = new(
            stored.Volumes.SelectMany(volume => volume.Plots),
            StringComparer.Ordinal);

        foreach (WorkIndexEntry plot in plots.Where(plot => !placed.Contains(plot.Id)))
        {
            yield return WorkLedgerRules.Issue(WorkLedgerRules.PackagePlotUnplaced, plot.Id);
        }
    }

    private static void Ranged(
        WorkPackageReading reading,
        IReadOnlyList<WorkIndexEntry> chapters,
        List<AgentIssue> issues)
    {
        if (Stored(reading) is not { Volumes.Count: > 0 } plan)
        {
            return;
        }

        IReadOnlyList<WorkIndexEntry> volumes = reading.Entries(WorkDomains.VolumeKey);
        HashSet<int> present = WorkChapterNumbers.Present(chapters);

        foreach (WorkVolumePlan row in plan.Volumes)
        {
            if (WorkChapterNumbers.Missing(row, present) is { Count: > 0 } missing)
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageChapterGap,
                    WorkAllocation.Count(row.Number),
                    WorkSlotPlan.Join(missing)));
            }
        }

        foreach (WorkIndexEntry chapter in chapters)
        {
            int number = WorkChapterNumbers.Of(chapter);

            if (number <= 0 || chapter.ParentId is not { Length: > 0 } parent)
            {
                continue;
            }

            int ordinal = Ordinal(volumes, parent);

            if (ordinal == 0
                || plan.Volumes.FirstOrDefault(row => row.Number == ordinal) is not { } owner)
            {
                continue;
            }

            if (number < owner.StartChapter || number > owner.EndChapter)
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PackageChapterOutsideVolume,
                    chapter.Id,
                    WorkAllocation.Count(number),
                    WorkAllocation.Count(owner.Number),
                    string.Concat(
                        WorkAllocation.Count(owner.StartChapter),
                        "-",
                        WorkAllocation.Count(owner.EndChapter))));
            }
        }
    }

    private static int Ordinal(IReadOnlyList<WorkIndexEntry> volumes, string volumeId)
    {
        return volumes.Any(volume => volume.Id == volumeId) ? WorkFrame.Volume(volumeId) : 0;
    }

    private static WorkAllocationPlan? Stored(WorkPackageReading reading)
    {
        return reading.Frame;
    }

    private static WorkAllocationOptions Standing(WorkPackageReading reading)
    {
        return Stored(reading) is not { Volumes.Count: > 0 } stored
            ? new WorkAllocationOptions()
            : new WorkAllocationOptions
            {
                AskedChapters = stored.TotalChapters,
                AskedVolumes = stored.TotalVolumes
            };
    }

    public async Task<WorkPackageReport> PackAsync(
        string workId,
        IProgress<WorkPackageProgress>? progress = null,
        CancellationToken token = default)
    {
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return WorkPackageReport.Empty;
        }

        await _gate.WaitAsync(token);

        try
        {
            return await Task.Run(
                () => _storage.TryWrite(workId, () => Pack(workId, progress, token), out WorkPackageReport report)
                    ? report
                    : WorkPackageReport.Empty,
                token);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ClearAsync(string workId, CancellationToken token = default)
    {
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        await _gate.WaitAsync(token);

        try
        {
            await Task.Run(() => _packages.Clear(workId), token);
        }
        finally
        {
            _gate.Release();
        }
    }

    private WorkPackageReport Pack(
        string workId,
        IProgress<WorkPackageProgress>? progress,
        CancellationToken token)
    {
        _packages.Sweep(workId);

        string fingerprint = _packages.Stamp(workId);
        WorkPackageReading reading = new(_storage, _entries, workId);
        List<AgentIssue> issues = [.. Check(reading)];

        if (issues.Any(issue => issue.Severity == AgentIssueSeverity.Error))
        {
            return new WorkPackageReport(false, 0, issues);
        }

        IReadOnlyList<WorkIndexEntry> volumes = reading.Entries(WorkDomains.VolumeKey);
        IReadOnlyList<WorkIndexEntry> chapters = reading.Entries(WorkDomains.ChapterKey);

        _packages.Stage(workId, Design(reading), Blueprints(reading));

        int done = 0;
        int total = chapters.Count;

        foreach (WorkIndexEntry volume in volumes)
        {
            token.ThrowIfCancellationRequested();

            WorkPackageContent content = new() { Volume = volume.Id };

            content.Design = WorkPackageFields.Row(
                WorkDomains.VolumeKey,
                volume,
                reading.Fields(WorkDomains.VolumeKey, volume.Id),
                Wanted(WorkDomains.VolumeKey));

            foreach (WorkIndexEntry chapter in chapters)
            {
                if (chapter.ParentId != volume.Id)
                {
                    continue;
                }

                token.ThrowIfCancellationRequested();

                content.Slices.Add(Slice(reading, volume.Id, chapter));

                progress?.Report(new WorkPackageProgress(++done, total));
            }

            Elements(reading, content);

            _packages.Stage(workId, content);

            issues.AddRange(Verify(reading, volume.Id));
        }

        if (issues.Any(issue => issue.Severity == AgentIssueSeverity.Error))
        {
            _packages.Sweep(workId);

            return new WorkPackageReport(false, 0, issues);
        }

        if (fingerprint != _packages.Stamp(workId))
        {
            _packages.Sweep(workId);

            return new WorkPackageReport(false, 0, [WorkLedgerRules.Issue(WorkLedgerRules.FrameChanged)]);
        }

        WorkPackageManifest manifest = new()
        {
            PackedAt = DateTimeOffset.UtcNow,
            Stamp = _packages.Stamp(workId),
            ScaleStamp = _packages.Positions.ScaleStamp(workId),
            Volumes = [.. volumes.Select(volume => volume.Id)],
            Chapters = chapters.Count
        };

        foreach (string domainKey in WorkPackages.Compiled)
        {
            manifest.Fingerprints[domainKey] = _packages.DomainStamp(workId, domainKey);
            manifest.Domains[domainKey] = _packages.Touched(workId, domainKey);
            manifest.Counts[domainKey] = _packages.Count(workId, domainKey);
        }

        _packages.Promote(workId, manifest);

        return new WorkPackageReport(true, chapters.Count, issues) { Trimmed = _ledger.Trim(workId) };
    }

    private IReadOnlyList<AgentIssue> Verify(WorkPackageReading reading, string volumeId)
    {
        List<AgentIssue> issues = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (string id in _packages.StagedIds(reading.WorkId, volumeId))
        {
            if (!seen.Add(id) || reading.Knows(id.Split('-')[0], id))
            {
                continue;
            }

            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageStagingMismatch, volumeId, id));
        }

        return issues;
    }

    private static WorkPackageDesign Design(WorkPackageReading reading)
    {
        WorkPackageDesign design = new();

        foreach (WorkIndexEntry character in reading.Entries(WorkDomains.CharacterKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(
                WorkDomains.CharacterKey,
                character.Id);

            design.Characters.Add(WorkPackageFields.Row(
                WorkDomains.CharacterKey,
                character,
                fields,
                ["HairColor", "EyeColor", "Appearance", "Personality"]));
        }

        foreach (WorkIndexEntry world in reading.Entries(WorkDomains.WorldKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.WorldKey, world.Id);

            design.Rules.Add(WorkPackageFields.Row(WorkDomains.WorldKey, world, fields, ["HardRules"]));
        }

        foreach (WorkIndexEntry place in reading.Entries(WorkDomains.PlaceKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.PlaceKey, place.Id);

            design.Places.Add(WorkPackageFields.Row(
                WorkDomains.PlaceKey,
                place,
                fields,
                ["Description", "Environment", "Features", "Dangers"]));
        }

        foreach (WorkIndexEntry outline in reading.Entries(WorkDomains.OutlineKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.OutlineKey, outline.Id);

            design.Outline.Add(WorkPackageFields.Row(
                WorkDomains.OutlineKey,
                outline,
                fields,
                Wanted(WorkDomains.OutlineKey)));
        }

        foreach (WorkIndexEntry material in reading.Entries(WorkDomains.MaterialKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.MaterialKey, material.Id);

            design.Materials.Add(WorkPackageFields.Row(
                WorkDomains.MaterialKey,
                material,
                fields,
                Wanted(WorkDomains.MaterialKey)));
        }

        return design;
    }

    private static IReadOnlyList<string> Wanted(string domainKey)
    {
        return
        [
            .. WorkFields
                .For(domainKey)
                .Where(field => field.Kind != WorkFieldKind.Reference)
                .Select(field => field.Key)
        ];
    }

    private static WorkPackageBlueprints Blueprints(WorkPackageReading reading)
    {
        WorkPackageBlueprints blueprints = new();

        foreach (WorkIndexEntry blueprint in reading.Entries(WorkDomains.BlueprintKey))
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(
                WorkDomains.BlueprintKey,
                blueprint.Id);

            blueprints.Rows.Add(WorkPackageFields.Row(WorkDomains.BlueprintKey, blueprint, fields, [.. fields.Keys]));
        }

        return blueprints;
    }

    private static WorkPackageSlice Slice(WorkPackageReading reading, string volumeId, WorkIndexEntry chapter)
    {
        IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.ChapterKey, chapter.Id);
        IReadOnlyList<string> blueprints = reading.Planned(chapter.Id);

        List<string> cast = [];

        foreach (string id in blueprints)
        {
            IReadOnlyDictionary<string, JsonElement> planned = reading.Fields(WorkDomains.BlueprintKey, id);

            cast.AddRange(WorkPackageFields.Words(planned, "Pov"));
        }

        WorkPackageSlice slice = new()
        {
            Chapter = chapter.Id,
            Volume = volumeId,
            Number = WorkChapterNumbers.Of(chapter),
            Title = chapter.Title,
            Plan = WorkPackageFields.Row(WorkDomains.ChapterKey, chapter, fields, Wanted(WorkDomains.ChapterKey)),
            Characters = [.. WorkPackageFields.Words(fields, "Characters").Concat(cast).Distinct(StringComparer.Ordinal)],
            Factions = [.. WorkPackageFields.Words(fields, "Factions").Distinct(StringComparer.Ordinal)],
            Places = [.. WorkPackageFields.Words(fields, "Places").Distinct(StringComparer.Ordinal)],
            Blueprints = [.. blueprints]
        };

        slice.Roster =
        [
            .. WorkPackageFields.Words(fields, "Characters").Concat(WorkPackageFields.Words(fields, "Factions")).Distinct(StringComparer.Ordinal)
        ];

        HashSet<string> casting = [.. slice.Characters];

        foreach (WorkPackageReading.WorkPackagePlot plot in reading.Plots())
        {
            if (!plot.Characters.Any(casting.Contains))
            {
                continue;
            }

            slice.Plots.Add(plot.Id);

            if (plot.Conflicted)
            {
                slice.Conflicts.Add(plot.Id);
            }

            if (plot.Setup)
            {
                slice.ForeshadowSetups.Add(plot.Id);
            }
            else if (plot.Payoff)
            {
                slice.ForeshadowPayoffs.Add(plot.Id);
            }
        }

        return slice;
    }

    private static void Elements(WorkPackageReading reading, WorkPackageContent content)
    {
        Gather(reading, WorkDomains.CharacterKey, content, slice => slice.Characters);
        Gather(reading, WorkDomains.FactionKey, content, slice => slice.Factions);
        Gather(reading, WorkDomains.PlaceKey, content, slice => slice.Places);
        Gather(reading, WorkDomains.PlotKey, content, slice => slice.Plots);
    }

    private static void Gather(
        WorkPackageReading reading,
        string domainKey,
        WorkPackageContent content,
        Func<WorkPackageSlice, IReadOnlyList<string>> pick)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);

        foreach (WorkPackageSlice slice in content.Slices)
        {
            foreach (string id in pick(slice))
            {
                ids.Add(id);
            }
        }

        if (ids.Count == 0)
        {
            return;
        }

        List<WorkPackageRow> rows = [];

        foreach (WorkIndexEntry entry in reading.Entries(domainKey))
        {
            if (!ids.Contains(entry.Id))
            {
                continue;
            }

            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(domainKey, entry.Id);

            rows.Add(WorkPackageFields.Row(domainKey, entry, fields, [.. fields.Keys]));
        }

        content.Elements[domainKey] = rows;
    }

    private static void References(
        WorkPackageReading reading,
        string domainKey,
        IReadOnlyList<WorkIndexEntry> rows,
        string ruleKey,
        List<AgentIssue> issues)
    {
        foreach (WorkIndexEntry row in rows)
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(domainKey, row.Id);

            foreach (WorkFieldRow field in WorkFields.For(domainKey))
            {
                if (field.Kind != WorkFieldKind.Reference)
                {
                    continue;
                }

                foreach (string id in WorkPackageFields.Words(fields, field.Key))
                {
                    if (reading.Knows(field.ReferenceDomainKey!, id))
                    {
                        continue;
                    }

                    issues.Add(WorkLedgerRules.Issue(ruleKey, row.Id, id));
                }
            }
        }
    }

    private static void Orphans(
        WorkPackageReading reading,
        IReadOnlyList<WorkIndexEntry> chapters,
        List<AgentIssue> issues)
    {
        HashSet<string> cast = [];
        Dictionary<string, HashSet<string>> staged = new(StringComparer.Ordinal)
        {
            [WorkDomains.CharacterKey] = new HashSet<string>(StringComparer.Ordinal),
            [WorkDomains.FactionKey] = new HashSet<string>(StringComparer.Ordinal),
            [WorkDomains.PlaceKey] = new HashSet<string>(StringComparer.Ordinal)
        };

        foreach (WorkIndexEntry chapter in chapters)
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.ChapterKey, chapter.Id);

            IReadOnlyList<string> mentioned = WorkPackageFields.Words(fields, "Characters");
            IReadOnlyList<string> factions = WorkPackageFields.Words(fields, "Factions");
            IReadOnlyList<string> places = WorkPackageFields.Words(fields, "Places");

            bool empty = mentioned.Count == 0 && factions.Count == 0 && places.Count == 0;

            if (empty)
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageEmptyChapter, chapter.Id));

                continue;
            }

            foreach (string id in mentioned)
            {
                cast.Add(id);
                staged[WorkDomains.CharacterKey].Add(id);
            }

            foreach (string id in factions)
            {
                staged[WorkDomains.FactionKey].Add(id);
            }

            foreach (string id in places)
            {
                staged[WorkDomains.PlaceKey].Add(id);
            }
        }

        issues.AddRange(Unused(reading, staged));

        IReadOnlyList<WorkIndexEntry> plots = reading.Entries(WorkDomains.PlotKey);
        HashSet<string> revealed = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry plot in plots)
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.PlotKey, plot.Id);

            if (WorkPackageFields.Word(fields, "EventType") != WorkPlotFields.ForeshadowReveal)
            {
                continue;
            }

            foreach (string id in WorkPackageFields.Words(fields, "Prerequisites"))
            {
                revealed.Add(id);
            }
        }

        foreach (WorkIndexEntry plot in plots)
        {
            IReadOnlyDictionary<string, JsonElement> fields = reading.Fields(WorkDomains.PlotKey, plot.Id);

            if (WorkPackageFields.Word(fields, "EventType") == WorkPlotFields.ForeshadowSetup && !revealed.Contains(plot.Id))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageForeshadowNeverPaid, plot.Id));
            }

            if (WorkPackageFields.Conflicted(fields) && !WorkPackageFields.Casts(fields, cast))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageConflictNeverTouched, plot.Id));
            }
        }
    }

    private static void Contained(
        string blueprintId,
        IReadOnlyDictionary<string, JsonElement> blueprint,
        string blueprintField,
        IReadOnlyDictionary<string, JsonElement> chapter,
        string chapterField,
        List<AgentIssue> issues)
    {
        IReadOnlyList<string> declared = WorkPackageFields.Words(chapter, chapterField);

        foreach (string id in WorkPackageFields.Words(blueprint, blueprintField))
        {
            if (!declared.Contains(id, StringComparer.Ordinal))
            {
                issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PackageBeyondChapter, blueprintId, id));
            }
        }
    }
}
