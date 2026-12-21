using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkDispatchResult(int Records, int Overdue)
{
    public static WorkDispatchResult Empty { get; } = new(0, 0);

    public int Archived { get; init; }

    public int Issues { get; init; }
}

public sealed class WorkDispatch
{
    private static readonly string[] Timed =
    [
        WorkLedger.ForeshadowingsKey,
        WorkLedger.PledgesKey,
        WorkLedger.DeadlinesKey
    ];

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkEntities _entities;

    private readonly WorkMemory _memory;

    private readonly WorkVectors _vectors;

    private readonly WorkIssues _issues;

    public WorkDispatch(
        WorkStorage storage,
        WorkEntries entries,
        WorkLedgerStore ledger,
        WorkEntities entities,
        WorkMemory memory,
        WorkVectors vectors,
        WorkIssues issues)
    {
        _storage = storage;
        _entries = entries;
        _ledger = ledger;
        _entities = entities;
        _memory = memory;
        _vectors = vectors;
        _issues = issues;
    }

    public async Task<WorkDispatchResult> RunAsync(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        CancellationToken token = default)
    {
        return await RunAsync(workId, chapterId, changes, string.Empty, [], token);
    }

    public async Task<WorkDispatchResult> RunAsync(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose,
        CancellationToken token = default)
    {
        return await RunAsync(workId, chapterId, changes, prose, [], token);
    }

    public async Task<WorkDispatchResult> RunAsync(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose,
        IReadOnlyList<AgentIssue> issues,
        CancellationToken token = default)
    {
        return await RunAsync(workId, chapterId, changes, prose, issues, [], token);
    }

    public async Task<WorkDispatchResult> RunAsync(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose,
        IReadOnlyList<AgentIssue> issues,
        IReadOnlyList<WorkEntityRow> appended,
        CancellationToken token = default)
    {
        WorkDispatchResult booked = await Task.Run(
            () => Run(workId, chapterId, changes, prose, issues, appended),
            token);

        if (prose.Length > 0
            && _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .FirstOrDefault(entry => entry.Id == chapterId)
                ?.ParentId is { Length: > 0 } volumeId)
        {
            await _vectors.IndexAsync(workId, volumeId, chapterId, prose, token);
        }

        return booked;
    }

    public async Task ReindexAsync(
        string workId,
        string chapterId,
        string prose,
        CancellationToken token = default)
    {
        if (prose.Length == 0
            || _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .FirstOrDefault(entry => entry.Id == chapterId)
                ?.ParentId is not { Length: > 0 } volumeId)
        {
            return;
        }

        await _vectors.IndexAsync(workId, volumeId, chapterId, prose, token);
    }

    public WorkDispatchResult Run(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes)
    {
        return Run(workId, chapterId, changes, string.Empty, []);
    }

    public WorkDispatchResult Run(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose)
    {
        return Run(workId, chapterId, changes, prose, []);
    }

    public WorkDispatchResult Run(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose,
        IReadOnlyList<AgentIssue> issues)
    {
        return Run(workId, chapterId, changes, prose, issues, []);
    }

    public WorkDispatchResult Run(
        string workId,
        string chapterId,
        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> changes,
        string prose,
        IReadOnlyList<AgentIssue> issues,
        IReadOnlyList<WorkEntityRow> appended)
    {
        WorkIndexEntry? chapter = _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId);

        if (chapter?.ParentId is not { Length: > 0 } volumeId)
        {
            throw new ArgumentException($"章节不在任何一卷下，账本没处写：{chapterId}", nameof(chapterId));
        }

