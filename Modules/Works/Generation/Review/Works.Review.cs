using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkReviewResult(AgentReview Review, WorkCanonicalResult Canonical, string Text)
{
    public bool Passed => Review.Passed;
}

public sealed class WorkReview
{
    public const int GuardedNameChars = 2;

    private const string PrerequisitesField = "Prerequisites";

    public static IReadOnlyList<string> GuardedDomains { get; } =
    [
        WorkDomains.CharacterKey,
        WorkDomains.FactionKey,
        WorkDomains.PlaceKey
    ];

    private readonly WorkStorage _storage;

    private readonly WorkEntities _entities;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkCanonical _canonical;

    private readonly WorkEntries _entries;

    private readonly WorkManuscript _manuscript;

    private readonly IPromptCatalog _prompts;

    private readonly WorkWordGateStore _gates;

    public WorkReview(
        WorkStorage storage,
        WorkEntities entities,
        WorkLedgerStore ledger,
        WorkCanonical canonical,
        WorkEntries entries,
        WorkManuscript manuscript,
        IPromptCatalog prompts,
        WorkWordGateStore gates)
    {
        _storage = storage;
        _entities = entities;
        _ledger = ledger;
        _canonical = canonical;
        _entries = entries;
        _manuscript = manuscript;
        _prompts = prompts;
        _gates = gates;
    }

    public int Target => _prompts.TargetWords(WorkDomains.ManuscriptKey);

