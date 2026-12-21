using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public sealed record PackagingDomain(string Key, string Name, string Entries, string State);

public sealed record PackagingDomainRow(PackagingDomain Left, PackagingDomain? Right)
{
    public bool HasRight => Right is not null;
}

public sealed partial class PackagingViewModel : ObservableObject
{
    public const int ToldErrors = 8;

    private readonly WorkScope _scope;

    private readonly WorkPackager _packager;

    private readonly WorkPackages _packages;

    private readonly WorkStorage _storage;

    private readonly IConfirm _confirm;

    private WorkPackageReport? _expected;

    private long _scopeVersion;

    public PackagingViewModel(
        WorkScope scope,
        WorkPackager packager,
        WorkPackages packages,
        WorkStorage storage,
        IConfirm confirm)
    {
        _scope = scope;
        _packager = packager;
        _packages = packages;
        _storage = storage;
        _confirm = confirm;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public ObservableCollection<string> Products { get; } = [];

    public ObservableCollection<PackagingDomain> Domains { get; } = [];

    public ObservableCollection<PackagingDomainRow> DomainRows { get; } = [];

    public ObservableCollection<PackagingCheck> Checks { get; } = [];

    public ObservableCollection<PackagingCheckRow> CheckRows { get; } = [];

    [ObservableProperty]
    private string _state = string.Empty;

    [ObservableProperty]
    private string _notice = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _progress = string.Empty;

    public void Expect(WorkPackageReport report)
    {
        _expected = report;

        Progress = string.Empty;
        Status = Stated(report);
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken token)
    {
        WorkPackageReport? expected = _expected;
        string? workId = _scope.ActiveWorkId;
        long version = Interlocked.Read(ref _scopeVersion);

        _expected = null;

        await ReloadAsync(expected, token, workId, version);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task PackAsync(CancellationToken token)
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

        WorkPackageReport? report = null;

        try
        {
            report = await _packager.PackAsync(
                workId,
                new PackagingProgress(beat =>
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

            Status = Stated(report);
        }
        catch (OperationCanceledException)
        {
            if (Current(workId, version))
            {
                Status = WorksPackageText.StatusPackageCancelled;
            }
        }

        if (!Current(workId, version))
        {
            return;
        }

        await ReloadAsync(report, CancellationToken.None, workId, version);

        if (!Current(workId, version))
        {
            return;
        }

        if (report is { Packed: false })
        {
            Tell(report);
        }
    }

    private void Tell(WorkPackageReport report)
    {
        AgentIssue[] errors =
        [
            .. report.Issues.Where(issue => issue.Severity == AgentIssueSeverity.Error)
        ];

        if (errors.Length == 0)
        {
            return;
        }

        string said = PackagingChecks.Gated(report.Issues) is { Length: > 0 } gate
            ? gate
            : string.Join(
                Environment.NewLine,
                [Status, .. errors.Take(ToldErrors).Select(WorkLedgerRules.Message)]);

        _confirm.Ask(new ConfirmRequest(WorksPackageText.SectionPackage, said, FormText.Confirm)
        {
            ShowsCancelButton = false
        });
    }

    [RelayCommand]
    private async Task ClearAsync(CancellationToken token)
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

        await _packager.ClearAsync(workId, token);

        if (!Current(workId, version))
        {
            return;
        }

        Progress = string.Empty;
        Status = WorksPackageText.StatusPackageCleared;

        await ReloadAsync(null, token, workId, version);
    }

    private bool Current(string? workId, long version)
    {
        return version == Interlocked.Read(ref _scopeVersion)
            && string.Equals(workId, _scope.ActiveWorkId, StringComparison.Ordinal);
    }

    private static string Stated(WorkPackageReport report)
    {
        return report.Packed
            ? WorksPackageText.StatusPackageDone(WorkAllocation.Count(report.Chapters))
            : WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(
                report.Issues.Count(issue => issue.Severity == AgentIssueSeverity.Error)));
    }

    private async Task ReloadAsync(
        WorkPackageReport? report,
        CancellationToken token,
        string? workId,
        long version)
    {
        PackagingSnapshot? snapshot = await Task.Run(() => Collect(workId, report), token);

        if (Current(workId, version))
        {
            Apply(snapshot);
        }
    }

    private static bool Staged(WorkPackageReport report)
    {
        return report.Packed
            || report.Issues.Any(issue => issue.RuleKey == WorkLedgerRules.PackageStagingMismatch);
    }

    private PackagingSnapshot? Collect(string? workId, WorkPackageReport? report)
    {
        if (workId is null)
        {
            return null;
        }

        WorkPackageManifest? manifest = _packages.Manifest(workId);
        IReadOnlyDictionary<string, WorkPackageState> freshness = _packages.Freshness(workId);

        string state = Worded(WorkPackages.Overall(freshness));

        if (manifest is not null)
        {
            state = WorksPackageText.SummaryPackageStamp(
                state,
                manifest.PackedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        List<PackagingDomain> domains = [];

        foreach (string domainKey in WorkPackages.Compiled)
        {
            WorkDomainRow? domain = WorkDomains.Find(domainKey);

            if (domain is null)
            {
                continue;
            }

            counts[domainKey] = _storage.Entries(workId, domainKey).Count;

            domains.Add(new PackagingDomain(
                domainKey,
                domain.Name,
                WorksPackageText.SummaryPackageEntries(WorkAllocation.Count(counts[domainKey])),
                Shortened(freshness.GetValueOrDefault(domainKey))));
        }

        List<string> products = [];

        if (manifest is not null)
        {
            products.Add(WorksPackageText.SummaryPackageDesign);
            products.Add(WorksPackageText.SummaryPackageBlueprint);

            foreach (string volume in manifest.Volumes)
            {
                products.Add(WorksPackageText.SummaryPackageContent(volume));
            }
        }

        IReadOnlyList<AgentIssue> issues = report?.Issues ?? _packager.Check(workId);

        return new PackagingSnapshot(
            state,
            PackagingChecks.Gated(issues),
            domains,
            products,
            PackagingChecks.Cards(issues, report is not null && Staged(report), counts));
    }

    private static string Worded(WorkPackageState state)
    {
        return state switch
        {
            WorkPackageState.Latest => WorksPackageText.StatusPackageLatest,
            WorkPackageState.Changed => WorksPackageText.StatusPackageChanged,
            _ => WorksPackageText.StatusPackageNever
        };
    }

    private static string Shortened(WorkPackageState state)
    {
        return state switch
        {
            WorkPackageState.Latest => WorksPackageText.StatusDomainLatest,
            WorkPackageState.Changed => WorksPackageText.StatusDomainChanged,
            _ => WorksPackageText.NonePackaged
        };
    }

    private void Apply(PackagingSnapshot? snapshot)
    {
        Products.Clear();
        Domains.Clear();
        DomainRows.Clear();
        Checks.Clear();
        CheckRows.Clear();

        if (snapshot is null)
        {
            State = WorksPackageText.StatusPackageNever;
            Notice = string.Empty;

            return;
        }

        State = snapshot.State;
        Notice = snapshot.Notice;

        foreach (PackagingDomain domain in snapshot.Domains)
        {
            Domains.Add(domain);
        }

        for (int index = 0; index < snapshot.Domains.Count; index += 2)
        {
            DomainRows.Add(new PackagingDomainRow(
                snapshot.Domains[index],
                index + 1 < snapshot.Domains.Count ? snapshot.Domains[index + 1] : null));
        }

        foreach (string product in snapshot.Products)
        {
            Products.Add(product);
        }

        foreach (PackagingCheck check in snapshot.Checks)
        {
            Checks.Add(check);
        }

        for (int index = 0; index < snapshot.Checks.Count; index += 2)
        {
            CheckRows.Add(new PackagingCheckRow(
                snapshot.Checks[index],
                index + 1 < snapshot.Checks.Count ? snapshot.Checks[index + 1] : null));
        }
    }

    private sealed record PackagingSnapshot(
        string State,
        string Notice,
        IReadOnlyList<PackagingDomain> Domains,
        IReadOnlyList<string> Products,
        IReadOnlyList<PackagingCheck> Checks);

    private sealed class PackagingProgress : IProgress<WorkPackageProgress>
    {
        private readonly Action<WorkPackageProgress> _report;

        public PackagingProgress(Action<WorkPackageProgress> report)
        {
            _report = report;
        }

        public void Report(WorkPackageProgress value)
        {
            _report(value);
        }
    }
}