        IReadOnlyDictionary<string, string> moved = _entities.Admit(workId, appended);
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> staged = new(StringComparer.Ordinal);

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in changes)
        {
            IReadOnlyList<WorkLedgerField> fields = WorkLedger.References(partitionKey);

            foreach (WorkLedgerEntry row in rows)
            {
                row.Chapter = chapterId;

                if (moved.Count > 0)
                {
                    WorkLedgerLinks.Rewire(row, fields, moved);
                }
            }

            staged[partitionKey] = rows;
        }

        Weigh(staged);

        int overdue = Overdue(workId, chapterId, staged);
        int records = staged.Values.Sum(rows => rows.Count);

        _ledger.ReplaceChapter(workId, volumeId, chapterId, staged);

        _ledger.Settle(workId, chapterId);

        _memory.Record(workId, new WorkMemorySource
        {
            Chapter = chapterId,
            Volume = volumeId,
            Prose = prose,
            Changes = staged,
            Names = _ledger.Naming(workId)
        });

        int reported = _issues.Report(workId, volumeId, chapterId, Moved(issues, moved));

        return new WorkDispatchResult(records, overdue)
        {
            Archived = Stamp(workId, volumeId, chapter),
            Issues = reported
        };
    }

    private static IReadOnlyList<AgentIssue> Moved(
        IReadOnlyList<AgentIssue> issues,
        IReadOnlyDictionary<string, string> moved)
    {
        if (moved.Count == 0)
        {
            return issues;
        }

        return
        [
            .. issues.Select(issue => issue.Arguments.Any(moved.ContainsKey)
                ? issue with
                {
                    Arguments = [.. issue.Arguments.Select(value =>
                        moved.TryGetValue(value, out string? kept) ? kept : value)]
                }
                : issue)
        ];
    }

    private int Stamp(string workId, string volumeId, WorkIndexEntry chapter)
    {
        int volume = _memory.Ordinal(workId, volumeId);

        if (volume <= 0)
        {
            return 0;
        }

        int stamped = 0;
        int number = WorkChapterNumbers.Of(chapter);

        WorkVolumePlan? row = _entries.Allocation(workId).Volumes
            .FirstOrDefault(candidate => candidate.Number == volume);

        if (row is { EndChapter: > 0 }
            && number >= row.EndChapter
            && _memory.Archive(workId, volumeId, chapter.Id))
        {
            stamped++;
        }

        if (volume > 1
            && _memory.Volume(workId, volume - 1) is { Length: > 0 } previous
            && !_memory.Holds(workId, previous)
            && _memory.Archive(workId, previous, chapter.Id))
        {
            stamped++;
        }

        return stamped;
    }

    private WorkAllocationPlan Plan(string workId)
    {
        WorkIndexEntry? outline = _storage.Entries(workId, WorkDomains.OutlineKey).FirstOrDefault();

        return outline is null
            ? WorkAllocationPlan.None
            : WorkAllocationPlan.Read(_entries.Read(workId, WorkDomains.OutlineKey, outline.Id));
    }

    private static void Weigh(Dictionary<string, IReadOnlyList<WorkLedgerEntry>> staged)
    {
        List<(WorkLedgerEntry Row, WorkLedgerImportance Weighed)> critical = [];
        StringBuilder sentence = new();

        foreach ((string partitionKey, IReadOnlyList<WorkLedgerEntry> rows) in staged)
        {
            IReadOnlyList<WorkLedgerField> plain = WorkLedger.Plain(partitionKey);

            foreach (WorkLedgerEntry row in rows)
            {
                WorkLedgerImportance said = Said(row);
                WorkLedgerImportance weighed = WorkLedgerWords.Weigh(Sentence(row, plain, sentence));
                WorkLedgerImportance kept = weighed > said ? weighed : said;

                row.Fields[WorkLedger.ImportanceField] = WorkPlaceholders.Word(kept.ToString());

                if (kept == WorkLedgerImportance.Critical)
                {
                    critical.Add((row, weighed));
                }
            }
        }

        if (critical.Count <= WorkLedgerThresholds.CriticalPerChapter)
        {
            return;
        }

        foreach ((WorkLedgerEntry row, WorkLedgerImportance _) in critical
            .OrderByDescending(pair => pair.Weighed)
            .Skip(WorkLedgerThresholds.CriticalPerChapter))
        {
            row.Fields[WorkLedger.ImportanceField] = WorkPlaceholders.Word(
                nameof(WorkLedgerImportance.Important));
        }
    }

    private static WorkLedgerImportance Said(WorkLedgerEntry row)
    {
        return Enum.TryParse(
            WorkLedgerStore.Text(row, WorkLedger.ImportanceField),
            true,
            out WorkLedgerImportance said)
                ? said
                : WorkLedgerImportance.Normal;
    }

    private static string Sentence(
        WorkLedgerEntry row,
        IReadOnlyList<WorkLedgerField> plain,
        StringBuilder sentence)
    {
        sentence.Clear();

        foreach (WorkLedgerField field in plain)
        {
            if (field.Key == WorkLedger.ImportanceField)
            {
                continue;
            }

            if (WorkLedgerStore.Text(row, field.Key) is not { Length: > 0 } text)
            {
                continue;
            }

            if (sentence.Length > 0)
            {
                sentence.Append(' ');
            }

            sentence.Append(text);
        }

        return sentence.ToString();
    }

    private int Overdue(
        string workId,
        string chapterId,
        Dictionary<string, IReadOnlyList<WorkLedgerEntry>> staged)
    {
        int now = Number(chapterId);

        if (now <= 0)
        {
            return 0;
        }

        int marked = 0;

        foreach (string partitionKey in Timed)
        {
            WorkLedgerRow partition = WorkLedger.Find(partitionKey)!;
            string anchor = WorkLedger.Anchor(partitionKey)!;
            List<WorkLedgerEntry> rows = [.. staged.TryGetValue(partitionKey, out IReadOnlyList<WorkLedgerEntry>? kept)
                ? kept
                : []];

            HashSet<string> told = new(StringComparer.Ordinal);

            foreach (WorkLedgerEntry row in rows)
            {
                told.Add(WorkLedgerStore.Text(row, anchor));
            }

            foreach (WorkLedgerFolded entity in WorkLedgerFold.Of(partition, _ledger.State(workId, partitionKey).History))
            {
                if (told.Contains(entity.Entity)
                    || Settled(partitionKey, entity.Entry)
                    || WorkLedgerStore.Text(entity.Entry, WorkLedger.OverdueField) == WorkLedger.Late
                    || !Late(entity, now))
                {
                    continue;
                }

                WorkLedgerEntry flagged = new() { Chapter = chapterId };

                flagged.Fields[anchor] = WorkPlaceholders.Word(entity.Entity);
                flagged.Fields[WorkLedger.OverdueField] = WorkPlaceholders.Word(WorkLedger.Late);
                flagged.Fields[WorkLedger.ImportanceField] = WorkPlaceholders.Word(
                    nameof(WorkLedgerImportance.Important));

                rows.Add(flagged);
                told.Add(entity.Entity);
                marked++;
            }

            if (rows.Count > 0)
            {
                staged[partitionKey] = rows;
            }
        }

        return marked;
    }

    private static bool Settled(string partitionKey, WorkLedgerEntry folded)
    {
        WorkLedgerField? ladder = WorkLedger.Ladder(partitionKey);

        return ladder is { Values.Count: > 0 }
            && WorkLedgerStore.Text(folded, ladder.Key) is { Length: > 0 } said
            && !string.Equals(said, ladder.Values[0], StringComparison.Ordinal);
    }

    private static bool Late(WorkLedgerFolded entity, int now)
    {
        int due = Whole(entity.Entry, WorkLedger.DueField);

        if (due > 0)
        {
            return now > due + WorkLedgerThresholds.OverdueGraceChapters;
        }

        int dawn = Number(entity.Rows[0].Chapter);

        return dawn > 0 && now - dawn >= WorkLedgerThresholds.DanglingChapters;
    }

    private static int Number(string chapterId)
    {
        return WorkIdentity.ChapterNumber(chapterId);
    }

    private static int Whole(WorkLedgerEntry row, string key)
    {
        return row.Fields.TryGetValue(key, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int number)
                ? number
                : 0;
    }
}
