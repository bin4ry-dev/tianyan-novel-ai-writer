using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public sealed record ConversationHandoffMark(
    string WorkId,
    IReadOnlyList<WorkIndexEntry> Chapters,
    IReadOnlyList<WorkIndexEntry> Blueprints);

public sealed record ConversationHandoffHost(Action<string> Report, Func<bool> Owned);

public sealed class ConversationHandoff
{
    private readonly WorkScope _scope;

    private readonly WorkStorage _storage;

    private readonly WorkEntries _entries;

    private readonly WorkPackager _packager;

    private readonly WorkPackages _packages;

    private readonly PackagingPages _packaging;

    private readonly IConfirm _confirm;

    public ConversationHandoff(
        WorkScope scope,
        WorkStorage storage,
        WorkEntries entries,
        WorkPackager packager,
        WorkPackages packages,
        PackagingPages packaging,
        IConfirm confirm)
    {
        _scope = scope;
        _storage = storage;
        _entries = entries;
        _packager = packager;
        _packages = packages;
        _packaging = packaging;
        _confirm = confirm;
    }

    public ConversationHandoffMark Mark(string workId)
    {
        return new ConversationHandoffMark(
            workId,
            _storage.Entries(workId, WorkDomains.ChapterKey),
            _storage.Entries(workId, WorkDomains.BlueprintKey));
    }

    public async Task OfferAsync(
        ConversationHandoffMark mark,
        ConversationHandoffHost host,
        CancellationToken token)
    {
        if (!Holds(mark, host))
        {
            return;
        }

        HandoffReadiness readiness;

        try
        {
            readiness = await Task.Run(() => Assess(mark, token), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!readiness.Ready || token.IsCancellationRequested || !Holds(mark, host))
        {
            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
                WorksPackageText.SectionPackageReady,
                WorksPackageText.MessagePackageReady,
                WorksPackageText.MenuPackageNow)
            {
                CancelText = WorksPackageText.MenuPackageLater
            }))
        {
            return;
        }

