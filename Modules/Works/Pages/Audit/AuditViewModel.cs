using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record AuditFindingRow(string Chapter, string RuleKey, string Message, bool Ignored);

public sealed partial class AuditViewModel : ObservableObject
{
    private readonly WorkScope _scope;

    private readonly WorkAudit _audit;

    private readonly WorkAuditStore _audits;

    private readonly WorkStorage _storage;

    private readonly WorkIssues _issues;

    private readonly ProsePages _prose;

    private long _scopeVersion;

    public AuditViewModel(
        WorkScope scope,
        WorkAudit audit,
        WorkAuditStore audits,
        WorkStorage storage,
        WorkIssues issues,
        ProsePages prose)
    {
        _scope = scope;
        _audit = audit;
        _audits = audits;
        _storage = storage;
        _issues = issues;
        _prose = prose;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public ObservableCollection<AuditFindingRow> Findings { get; } = [];

    [ObservableProperty]
    private AuditFindingRow? _selectedFinding;

    [ObservableProperty]
    private string _run = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _progress = string.Empty;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken token)
    {
        string? workId = _scope.ActiveWorkId;
        long version = Interlocked.Read(ref _scopeVersion);
        AuditSnapshot snapshot = await Task.Run(() => Collect(workId), token);

        if (Current(workId, version))
        {
            Apply(snapshot);
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task SweepAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            return;
        }

        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        Progress = string.Empty;

        try
        {
            WorkAuditReport report = await _audit.RunAsync(
                workId,
                new AuditProgress(beat =>
                {
                    if (Current(workId, version))
                    {
                        Progress = WorksPackageText.SummaryPackageProgress(
                            WorkAllocation.Count(beat.Done),
                            WorkAllocation.Count(beat.Total));
                    }
                }),
                token);

            if (!Current(workId, version))
            {
                return;
            }

            Show(report.Stamp, report.Chapters, report.Findings);

            Status = report.Chapters == 0
                ? WorksPackageText.StatusAuditNothing
                : report.Findings.Count == 0
                    ? WorksPackageText.StatusAuditClean
                    : WorksPackageText.StatusAuditDone(
                        WorkAllocation.Count(report.Chapters),
                        WorkAllocation.Count(report.Findings.Count));
        }
        catch (OperationCanceledException)
        {
            if (Current(workId, version))
            {
                Progress = string.Empty;
                Status = WorksPackageText.StatusAuditCancelled;
            }
        }
    }

    [RelayCommand]
    private async Task IgnoreAsync(CancellationToken token)
    {
        await SinkAsync(true, token);
    }

    [RelayCommand]
    private async Task RestoreAsync(CancellationToken token)
    {
        await SinkAsync(false, token);
    }

    [RelayCommand]
    private async Task OpenAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || SelectedFinding is not { } finding)
        {
            return;
        }

        if (_storage.Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == finding.Chapter) is not { } chapter)
        {
            return;
        }

        await _prose.OpenAsync(workId, chapter.Id, chapter.Title, token);
    }

    private async Task SinkAsync(bool ignored, CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || SelectedFinding is not { } finding)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        bool touched = await Task.Run(
            () =>
            {
                string volumeId = Volume(workId, finding.Chapter);

                return volumeId.Length > 0
                    && _issues.Ignore(workId, volumeId, finding.Chapter, finding.RuleKey, ignored);
            },
            token);

        if (!touched || !Current(workId, version))
        {
            return;
        }

        for (int index = 0; index < Findings.Count; index++)
        {
            AuditFindingRow row = Findings[index];

            if (string.Equals(row.Chapter, finding.Chapter, StringComparison.Ordinal)
                && string.Equals(row.RuleKey, finding.RuleKey, StringComparison.Ordinal))
            {
                Findings[index] = row with { Ignored = ignored };
            }
        }

        SelectedFinding = null;
    }

    private string Volume(string workId, string chapterId)
    {
        return _storage
            .Entries(workId, WorkDomains.ChapterKey)
            .FirstOrDefault(entry => entry.Id == chapterId)
            ?.ParentId ?? string.Empty;
    }

    private bool Current(string? workId, long version)
    {
        return version == Interlocked.Read(ref _scopeVersion)
            && string.Equals(workId, _scope.ActiveWorkId, StringComparison.Ordinal);
    }

    private AuditSnapshot Collect(string? workId)
    {
        if (workId is null || _audits.Latest(workId) is not { } file)
        {
            return new AuditSnapshot(string.Empty, 0, [], WorksPackageText.StatusAuditNever);
        }

        IReadOnlyList<WorkAuditFinding> standing = _audits.Standing(workId, file);
        int dangling = file.Issues.Count - standing.Count;

        return new AuditSnapshot(
            file.Stamp,
            file.Chapters,
            standing,
            dangling == 0 ? null : WorksPackageText.StatusAuditDangling(WorkAllocation.Count(dangling)));
    }

    private void Apply(AuditSnapshot snapshot)
    {
        Show(snapshot.Stamp, snapshot.Chapters, snapshot.Findings);

        if (snapshot.Status is { } status)
        {
            Status = status;
        }
    }

    private void Show(string stamp, int chapters, IReadOnlyList<WorkAuditFinding> findings)
    {
        Findings.Clear();

        Run = stamp.Length == 0
            ? WorksPackageText.NoneAuditRun
            : WorksPackageText.SummaryAuditRun(stamp, WorkAllocation.Count(chapters));

        foreach (WorkAuditFinding finding in findings)
        {
            Findings.Add(new AuditFindingRow(
                finding.Chapter,
                finding.Issue.RuleKey,
                WorksPackageText.SummaryAuditFinding(finding.Chapter, WorkLedgerRules.Message(finding.Issue)),
                finding.Issue.State == AgentIssueState.Ignored));
        }
    }

    private sealed record AuditSnapshot(
        string Stamp,
        int Chapters,
        IReadOnlyList<WorkAuditFinding> Findings,
        string? Status);

    private sealed class AuditProgress : IProgress<WorkAuditProgress>
    {
        private readonly Action<WorkAuditProgress> _report;

        public AuditProgress(Action<WorkAuditProgress> report)
        {
            _report = report;
        }

        public void Report(WorkAuditProgress value)
        {
            _report(value);
        }
    }
}
