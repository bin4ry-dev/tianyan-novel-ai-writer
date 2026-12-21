using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public enum WorkRecallTier
{
    Full,
    Lean,
    Digest
}

public sealed record WorkRecallSource
{
    public string Chapter { get; init; } = string.Empty;

    public string Volume { get; init; } = string.Empty;

    public WorkAllocationPlan Plan { get; init; } = WorkAllocationPlan.None;

    public int Words { get; init; }

    public IReadOnlyList<string> Recall { get; init; } = [];

    public IReadOnlyList<string> FirstSight { get; init; } = [];
}

public sealed class WorkRecall
{
    private readonly WorkMemory _memory;

    private readonly WorkSchemas _schemas;

    private readonly IAgentBudgets _budgets;

    public WorkRecall(WorkMemory memory, WorkSchemas schemas, IAgentBudgets budgets)
    {
        _memory = memory;
        _schemas = schemas;
        _budgets = budgets;
    }

    public int Window(int words)
    {
        AgentBudget budget = _budgets.Domains;

        if (!budget.IsKnown)
        {
            return 0;
        }

        int fits = (int)(budget.InputTokens * budget.Threshold) / Chapter(words);

        return Math.Max(0, Math.Min(budget.Rounds, fits) - WorkLedgerThresholds.HistoryReserve);
    }

    public int History(int words)
    {
        return Window(words) * Chapter(words);
    }

    private static int Chapter(int words)
    {
        return Math.Max(
            1,
            WorkTokens.ForWords(words > 0 ? words : WorkLedgerThresholds.ChapterEstimate));
    }

    public string Render(string workId, WorkRecallSource source)
    {
        return Render(workId, source, WorkRecallTier.Full);
    }

    public string Render(string workId, WorkRecallSource source, WorkRecallTier tier)
    {
        return Capture(workId, source)(tier);
    }

    public Func<WorkRecallTier, string> Capture(string workId, WorkRecallSource source)
    {
        WorkSchemaInjection labels = _schemas.Labels;
        int now = Number(source.Chapter);
        int volume = _memory.Ordinal(workId, source.Volume);
        int window = Window(source.Words);
        Dictionary<string, WorkMilestoneFile> milestones = new(StringComparer.Ordinal);
        Dictionary<string, WorkArchiveFile?> archives = new(StringComparer.Ordinal);
        Dictionary<int, string> volumes = [];
        IReadOnlyList<WorkDigestRow>? digests = null;
        Dictionary<WorkRecallTier, string> rendered = [];

        string Volume(int number)
        {
            if (!volumes.TryGetValue(number, out string? id))
            {
                id = _memory.Volume(workId, number);
                volumes[number] = id;
            }

            return id;
        }

        WorkMilestoneFile Milestone(string id)
        {
            if (!milestones.TryGetValue(id, out WorkMilestoneFile? file))
            {
                file = _memory.Milestones(workId, id);
                milestones[id] = file;
            }

            return file;
        }

        WorkArchiveFile? Archive(string id)
        {
            if (!archives.TryGetValue(id, out WorkArchiveFile? file))
            {
                file = _memory.Archived(workId, id);
                archives[id] = file;
            }

            return file;
        }

        return tier =>
        {
            if (!rendered.TryGetValue(tier, out string? text))
            {
                text = Render(source, tier, labels, now, volume, window,
                    () => digests ??= _memory.Digests(workId, source.Volume),
                    Volume, Milestone, Archive);
                rendered[tier] = text;
            }

            return text;
        };
    }

    private static string Render(
        WorkRecallSource source,
        WorkRecallTier tier,
        WorkSchemaInjection labels,
        int now,
        int volume,
        int window,
        Func<IReadOnlyList<WorkDigestRow>> digests,
        Func<int, string> volumeId,
        Func<string, WorkMilestoneFile> milestones,
        Func<string, WorkArchiveFile?> archived)
    {
        StringBuilder body = new();

        Section(
            body,
            labels.MemorySummaries,
            Capped(
                Summaries(source, now, volume, tier, window, digests),
                Ceiling(WorkLedgerThresholds.MemorySummaryChars, tier)));

        if (tier != WorkRecallTier.Digest)
        {
            Section(
                body,
                labels.MemoryMilestones,
                Capped(
                    Milestones(volume, false, tier, volumeId, milestones),
                    Ceiling(WorkLedgerThresholds.MemoryMilestoneChars, tier)));

            Section(
                body,
                labels.MemoryHighlights,
                Capped(
                    Milestones(volume, true, tier, volumeId, milestones),
                    Ceiling(WorkLedgerThresholds.MemoryHighlightChars, tier)));

            Section(
                body,
                labels.MemoryArchives,
                Capped(
                    Archives(volume, tier, volumeId, archived),
                    Ceiling(WorkLedgerThresholds.MemoryArchiveChars, tier)));
        }

        Section(
            body,
            labels.MemoryRecall,
            tier == WorkRecallTier.Full
                ? Held(
                    source.Recall,
                    WorkLedgerThresholds.RecallChapters,
                    WorkLedgerThresholds.RecallExcerpt)
                : []);

        Section(
            body,
            labels.MemoryFirstSight,
            tier == WorkRecallTier.Full
                ? Held(
                    source.FirstSight,
                    WorkLedgerThresholds.FirstSightEntries,
                    WorkLedgerThresholds.FirstSightExcerpt)
                : []);

        if (body.Length == 0)
        {
            return string.Empty;
        }

        return string.Concat(labels.Memory ?? string.Empty, Environment.NewLine, body.ToString());
    }

