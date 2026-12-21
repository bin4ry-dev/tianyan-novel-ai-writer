using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record WorkAuditProgress(int Done, int Total);

public sealed record WorkAuditReport(string Stamp, int Chapters, IReadOnlyList<WorkAuditFinding> Findings)
{
    public static WorkAuditReport Empty { get; } = new(string.Empty, 0, []);

    public int Errors => Findings.Count(finding => finding.Issue is
    {
        Severity: AgentIssueSeverity.Error,
        State: AgentIssueState.Open
    });
}

public sealed class WorkAudit
{
    private const string StampFormat = "yyyyMMdd-HHmmss";

    private readonly WorkStorage _storage;

    private readonly WorkManuscript _manuscript;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkReview _review;

    private readonly WorkIssues _issues;

    private readonly WorkAuditStore _audits;

    private readonly TimeProvider _clock;

    public WorkAudit(
        WorkStorage storage,
        WorkManuscript manuscript,
        WorkLedgerStore ledger,
        WorkReview review,
        WorkIssues issues,
        WorkAuditStore audits,
        TimeProvider clock)
    {
        _storage = storage;
        _manuscript = manuscript;
        _ledger = ledger;
        _review = review;
        _issues = issues;
        _audits = audits;
        _clock = clock;
    }

    public async Task<WorkAuditReport> RunAsync(
        string workId,
        IProgress<WorkAuditProgress>? progress = null,
        CancellationToken token = default)
    {
        return await Task.Run(() => Run(workId, progress, token), token);
    }

    public WorkAuditReport Run(
        string workId,
        IProgress<WorkAuditProgress>? progress = null,
        CancellationToken token = default)
    {
        WorkIndexEntry[] chapters =
        [
            .. _storage
                .Entries(workId, WorkDomains.ChapterKey)
                .Where(chapter => chapter.ParentId is { Length: > 0 })
                .Where(chapter => _manuscript.Has(workId, chapter.Id))
                .OrderBy(chapter => chapter.Id, StringComparer.Ordinal)
        ];

        if (chapters.Length == 0)
        {
            return WorkAuditReport.Empty;
        }

        IReadOnlyDictionary<string, IReadOnlyList<WorkLedgerEntry>> trail = _ledger.Trail(workId);
        Func<string, IReadOnlyDictionary<string, WorkLedgerState>> before = WorkLedgerStore.Scan(trail);
        Dictionary<string, HashSet<string>> ignored = new(StringComparer.Ordinal);
        List<WorkAuditFinding> findings = [];
        int done = 0;

        progress?.Report(new WorkAuditProgress(0, chapters.Length));

        foreach (WorkIndexEntry chapter in chapters)
        {
            token.ThrowIfCancellationRequested();

            string volumeId = chapter.ParentId!;

            if (!ignored.TryGetValue(volumeId, out HashSet<string>? sunk))
            {
                sunk = Sunk(_issues.Rows(workId, volumeId));
                ignored[volumeId] = sunk;
            }

            AgentReview reviewed = _review.Audit(
                workId,
                chapter.Id,
                _manuscript.Read(workId, chapter.Id),
                WorkLedgerStore.Declared(trail, chapter.Id),
                before(chapter.Id));

            foreach (AgentIssue issue in reviewed.Issues)
            {
                findings.Add(new WorkAuditFinding(
                    chapter.Id,
                    sunk.Contains(Seat(chapter.Id, issue.RuleKey))
                        ? issue with { State = AgentIssueState.Ignored }
                        : issue));
            }

            done++;

            progress?.Report(new WorkAuditProgress(done, chapters.Length));
        }

        string stamp = _clock.GetLocalNow().ToString(StampFormat, CultureInfo.InvariantCulture);

        _audits.Write(workId, stamp, chapters.Length, findings);

        return new WorkAuditReport(stamp, chapters.Length, findings);
    }

    private static HashSet<string> Sunk(IReadOnlyList<WorkIssueRow> kept)
    {
        HashSet<string> sunk = new(StringComparer.Ordinal);

        foreach (WorkIssueRow row in kept)
        {
            if (string.Equals(row.State, nameof(AgentIssueState.Ignored), StringComparison.Ordinal))
            {
                sunk.Add(Seat(row.Chapter, row.RuleKey));
            }
        }

        return sunk;
    }

    private static string Seat(string chapterId, string ruleKey)
    {
        return string.Concat(chapterId, "|", ruleKey);
    }
}
