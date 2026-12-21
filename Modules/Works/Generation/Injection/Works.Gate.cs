using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkGate
{
    private readonly WorkStorage _storage;

    private readonly WorkManuscript _manuscript;

    private readonly WorkPackages _packages;

    private readonly WorkSchemas _schemas;

    private readonly WorkIssues _issues;

    private readonly ILogger<WorkGate> _logger;

    public WorkGate(
        WorkStorage storage,
        WorkManuscript manuscript,
        WorkPackages packages,
        WorkSchemas schemas,
        WorkIssues issues,
        ILogger<WorkGate> logger)
    {
        _storage = storage;
        _manuscript = manuscript;
        _packages = packages;
        _schemas = schemas;
        _issues = issues;
        _logger = logger;
    }

    public static string Say(string? template, params object[] arguments)
    {
        return template is { Length: > 0 } text
            ? string.Format(CultureInfo.CurrentCulture, text, arguments)
            : string.Empty;
    }

    public string Ahead(string workId, WorkIndexEntry chapter, WorkPackageSlice? slice, bool proceed)
    {
        if (Hard(workId, chapter, slice) is { Length: > 0 } hard)
        {
            return hard;
        }

        WorkChapterOrdinals ordinals = Ordinals(workId);
        string missing = Gap(workId, chapter, ordinals);
        string waiting = Behind(chapter, ordinals);

        if (proceed)
        {
            if ((missing.Length > 0 || waiting.Length > 0) && _manuscript.Shake(workId, chapter.Id))
            {
                _logger.LogWarning("章节 {ChapterId} 的比对基准缺一段，用户答应照旧往下写", chapter.Id);
            }

            return string.Empty;
        }

        return Asked(missing, waiting, chapter.Id);
    }

    public string Hard(string workId, WorkIndexEntry chapter, WorkPackageSlice? slice)
    {
        if (!_packages.Positions.Valid(workId, WorkDomains.ChapterKey, chapter)
            || (slice is not null && (slice.Number != WorkChapterNumbers.Of(chapter) || slice.Volume != chapter.ParentId)))
        {
            return _schemas.Notices.StructureConflict ?? string.Empty;
        }

        WorkSchemaNotices notices = _schemas.Notices;
        bool written = _manuscript.Has(workId, chapter.Id);

        if (!Declaring(chapter, written) && written)
        {
            return Say(notices.ProseExists, chapter.Id);
        }

        if (slice is null)
        {
            return Say(notices.PackageMissing, chapter.Id);
        }

        return _packages.Stale(workId)
            ? Say(notices.PackageStale, chapter.Id)
            : string.Empty;
    }

    public string Soft(string workId, WorkIndexEntry chapter)
    {
        WorkChapterOrdinals ordinals = Ordinals(workId);

        return Asked(Gap(workId, chapter, ordinals), Behind(chapter, ordinals), chapter.Id);
    }

    private string Asked(string missing, string waiting, string chapterId)
    {
        WorkSchemaNotices notices = _schemas.Notices;

        if (missing.Length > 0)
        {
            return Say(notices.ChapterGap, chapterId, missing);
        }

        return waiting.Length > 0
            ? Say(notices.LedgerPending, chapterId, waiting)
            : string.Empty;
    }

    public bool Declaring(string workId, WorkIndexEntry chapter)
    {
        return Declaring(chapter, _manuscript.Has(workId, chapter.Id));
    }

    public string Owed(string workId, WorkIndexEntry chapter)
    {
        WorkChapterOrdinals ordinals = Ordinals(workId);
        string owed = string.Empty;
        int earliest = 0;

        foreach (WorkIndexEntry other in Earlier(chapter, ordinals))
        {
            if (other.Standing != WorkLedgerStanding.Pending || !_manuscript.Has(workId, other.Id))
            {
                continue;
            }

            int ordinal = ordinals.Of(other.Id);

            if (owed.Length == 0 || ordinal < earliest)
            {
                owed = other.Id;
                earliest = ordinal;
            }
        }

        return owed;
    }

    public IReadOnlyList<string> Warned(string workId, string volumeId, WorkIndexEntry chapter)
    {
        WorkChapterOrdinals ordinals = Ordinals(workId);
        WorkIndexEntry? previous = null;
        int latest = 0;

        foreach (WorkIndexEntry other in Earlier(chapter, ordinals))
        {
            int ordinal = ordinals.Of(other.Id);

            if (previous is null || ordinal > latest)
            {
                previous = other;
                latest = ordinal;
            }
        }

        if (previous is null)
        {
            return [];
        }

        string shard = previous.ParentId is { Length: > 0 } parent ? parent : volumeId;

        if (shard.Length == 0)
        {
            return [];
        }

        List<string> warnings = [];

        foreach (WorkIssueRow row in _issues.Rows(workId, shard))
        {
            if (!string.Equals(row.Chapter, previous.Id, StringComparison.Ordinal)
                || string.Equals(row.Severity, nameof(AgentIssueSeverity.Notice), StringComparison.Ordinal))
            {
                continue;
            }

            warnings.Add(row.Arguments.Count == 0
                ? row.RuleKey
                : string.Concat(row.RuleKey, "：", string.Join(" ", row.Arguments)));
        }

        return warnings;
    }

    private static bool Declaring(WorkIndexEntry chapter, bool written)
    {
        return chapter.Standing is WorkLedgerStanding.Pending
            or WorkLedgerStanding.Failed
            or WorkLedgerStanding.Stale
            && written;
    }

    private static string Behind(WorkIndexEntry chapter, WorkChapterOrdinals ordinals)
    {
        List<string> waiting = [];

        foreach (WorkIndexEntry other in Earlier(chapter, ordinals))
        {
            if (other.Standing is WorkLedgerStanding.Failed or WorkLedgerStanding.Stale)
            {
                waiting.Add(other.Id);
            }
        }

        waiting.Sort(StringComparer.Ordinal);

        return string.Join("、", waiting);
    }

    private string Gap(string workId, WorkIndexEntry chapter, WorkChapterOrdinals ordinals)
    {
        int number = ordinals.Of(chapter.Id);

        if (number <= 1)
        {
            return string.Empty;
        }

        HashSet<int> written = [];

        foreach (WorkIndexEntry other in ordinals.Chapters)
        {
            if (other.Id == chapter.Id || !ordinals.Written(other.Id))
            {
                continue;
            }

            written.Add(ordinals.Of(other.Id));
        }

        List<string> missing = [];

        for (int earlier = 1; earlier < number; earlier++)
        {
            if (!written.Contains(earlier))
            {
                missing.Add(WorkAllocation.Count(earlier));
            }
        }

        return missing.Count == 0 ? string.Empty : string.Join("、", missing);
    }

    private static IEnumerable<WorkIndexEntry> Earlier(
        WorkIndexEntry chapter,
        WorkChapterOrdinals ordinals)
    {
        int number = ordinals.Of(chapter.Id);

        if (number <= 1)
        {
            yield break;
        }

        foreach (WorkIndexEntry other in ordinals.Chapters)
        {
            if (other.Id == chapter.Id)
            {
                continue;
            }

            int ordinal = ordinals.Of(other.Id);

            if (ordinal > 0 && ordinal < number)
            {
                yield return other;
            }
        }
    }

    private WorkChapterOrdinals Ordinals(string workId)
    {
        IReadOnlyList<WorkIndexEntry> chapters = _storage.Entries(workId, WorkDomains.ChapterKey);
        Dictionary<string, int> numbers = new(chapters.Count, StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in chapters)
        {
            numbers[chapter.Id] = WorkChapterNumbers.Of(chapter);
        }

        return new WorkChapterOrdinals(chapters, numbers, () => _manuscript.Written(workId));
    }

    private sealed class WorkChapterOrdinals
    {
        private readonly Dictionary<string, int> _numbers;

        private readonly Lazy<IReadOnlySet<string>> _written;

        public WorkChapterOrdinals(
            IReadOnlyList<WorkIndexEntry> chapters,
            Dictionary<string, int> numbers,
            Func<IReadOnlySet<string>> written)
        {
            Chapters = chapters;
            _numbers = numbers;
            _written = new Lazy<IReadOnlySet<string>>(written, false);
        }

        public IReadOnlyList<WorkIndexEntry> Chapters { get; }

        public int Of(string chapterId)
        {
            return _numbers.GetValueOrDefault(chapterId);
        }

        public bool Written(string chapterId)
        {
            return _written.Value.Contains(chapterId);
        }
    }
}