    private static IReadOnlyList<string> Summaries(
        WorkRecallSource source,
        int now,
        int volume,
        WorkRecallTier tier,
        int window,
        Func<IReadOnlyList<WorkDigestRow>> digests)
    {
        if (now <= 0 || volume <= 0 || source.Volume.Length == 0)
        {
            return [];
        }

        int reach = tier == WorkRecallTier.Full
            ? WorkLedgerThresholds.SummaryChapters
            : WorkLedgerThresholds.SummaryChaptersLean;
        int floor = Math.Max(1, now - reach);
        HashSet<int> anchors = Anchors(source.Plan);
        List<string> lines = [];

        foreach (WorkDigestRow row in digests())
        {
            int chapter = Number(row.Chapter);

            if (chapter <= 0 || chapter > now - window)
            {
                continue;
            }

            if (chapter < floor && !anchors.Contains(chapter))
            {
                continue;
            }

            if (lines.Count >= WorkLedgerThresholds.SummaryAnchorCeiling)
            {
                break;
            }

            lines.Add(Line(row));
        }

        return lines;
    }

    private static HashSet<int> Anchors(WorkAllocationPlan plan)
    {
        HashSet<int> anchors = [];

        foreach (WorkVolumePlan volume in plan.Volumes)
        {
            if (volume.StartChapter <= 0 || volume.EndChapter < volume.StartChapter)
            {
                continue;
            }

            anchors.Add(volume.StartChapter);
            anchors.Add(volume.EndChapter);

            for (int chapter = volume.StartChapter + WorkLedgerThresholds.SummaryAnchorStep;
                chapter < volume.EndChapter;
                chapter += WorkLedgerThresholds.SummaryAnchorStep)
            {
                anchors.Add(chapter);
            }
        }

        return anchors;
    }

    private static IReadOnlyList<string> Milestones(
        int volume,
        bool highlights,
        WorkRecallTier tier,
        Func<int, string> findVolume,
        Func<string, WorkMilestoneFile> milestones)
    {
        if (volume <= 1)
        {
            return [];
        }

        int reach = tier == WorkRecallTier.Full
            ? WorkLedgerThresholds.MilestoneVolumes
            : WorkLedgerThresholds.MilestoneVolumesLean;

        int earliest = Math.Max(1, volume - reach);
        int first = highlights ? 1 : earliest;
        int last = highlights ? earliest - 1 : volume - 1;
        List<string> lines = [];

        for (int number = first; number <= last; number++)
        {
            if (findVolume(number) is not { Length: > 0 } volumeId)
            {
                continue;
            }

            WorkMilestoneFile file = milestones(volumeId);

            lines.AddRange(highlights ? file.Highlights : file.Notes);
        }

        return lines;
    }

    private static IReadOnlyList<string> Archives(
        int volume,
        WorkRecallTier tier,
        Func<int, string> findVolume,
        Func<string, WorkArchiveFile?> archived)
    {
        if (volume <= 1)
        {
            return [];
        }

        int reach = tier == WorkRecallTier.Full
            ? WorkLedgerThresholds.ArchiveVolumes
            : WorkLedgerThresholds.ArchiveVolumesLean;

        int earliest = Math.Max(1, volume - reach);
        List<string> lines = [];

        for (int number = earliest; number < volume; number++)
        {
            if (findVolume(number) is not { Length: > 0 } volumeId
                || archived(volumeId) is not { } archive)
            {
                continue;
            }

            foreach (string line in archive.Lines)
            {
                lines.Add(string.Concat(WorkAllocation.Count(number), " ", line));
            }
        }

        return lines;
    }

    private static int Ceiling(int chars, WorkRecallTier tier)
    {
        return tier == WorkRecallTier.Full ? chars : chars / 2;
    }

    public static IReadOnlyList<string> Capped(IReadOnlyList<string> lines, int ceiling)
    {
        if (ceiling <= 0 || lines.Count == 0)
        {
            return [];
        }

        int kept = 0;
        int from = lines.Count;

        for (int index = lines.Count - 1; index >= 0; index--)
        {
            int next = kept + lines[index].Length;

            if (next > ceiling)
            {
                break;
            }

            kept = next;
            from = index;
        }

        if (from >= lines.Count)
        {
            return [WorkMemory.Cut(lines[^1], ceiling)];
        }

        return from == 0 ? lines : [.. lines.Skip(from)];
    }

    private static IReadOnlyList<string> Held(IReadOnlyList<string> lines, int quota, int excerpt)
    {
        if (quota <= 0 || lines.Count == 0)
        {
            return [];
        }

        return
        [
            .. lines.Take(quota).Select(line => excerpt > 0 ? WorkMemory.Cut(line, excerpt) : line)
        ];
    }

    private static void Section(StringBuilder body, string? label, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        body.AppendLine(label ?? string.Empty);

        foreach (string line in lines)
        {
            body.Append("- ");
            body.AppendLine(line);
        }
    }

    private static string Line(WorkDigestRow row)
    {
        StringBuilder line = new();

        line.Append(row.Chapter);
        line.Append(' ');
        line.Append(row.Opening);

        foreach (string moment in row.Events)
        {
            line.Append(' ');
            line.Append(moment);
        }

        return WorkMemory.Cut(line.ToString(), WorkLedgerThresholds.SummaryCeiling);
    }

    private static int Number(string chapterId)
    {
        return WorkIdentity.ChapterNumber(chapterId);
    }
}