        await PackAsync(mark, host, readiness.Kept, token);
    }

    private bool Holds(ConversationHandoffMark mark, ConversationHandoffHost host)
    {
        return host.Owned() && _scope.ActiveWorkId == mark.WorkId;
    }

    private async Task PackAsync(
        ConversationHandoffMark mark,
        ConversationHandoffHost host,
        bool kept,
        CancellationToken token)
    {
        WorkPackageReport packed;

        try
        {
            packed = await _packager.PackAsync(
                mark.WorkId,
                new HandoffProgress(beat => host.Report(WorksPackageText.SummaryPackageProgress(
                    WorkAllocation.Count(beat.Done),
                    WorkAllocation.Count(beat.Total)))),
                token);
        }
        catch (OperationCanceledException)
        {
            host.Report(WorksPackageText.StatusPackageCancelled);

            return;
        }

        if (!Holds(mark, host))
        {
            return;
        }

        if (packed.Packed)
        {
            host.Report(WorksPackageText.StatusPackageDone(WorkAllocation.Count(packed.Chapters)));

            _packaging.Settle(packed);

            _confirm.Ask(new ConfirmRequest(
                WorksPackageText.SectionPackage,
                WorksPackageText.MessagePackageFinished(WorkAllocation.Count(packed.Chapters)),
                FormText.Confirm)
            {
                ShowsCancelButton = false
            });

            return;
        }

        Blocked(packed, host, kept);
    }

    private void Blocked(WorkPackageReport packed, ConversationHandoffHost host, bool kept)
    {
        int errors = packed.Issues.Count(issue => issue.Severity == AgentIssueSeverity.Error);

        host.Report(WorksPackageText.StatusPackageBlocked(WorkAllocation.Count(errors)));

        string listed = Listed(packed.Issues);

        if (_confirm.Ask(new ConfirmRequest(
                WorksPackageText.SectionPackage,
                kept
                    ? WorksPackageText.MessagePackageBlockedKept(listed)
                    : WorksPackageText.MessagePackageBlocked(listed),
                WorksPackageText.MenuPackageOpen)
            {
                CancelText = WorksPackageText.MenuPackageIgnore
            }))
        {
            _packaging.Open(packed);

            return;
        }

        _packaging.Settle(packed);
    }

    private static string Listed(IReadOnlyList<AgentIssue> issues)
    {
        if (PackagingChecks.Gated(issues) is { Length: > 0 } gate)
        {
            return gate;
        }

        return string.Join(
            Environment.NewLine,
            issues
                .Where(issue => issue.Severity == AgentIssueSeverity.Error)
                .Take(PackagingViewModel.ToldErrors)
                .Select(WorkLedgerRules.Message));
    }

    private HandoffReadiness Assess(ConversationHandoffMark mark, CancellationToken token)
    {
        if (Planned(mark.WorkId) is not { } volumes)
        {
            return HandoffReadiness.None;
        }

        IReadOnlyList<WorkIndexEntry> chapters = _storage.Entries(mark.WorkId, WorkDomains.ChapterKey);
        IReadOnlyList<WorkIndexEntry> blueprints = _storage.Entries(mark.WorkId, WorkDomains.BlueprintKey);

        if (!Covered(volumes, chapters, blueprints, null))
        {
            return HandoffReadiness.None;
        }

        Dictionary<string, string> owners = Owners(mark.WorkId, volumes, blueprints, token);

        if (!Covered(volumes, chapters, blueprints, owners))
        {
            return HandoffReadiness.None;
        }

        HashSet<string> chaptered = new(mark.Chapters.Select(entry => entry.Id), StringComparer.Ordinal);
        HashSet<string> drafted = new(mark.Blueprints.Select(entry => entry.Id), StringComparer.Ordinal);

        if (Covered(
            volumes,
            [.. chapters.Where(entry => chaptered.Contains(entry.Id))],
            [.. blueprints.Where(entry => drafted.Contains(entry.Id))],
            owners))
        {
            return HandoffReadiness.None;
        }

        token.ThrowIfCancellationRequested();

        return _packages.Overall(mark.WorkId) == WorkPackageState.Latest
            ? HandoffReadiness.None
            : new HandoffReadiness(true, _packages.Packed(mark.WorkId));
    }

    private IReadOnlyList<(string VolumeId, WorkVolumePlan Row)>? Planned(string workId)
    {
        WorkAllocationPlan plan = _packages.Positions.Frame(workId);

        if (!plan.IsUsable)
        {
            return null;
        }

        List<WorkIndexEntry> volumes = [.. _storage.Entries(workId, WorkDomains.VolumeKey)];

        if (volumes.Count < plan.TotalVolumes)
        {
            return null;
        }

        volumes.Sort(WorkStorage.Compare);

        List<(string VolumeId, WorkVolumePlan Row)> paired = [];

        foreach (WorkVolumePlan row in plan.Volumes)
        {
            if (volumes.FirstOrDefault(volume => WorkFrame.Volume(volume.Id) == row.Number) is not { } volume)
            {
                return null;
            }

            paired.Add((volume.Id, row));
        }

        return paired;
    }

    private Dictionary<string, string> Owners(
        string workId,
        IReadOnlyList<(string VolumeId, WorkVolumePlan Row)> volumes,
        IReadOnlyList<WorkIndexEntry> blueprints,
        CancellationToken token)
    {
        HashSet<string> planned = new(volumes.Select(volume => volume.VolumeId), StringComparer.Ordinal);
        Dictionary<string, string> owners = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry blueprint in blueprints)
        {
            token.ThrowIfCancellationRequested();

            if (blueprint.ParentId is not { Length: > 0 } parent || !planned.Contains(parent))
            {
                continue;
            }

            string chapterId = WorkPackageFields.Word(
                _entries.Read(workId, WorkDomains.BlueprintKey, blueprint.Id),
                WorkEntries.BlueprintChapterField);

            if (chapterId.Length > 0)
            {
                owners[blueprint.Id] = chapterId;
            }
        }

        return owners;
    }

    private static bool Covered(
        IReadOnlyList<(string VolumeId, WorkVolumePlan Row)> volumes,
        IReadOnlyList<WorkIndexEntry> chapters,
        IReadOnlyList<WorkIndexEntry> blueprints,
        IReadOnlyDictionary<string, string>? owners)
    {
        foreach ((string volumeId, WorkVolumePlan row) in volumes)
        {
            WorkIndexEntry[] owned = [.. chapters.Where(entry => entry.ParentId == volumeId)];
            WorkIndexEntry[] drafted = [.. blueprints.Where(entry => entry.ParentId == volumeId)];

            if (!WorkChapterNumbers.Covers(row, owned) || drafted.Length < owned.Length)
            {
                return false;
            }

            if (owners is null)
            {
                continue;
            }

            HashSet<string> covered = new(StringComparer.Ordinal);

            foreach (WorkIndexEntry blueprint in drafted)
            {
                if (owners.TryGetValue(blueprint.Id, out string? chapterId))
                {
                    covered.Add(chapterId);
                }
            }

            if (owned.Any(entry => !covered.Contains(entry.Id)))
            {
                return false;
            }
        }

        return true;
    }

    private readonly record struct HandoffReadiness(bool Ready, bool Kept)
    {
        public static HandoffReadiness None => default;
    }

    private sealed class HandoffProgress : IProgress<WorkPackageProgress>
    {
        private readonly Action<WorkPackageProgress> _report;

        public HandoffProgress(Action<WorkPackageProgress> report)
        {
            _report = report;
        }

        public void Report(WorkPackageProgress value)
        {
            _report(value);
        }
    }
}