    public WorkReviewResult Run(string workId, string chapterId, JsonElement generated)
    {
        List<AgentIssue> shape = [];

        if (!Shaped(generated, out string text, out JsonElement changes, shape))
        {
            return new WorkReviewResult(new AgentReview(false, shape), new WorkCanonicalResult(), text);
        }

        if (WorkManuscript.Words(text) == 0)
        {
            return new WorkReviewResult(
                new AgentReview(false, [WorkLedgerRules.Issue(WorkLedgerRules.ProseEmpty)]),
                new WorkCanonicalResult(),
                text);
        }

        WorkCanonicalResult canonical = _canonical.Run(workId, chapterId, changes);
        IReadOnlyDictionary<string, WorkLedgerState> baseline = _ledger.Read(workId);

        List<AgentIssue> issues = [];

        if (WorkLedgerWords.Refused(text))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused));
        }

        issues.AddRange(canonical.Issues);
        issues.AddRange(canonical.Notes.Select(note =>
            WorkLedgerRules.Issue(WorkLedgerRules.ChangesResolved, note.Wanted, note.Resolved)));
        issues.AddRange(canonical.Dropped.Select(note => note.Fabricated
            ? WorkLedgerRules.Issue(WorkLedgerRules.ChangesUnknownEntity, note.Wanted)
            : WorkLedgerRules.Issue(WorkLedgerRules.ChangesDropped, note.Wanted, note.Target)));
        issues.AddRange(Whitelist(workId, canonical, baseline));
        issues.AddRange(Consistent(
            workId,
            canonical,
            WorkLedgerStore.Upto(_ledger.Trail(workId), chapterId)));
        issues.AddRange(Counted(text, Target));
        issues.AddRange(Repeated(workId, chapterId, text));

        canonical = Missed(workId, chapterId, text, canonical, issues, baseline, true);

        bool passed = issues.All(issue => issue.Severity != AgentIssueSeverity.Error);

        return new WorkReviewResult(new AgentReview(passed, issues), canonical, text);
    }

    public AgentReview Audit(
        string workId,
        string chapterId,
        string prose,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> declared,
        IReadOnlyDictionary<string, WorkLedgerState> baseline)
    {
        WorkCanonicalResult canonical = new() { Changes = declared };
        List<AgentIssue> issues = [];
        bool blank = WorkManuscript.Words(prose) == 0;

        if (blank)
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ProseEmpty));
        }

        if (WorkLedgerWords.Refused(prose))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused));
        }

        issues.AddRange(Whitelist(workId, canonical, baseline));
        issues.AddRange(Consistent(workId, canonical, baseline));

        if (!blank)
        {
            issues.AddRange(Counted(prose, Target));
        }

        issues.AddRange(Repeated(workId, chapterId, prose));

        Missed(workId, chapterId, prose, canonical, issues, baseline, false);

        return new AgentReview(issues.All(issue => issue.Severity != AgentIssueSeverity.Error), issues);
    }

    public AgentReview Polished(
        string workId,
        string chapterId,
        string original,
        string polished,
        IReadOnlyList<string> keep)
    {
        List<AgentIssue> issues = [];

        if (WorkManuscript.Words(polished) == 0)
        {
            return new AgentReview(false, [WorkLedgerRules.Issue(WorkLedgerRules.ProseEmpty)]);
        }

        if (Unchanged(original, polished))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.PolishUnchanged));
        }

        if (WorkLedgerWords.Refused(polished))
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ProseRefused));
        }

        issues.AddRange(Sized(original, polished));
        issues.AddRange(Counted(polished, Target));
        issues.AddRange(Repeated(workId, chapterId, polished));
        issues.AddRange(Kept(original, polished, keep));
        issues.AddRange(Paragraphed(original, polished));

        return new AgentReview(issues.All(issue => issue.Severity != AgentIssueSeverity.Error), issues);
    }

    public static int Paragraphs(string prose)
    {
        int counted = 0;
        int sized = 0;

        for (int index = 0; index < prose.Length; index++)
        {
            char letter = prose[index];

            if (letter == '\n')
            {
                if (sized > 0)
                {
                    counted++;
                }

                sized = 0;

                continue;
            }

            if (!char.IsWhiteSpace(letter))
            {
                sized++;
            }
        }

        return sized > 0 ? counted + 1 : counted;
    }

    public static bool Unchanged(string original, string polished)
    {
        int left = 0;
        int right = 0;

        while (true)
        {
            while (left < original.Length && char.IsWhiteSpace(original[left]))
            {
                left++;
            }

            while (right < polished.Length && char.IsWhiteSpace(polished[right]))
            {
                right++;
            }

            if (left == original.Length || right == polished.Length)
            {
                return left == original.Length && right == polished.Length;
            }

            if (original[left] != polished[right])
            {
                return false;
            }

            left++;
            right++;
        }
    }

    private static IReadOnlyList<AgentIssue> Paragraphed(string original, string polished)
    {
        int before = Paragraphs(original);
        int after = Paragraphs(polished);

        return before > 1 && after < before
            ?
            [
                WorkLedgerRules.Issue(
                    WorkLedgerRules.PolishMerged,
                    WorkAllocation.Count(after),
                    WorkAllocation.Count(before))
            ]
            : [];
    }

    private IReadOnlyList<AgentIssue> Sized(string original, string polished)
    {
        WorkWordGates gates = _gates.Current;

        if (!gates.PolishGated)
        {
            return [];
        }

        int before = WorkManuscript.Words(original);

        if (before <= WorkLedgerThresholds.PolishGuardChars)
        {
            return [];
        }

        int after = WorkManuscript.Words(polished);

        if (after < gates.PolishWordFloor(before))
        {
            return
            [
                WorkLedgerRules.Issue(
                    WorkLedgerRules.PolishShrunk,
                    WorkAllocation.Count(after),
                    WorkAllocation.Count(before))
            ];
        }

        if (after > gates.PolishWordCeiling(before))
        {
            return
            [
                WorkLedgerRules.Issue(
                    WorkLedgerRules.PolishOverflow,
                    WorkAllocation.Count(after),
                    WorkAllocation.Count(before),
                    WorkAllocation.Percent(after - before, before))
            ];
        }

        return [];
    }

    private static IReadOnlyList<AgentIssue> Kept(
        string original,
        string polished,
        IReadOnlyList<string> keep)
    {
        List<AgentIssue> issues = [];

        foreach (string name in keep)
        {
            if (name.Length < GuardedNameChars)
            {
                continue;
            }

            int before = WorkManuscript.Occurrences(original, name);
            int after = WorkManuscript.Occurrences(polished, name);

            if (before > 0 && after < before)
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.PolishDropped,
                    name,
                    WorkAllocation.Count(after),
                    WorkAllocation.Count(before)));
            }
        }

        return issues;
    }

    public IReadOnlyList<string> Guarded(
        string workId,
        string prose,
        IReadOnlyList<WorkEntityRow>? pending = null)
    {
        List<string> guarded = [];

        if (prose.Length == 0)
        {
            return guarded;
        }

        foreach (string domainKey in GuardedDomains)
        {
            foreach (WorkIndexEntry entry in _storage.Entries(workId, domainKey))
            {
                Guard(guarded, entry.Title, prose);
            }
        }

        foreach (WorkEntityRow row in _entities.All(workId).Concat(pending ?? Array.Empty<WorkEntityRow>()))
        {
            Guard(guarded, row.Name, prose);
        }

        return guarded;
    }

    private static void Guard(List<string> guarded, string name, string prose)
    {
        if (name.Length >= GuardedNameChars
            && prose.Contains(name, StringComparison.Ordinal)
            && !guarded.Contains(name, StringComparer.Ordinal))
        {
            guarded.Add(name);
        }
    }

    private WorkCanonicalResult Missed(
        string workId,
        string chapterId,
        string text,
        WorkCanonicalResult canonical,
        List<AgentIssue> issues,
        IReadOnlyDictionary<string, WorkLedgerState> baseline,
        bool patch)
    {
        if (WorkManuscript.Words(text) == 0)
        {
            return canonical;
        }

        Dictionary<string, List<WorkLedgerEntry>> patched = new(StringComparer.Ordinal);

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in canonical.Changes)
        {
            patched[partitionKey] = [.. rows];
        }

        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);
        bool grew = false;

        foreach ((string partitionKey, string entityId) in Watched(baseline))
        {
            if (!names.TryGetValue(entityId, out string? name)
                || name.Length < 2
                || !text.Contains(name, StringComparison.Ordinal))
            {
                continue;
            }

            if (Mentioned(patched, partitionKey, entityId))
            {
                continue;
            }

            WorkLedgerRow partition = WorkLedger.Find(partitionKey)!;

            if (!Patchable(partitionKey))
            {
                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.ChangesMissedReport,
                    name,
                    partition.Name));

                continue;
            }

            if (!patch)
            {
                continue;
            }

            WorkLedgerEntry added = new() { Chapter = chapterId };

            added.Fields[WorkLedger.Anchor(partitionKey)!] = WorkPlaceholders.Word(entityId);
            added.Fields[WorkLedger.ImportanceField] = WorkPlaceholders.Word(
                nameof(WorkLedgerImportance.Normal));

            if (!patched.TryGetValue(partitionKey, out List<WorkLedgerEntry>? rows))
            {
                rows = [];
                patched[partitionKey] = rows;
            }

            rows.Add(added);
            grew = true;

            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ChangesPatched, name, partition.Name));
        }

        if (!grew)
        {
            return canonical;
        }

        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> merged = new(StringComparer.Ordinal);

        foreach ((string partitionKey, List<WorkLedgerEntry> rows) in patched)
        {
            if (rows.Count > 0)
            {
                merged[partitionKey] = rows;
            }
        }

        return canonical with { Changes = merged };
    }

    private static bool Patchable(string partitionKey)
    {
        return partitionKey is WorkLedger.CharacterStatesKey
            or WorkLedger.FactionStatesKey
            or WorkLedger.PlaceStatesKey;
    }

    private static bool Mentioned(
        Dictionary<string, List<WorkLedgerEntry>> changes,
        string partitionKey,
        string entityId)
    {
        if (!changes.TryGetValue(partitionKey, out List<WorkLedgerEntry>? rows))
        {
            return false;
        }

        string? anchor = WorkLedger.Anchor(partitionKey);

        return anchor is not null
            && rows.Any(row => string.Equals(
                WorkLedgerStore.Text(row, anchor),
                entityId,
                StringComparison.Ordinal));
    }

    private static IEnumerable<(string PartitionKey, string EntityId)> Watched(
        IReadOnlyDictionary<string, WorkLedgerState> baseline)
    {
        foreach ((string partitionKey, WorkLedgerState state) in baseline)
        {
            foreach (string entityId in state.Current.Keys)
            {
                yield return (partitionKey, entityId);
            }
        }
    }

    private static bool Shaped(
        JsonElement generated,
        out string text,
        out JsonElement changes,
        List<AgentIssue> issues)
    {
        text = string.Empty;
        changes = default;

        if (generated.ValueKind != JsonValueKind.Object
            || !generated.TryGetProperty(WorkChanges.TextField, out JsonElement prose)
            || prose.ValueKind != JsonValueKind.String
            || !generated.TryGetProperty(WorkChanges.ChangesField, out changes)
            || changes.ValueKind != JsonValueKind.Object)
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.ChangesShapeBroken));

            return false;
        }

        text = prose.GetString() ?? string.Empty;

        JsonElement carried = changes;

        List<string> absent =
        [
            .. WorkLedger.Keys.Where(key => !carried.TryGetProperty(key, out _))
        ];

        if (absent.Count > 0)
        {
            issues.Add(WorkLedgerRules.Issue(
                WorkLedgerRules.ChangesPartitionMissing,
                string.Join("、", absent)));

            return false;
        }

        return true;
    }

    private IReadOnlyList<AgentIssue> Whitelist(
        string workId,
        WorkCanonicalResult canonical,
        IReadOnlyDictionary<string, WorkLedgerState> ledger)
    {
        List<AgentIssue> issues = [];
        Dictionary<string, HashSet<string>> known = new(StringComparer.Ordinal);

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in canonical.Changes)
        {
            foreach (WorkLedgerField field in WorkLedger.References(partitionKey))
            {
                foreach (WorkLedgerEntry row in rows)
                {
                    foreach (string id in Ids(row, field))
                    {
                        if (Known(workId, field.ReferenceKey ?? string.Empty, id, canonical.Appended, known))
                        {
                            continue;
                        }

                        issues.Add(Remembered(ledger, id)
                            ? WorkLedgerRules.Issue(WorkLedgerRules.EntityMissing, id)
                            : WorkLedgerRules.Issue(WorkLedgerRules.ChangesUnknownEntity, id));
                    }
                }
            }
        }

        return issues;
    }

    private static bool Remembered(IReadOnlyDictionary<string, WorkLedgerState> ledger, string id)
    {
        foreach (WorkLedgerState state in ledger.Values)
        {
            if (state.Current.ContainsKey(id))
            {
                return true;
            }
        }

        return false;
    }

    private bool Known(
        string workId,
        string target,
        string id,
        IReadOnlyList<WorkEntityRow> pending,
        Dictionary<string, HashSet<string>> known)
    {
        if (!known.TryGetValue(target, out HashSet<string>? ids))
        {
            ids = new HashSet<string>(StringComparer.Ordinal);

            if (!WorkLedger.IsRegistry(target))
            {
                foreach (WorkIndexEntry entry in _storage.Entries(workId, target))
                {
                    ids.Add(entry.Id);
                }
            }

            if (WorkLedger.Storing(target) is { Length: > 0 } kind)
            {
                foreach (WorkEntityRow row in _entities.All(workId).Concat(pending))
                {
                    if (string.Equals(row.Kind, kind, StringComparison.Ordinal))
                    {
                        ids.Add(row.Id);
                    }
                }
            }

            known[target] = ids;
        }

        return ids.Contains(id);
    }

    private IReadOnlyList<AgentIssue> Consistent(
        string workId,
        WorkCanonicalResult canonical,
        IReadOnlyDictionary<string, WorkLedgerState> prior)
    {
        return WorkConsistency.Check(canonical.Changes, prior, plotId => Prerequisites(workId, plotId));
    }

    private IReadOnlyList<string> Prerequisites(string workId, string plotId)
    {
        if (!_storage.Entries(workId, WorkDomains.PlotKey).Any(entry => entry.Id == plotId)
            || !_entries.Read(workId, WorkDomains.PlotKey, plotId).TryGetValue(PrerequisitesField, out JsonElement value)
            || value.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return
        [
            .. value
                .EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .Where(id => id.Length > 0)
        ];
    }

    private IReadOnlyList<AgentIssue> Counted(string text, int target)
    {
        WorkWordGates gates = _gates.Current;

        if (!gates.ProseChecked)
        {
            return [];
        }

        int words = WorkManuscript.Words(text);

        if (target <= 0)
        {
            return [];
        }

        return words < gates.Floor(target)
            || words > gates.Ceiling(target)
            ?
            [
                WorkLedgerRules.Issue(
                    WorkLedgerRules.WordCountOff,
                    WorkAllocation.Count(words),
                    WorkAllocation.Count(target))
            ]
            : [];
    }

    private IReadOnlyList<AgentIssue> Repeated(string workId, string chapterId, string text)
    {
        return WorkManuscript.Words(text) == 0 ? [] : WorkRepetition.Issues(text, Ahead(workId, chapterId));
    }

    private string Ahead(string workId, string chapterId)
    {
        foreach (string earlier in _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .Select(entry => entry.Id)
            .Where(id => string.CompareOrdinal(id, chapterId) < 0)
            .OrderByDescending(id => id, StringComparer.Ordinal))
        {
            if (_manuscript.Read(workId, earlier) is { Length: > 0 } prose)
            {
                return prose;
            }
        }

        return string.Empty;
    }

    private static IReadOnlyList<string> Ids(WorkLedgerEntry entry, WorkLedgerField field)
    {
        if (!entry.Fields.TryGetValue(field.Key, out JsonElement value))
        {
            return [];
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() is { Length: > 0 } single ? [single] : [];
        }

        return value.ValueKind != JsonValueKind.Array
            ? []
            :
            [
                .. value
                    .EnumerateArray()
                    .Where(item => item.ValueKind == JsonValueKind.String)
                    .Select(item => item.GetString()!)
                    .Where(text => text.Length > 0)
            ];
    }
}
