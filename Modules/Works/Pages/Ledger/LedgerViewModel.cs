using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;

namespace TY.Modules.Works;

public sealed record LedgerEntityRow(string Id, string Kind, string Name, string FirstChapter, string Origin);

public sealed record LedgerRecordRow(string Chapter, string Entity, string Summary);

public sealed record LedgerStaleRow(string DomainKey, string EntryId, string Display);

public sealed record LedgerPartitionRow(string Key, string Name, IReadOnlyList<LedgerRecordRow> Records)
{
    public string Elided { get; init; } = string.Empty;

    public bool HasElided => Elided.Length > 0;
}

public sealed record LedgerFaultRow(string Kind, string Title, string Count, string Detail, string Action)
{
    public bool Stoppable { get; init; }
}

public sealed partial class LedgerViewModel : ObservableObject
{
    public const string IndexKind = "Indexes";

    public const string UnbookedKind = "Unbooked";

    public const string LooseKind = "Loose";

    public const string ShakyKind = "Shaky";

    public const string StaleKind = "Stale";

    private const int DetailCeiling = 6;

    private const int RecordCeiling = 40;

    private static readonly string[] Lasting = [IndexKind, UnbookedKind, StaleKind];

    private static readonly IReadOnlyList<LedgerEntityRow> Nobody = [];

    private readonly WorkScope _scope;

    private readonly WorkLedgerStore _ledger;

    private readonly WorkEntities _entities;

    private readonly WorkMemory _memory;

    private readonly WorkIssues _issues;

    private readonly WorkVectors _vectors;

    private readonly WorkEntityVectors _entityVectors;

    private readonly WorkManuscript _manuscript;

    private readonly WorkStorage _storage;

    private readonly WorkStructure _structure;

    private readonly LedgerRuns _runs;

    private readonly WorkRevisions _revisions;

    private readonly IInput _input;

    private readonly IConfirm _confirm;

    private long _scopeVersion;

    private IReadOnlyList<LedgerEntityRow> _known = Nobody;

    private readonly List<LedgerEntityRow> _matched = [];

    private IReadOnlyList<string> _unbooked = [];

    private IReadOnlyList<string> _loose = [];

    private IReadOnlyList<LedgerStaleRow> _stale = [];

    public LedgerViewModel(
        WorkScope scope,
        WorkLedgerStore ledger,
        WorkEntities entities,
        WorkMemory memory,
        WorkIssues issues,
        WorkVectors vectors,
        WorkEntityVectors entityVectors,
        WorkManuscript manuscript,
        WorkStorage storage,
        WorkStructure structure,
        LedgerRuns runs,
        WorkRevisions revisions,
        IInput input,
        IConfirm confirm)
    {
        _scope = scope;
        _ledger = ledger;
        _entities = entities;
        _memory = memory;
        _issues = issues;
        _vectors = vectors;
        _entityVectors = entityVectors;
        _manuscript = manuscript;
        _storage = storage;
        _structure = structure;
        _runs = runs;
        _revisions = revisions;
        _input = input;
        _confirm = confirm;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public ObservableCollection<LedgerEntityRow> Entities { get; } = [];

    public ObservableCollection<LedgerPartitionRow> Partitions { get; } = [];

    public ObservableCollection<LedgerFaultRow> Faults { get; } = [];

    public bool IsRegistryEmpty => Entities.Count == 0;

    public bool IsLedgerEmpty => Partitions.Count == 0;

    public bool IsFaultless => Faults.Count == 0;

    [ObservableProperty]
    private LedgerEntityRow? _selectedEntity;

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private string _progress = string.Empty;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            await ReloadAsync(token);

            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        int mended = await Task.Run(() => Mend(workId), token);

        if (!Current(workId, version))
        {
            return;
        }

        if (mended > 0)
        {
            Status = WorksLedgerText.StatusLedgerMended(WorkAllocation.Count(mended));
        }

        await ReloadAsync(token, workId, version);
    }

    private int Mend(string workId)
    {
        int mended = _memory.Align(workId) + _issues.Align(workId);

        return mended + _memory.Missing(workId).Count(volumeId => _memory.Fill(workId, volumeId));
    }

    [RelayCommand]
    private async Task RenameAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || SelectedEntity is not { } row)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        string? wanted = await Task.Run(
            () => _input.Ask(new InputRequest(
                WorksLedgerText.SectionLedgerEntities,
                WorksLedgerText.FieldLedgerName,
                row.Name,
                FormText.Confirm)),
            token);

        if (!Current(workId, version))
        {
            return;
        }

        if (wanted is not { Length: > 0 } name || !_entities.Rename(workId, row.Id, name))
        {
            return;
        }

        Status = WorksLedgerText.StatusLedgerRenamed(name);

        await ReloadAsync(token, workId, version);
    }

    [RelayCommand]
    private async Task MergeAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || SelectedEntity is not { } source)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        string? wanted = await Task.Run(
            () => _input.Ask(new InputRequest(
                WorksLedgerText.ButtonLedgerMerge,
                WorksLedgerText.FieldLedgerTarget,
                string.Empty,
                FormText.Confirm)),
            token);

        if (!Current(workId, version))
        {
            return;
        }

        if (wanted is not { Length: > 0 } target || !_ledger.Merge(workId, source.Id, target))
        {
            Status = WorksLedgerText.StatusLedgerMergeRefused;

            return;
        }

        Status = WorksLedgerText.StatusLedgerMerged(source.Id, target);

        await ReloadAsync(token, workId, version);
    }

    [RelayCommand]
    private async Task RemoveAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || SelectedEntity is not { } row)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        if (_ledger.Holds(workId, row.Id))
        {
            Status = WorksLedgerText.StatusLedgerRemoveRefused;

            return;
        }

        bool wanted = await Task.Run(
            () => _confirm.Ask(new ConfirmRequest(
                WorksLedgerText.ButtonLedgerRemove,
                WorksLedgerText.MessageLedgerRemove(row.Name),
                FormText.Confirm)),
            token);

        if (!wanted || !Current(workId, version))
        {
            return;
        }

        if (_entities.Remove(workId, row.Id))
        {
            Status = WorksLedgerText.StatusLedgerRemoved(row.Name);

            await ReloadAsync(token, workId, version);
        }
    }

    [RelayCommand]
    private async Task PromoteAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId
            || SelectedEntity is not { } row
            || _entities.Find(workId, row.Id) is not { } draft
            || WorkLedger.Designed(draft.Kind) is not { Length: > 0 } domainKey)
        {
            Status = WorksLedgerText.StatusLedgerPromoteRefused;

            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        WorkIndexEntry? created = await Task.Run(
            () => _structure.Declare(workId, domainKey, draft.Name),
            token);

        if (!Current(workId, version))
        {
            return;
        }

        if (created is null || !_ledger.Promote(workId, row.Id, created.Id))
        {
            Status = WorksLedgerText.StatusLedgerPromoteRefused;

            return;
        }

        Status = WorksLedgerText.StatusLedgerPromoted(draft.Name, created.Id);

        await ReloadAsync(token, workId, version);
    }

    [RelayCommand]
    private async Task CreateAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        string? wanted = await Task.Run(
            () => _input.Ask(new InputRequest(
                WorksLedgerText.ButtonLedgerCreate,
                WorksLedgerText.FieldLedgerName,
                string.Empty,
                FormText.Confirm)),
            token);

        if (!Current(workId, version)
            || wanted is not { Length: > 0 } name)
        {
            return;
        }

        WorkEntityRow created = _entities.Append(
            workId,
            WorkLedger.PropKind,
            name,
            string.Empty,
            WorkEntityOrigin.Authored);

        Status = WorksLedgerText.StatusLedgerCreated(created.Id);

        await ReloadAsync(token, workId, version);
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task MendOneAsync(string? kind, CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        switch (kind)
        {
            case IndexKind:
                await IndexAsync(workId, version, token);

                break;

            case UnbookedKind:
                await DeclareAsync(workId, version, token);

                break;

            case LooseKind:
                await AdoptAsync(workId, version, token);

                break;

            case StaleKind:
                await ReviseAsync(workId, version, token);

                break;

            default:
                return;
        }

        if (Current(workId, version))
        {
            await ReloadAsync(CancellationToken.None, workId, version);
        }
    }

    private async Task IndexAsync(string workId, long version, CancellationToken token)
    {
        if (!_vectors.Stamp.IsKnown)
        {
            Status = WorksLedgerText.StatusLedgerIndexOff;

            return;
        }

        Progress = string.Empty;

        try
        {
            int built = await _vectors.RefillAsync(workId, Beats(workId, version), token);

            if (!Current(workId, version))
            {
                return;
            }

            built += await _entityVectors.RefillAsync(workId, Beats(workId, version), token);

            if (!Current(workId, version))
            {
                return;
            }

            Status = built == 0
                ? WorksLedgerText.StatusLedgerIndexEmpty
                : WorksLedgerText.StatusLedgerIndexed(WorkAllocation.Count(built));
        }
        catch (OperationCanceledException)
        {
            if (Current(workId, version))
            {
                Status = WorksLedgerText.StatusLedgerIndexStopped;
            }
        }

        if (Current(workId, version))
        {
            Progress = string.Empty;
        }
    }

    private LedgerProgress Beats(string workId, long version)
    {
        return new LedgerProgress(beat =>
        {
            if (Current(workId, version))
            {
                Progress = WorksPackageText.SummaryPackageProgress(
                    WorkAllocation.Count(beat.Done),
                    WorkAllocation.Count(beat.Total));
            }
        });
    }

    private async Task DeclareAsync(string workId, long version, CancellationToken token)
    {
        if (!Current(workId, version)
            || _unbooked.Count == 0
            || Chapter(_unbooked[0]) is not { Length: > 0 } chapterId)
        {
            return;
        }

        Status = WorksLedgerText.StatusLedgerDeclaring(chapterId);

        LedgerRunResult ran = await _runs.OneAsync(
            workId,
            WorkDomains.ManuscriptKey,
            chapterId,
            WorksLedgerText.SectionLedgerUnbooked,
            token);

        if (Current(workId, version))
        {
            Status = Told(chapterId, ran);
        }
    }

    private static string Chapter(string row)
    {
        int gap = row.IndexOf(' ');

        return gap < 0 ? row : row[..gap];
    }

    private static string Told(string chapterId, LedgerRunResult ran)
    {
        if (ran.Cancelled)
        {
            return WorksLedgerText.StatusLedgerDeclareStopped(chapterId);
        }

        if (ran.Notice.Length > 0)
        {
            return ran.Notice;
        }

        return ran.Ran
            ? WorksLedgerText.StatusLedgerDeclared(chapterId)
            : WorksLedgerText.StatusLedgerDeclareRefused(chapterId);
    }

    private async Task ReviseAsync(string workId, long version, CancellationToken token)
    {
        if (!Current(workId, version) || _stale.Count == 0)
        {
            return;
        }

        LedgerStaleRow row = _stale[0];

        Status = WorksLedgerText.StatusLedgerRevising(row.Display);

        LedgerRunResult ran = await _runs.OneAsync(
            workId,
            row.DomainKey,
            row.EntryId,
            WorksLedgerText.SectionLedgerStale,
            token);

        if (!Current(workId, version))
        {
            return;
        }

        if (ran.Ran && !ran.Cancelled)
        {
            _revisions.Settle(workId, row.DomainKey, row.EntryId);
        }

        Status = Revised(row.Display, ran);
    }

    private static string Revised(string name, LedgerRunResult ran)
    {
        if (ran.Cancelled)
        {
            return WorksLedgerText.StatusLedgerReviseStopped(name);
        }

        if (ran.Notice.Length > 0)
        {
            return ran.Notice;
        }

        return ran.Ran
            ? WorksLedgerText.StatusLedgerRevised(name)
            : WorksLedgerText.StatusLedgerReviseRefused(name);
    }

    private async Task AdoptAsync(string workId, long version, CancellationToken token)
    {
        if (!Current(workId, version) || _loose.Count == 0)
        {
            return;
        }

        if (_storage.Entries(workId, WorkDomains.VolumeKey).LastOrDefault() is not { } volume)
        {
            Status = WorksLedgerText.StatusLedgerAdoptNoVolume;

            return;
        }

        IReadOnlyList<string> loose = _loose;

        int adopted = await Task.Run(
            () => loose.Count(chapterId => _manuscript.Adopt(workId, chapterId, volume.Id)),
            token);

        if (!Current(workId, version))
        {
            return;
        }

        Status = adopted == 0
            ? WorksLedgerText.StatusLedgerAdoptNothing
            : WorksLedgerText.StatusLedgerAdopted(WorkAllocation.Count(adopted), volume.Title);
    }

    partial void OnSearchChanged(string value)
    {
        Sift();
    }

    private void Sift()
    {
        _matched.Clear();

        foreach (LedgerEntityRow row in _known)
        {
            if (Wanted(row))
            {
                _matched.Add(row);
            }
        }

        LedgerEntityRow? selected = SelectedEntity;
        int index = 0;

        foreach (LedgerEntityRow row in _matched)
        {
            if (index == Entities.Count)
            {
                Entities.Add(row);
            }
            else if (Entities[index] != row)
            {
                Entities[index] = row;
            }

            index++;
        }

        while (Entities.Count > index)
        {
            Entities.RemoveAt(Entities.Count - 1);
        }

        _matched.Clear();

        if (selected is not null)
        {
            SelectedEntity = Entities.FirstOrDefault(row => row.Id == selected.Id);
        }

        OnPropertyChanged(nameof(IsRegistryEmpty));
    }

    private bool Wanted(LedgerEntityRow row)
    {
        if (Search is not { Length: > 0 } wanted)
        {
            return true;
        }

        return row.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase)
            || row.Id.Contains(wanted, StringComparison.OrdinalIgnoreCase)
            || row.Kind.Contains(wanted, StringComparison.CurrentCultureIgnoreCase);
    }

    private bool Current(string? workId, long version)
    {
        return version == Interlocked.Read(ref _scopeVersion)
            && string.Equals(workId, _scope.ActiveWorkId, StringComparison.Ordinal);
    }

    private async Task ReloadAsync(CancellationToken token)
    {
        string? workId = _scope.ActiveWorkId;
        long version = Interlocked.Read(ref _scopeVersion);

        await ReloadAsync(token, workId, version);
    }

    private async Task ReloadAsync(CancellationToken token, string? workId, long version)
    {
        LedgerSnapshot? snapshot = await Task.Run(() => Collect(workId), token);

        if (Current(workId, version))
        {
            Apply(snapshot);
        }
    }

    private LedgerSnapshot? Collect(string? workId)
    {
        if (workId is null)
        {
            return null;
        }

        IReadOnlyDictionary<string, string> names = _ledger.Naming(workId);
        IReadOnlyDictionary<string, WorkLedgerState> states = _ledger.Read(workId);
        IReadOnlyDictionary<string, long> reading = Reading(workId);

        return new LedgerSnapshot(
            [.. _entities.All(workId).Select(Row)],
            [.. WorkLedger.All.Select(partition => Partition(partition, states, names)).OfType<LedgerPartitionRow>()],
            [
                .. _manuscript
                    .Unbooked(workId)
                    .OrderBy(chapterId => Ranked(reading, chapterId))
                    .Select(chapterId => Unbook(workId, chapterId))
            ],
            [.. _manuscript.Loose(workId)],
            [.. _manuscript.Shaky(workId).OrderBy(chapterId => Ranked(reading, chapterId))],
            [.. _vectors.Absent(workId)],
            [
                .. _revisions.Pending(workId)
                    .Where(stale => !string.Equals(stale.DomainKey, WorkDomains.ChapterKey, StringComparison.Ordinal))
                    .Select(Stalely)
            ]);
    }

    private IReadOnlyDictionary<string, long> Reading(string workId)
    {
        IReadOnlyList<WorkIndexEntry> volumes = _storage.Entries(workId, WorkDomains.VolumeKey);
        Dictionary<string, int> placed = new(volumes.Count, StringComparer.Ordinal);

        for (int index = 0; index < volumes.Count; index++)
        {
            placed[volumes[index].Id] = WorkFrame.Volume(volumes[index].Id);
        }

        Dictionary<string, long> reading = new(StringComparer.Ordinal);

        foreach (WorkIndexEntry chapter in _storage.Entries(workId, WorkDomains.ChapterKey))
        {
            int volume = chapter.ParentId is { Length: > 0 } parent
                && placed.TryGetValue(parent, out int found)
                    ? found
                    : volumes.Count;

            reading[chapter.Id] = ((long)volume << 32) + (uint)WorkChapterNumbers.Of(chapter);
        }

        return reading;
    }

    private static long Ranked(IReadOnlyDictionary<string, long> reading, string chapterId)
    {
        return reading.TryGetValue(chapterId, out long rank) ? rank : long.MaxValue;
    }

    private static LedgerPartitionRow? Partition(
        WorkLedgerRow partition,
        IReadOnlyDictionary<string, WorkLedgerState> states,
        IReadOnlyDictionary<string, string> names)
    {
        if (!states.TryGetValue(partition.Key, out WorkLedgerState? state) || state.History.Count == 0)
        {
            return null;
        }

        string? anchor = WorkLedger.Anchor(partition.Key);
        IReadOnlyList<WorkLedgerField> plain = WorkLedger.Plain(partition.Key);
        int hidden = Math.Max(0, state.History.Count - RecordCeiling);
        List<LedgerRecordRow> records = [];

        for (int index = hidden; index < state.History.Count; index++)
        {
            WorkLedgerEntry entry = state.History[index];
            string entity = anchor is null ? string.Empty : WorkLedgerStore.Text(entry, anchor);

            records.Add(new LedgerRecordRow(
                entry.Chapter,
                entity,
                Line(entry, plain, names.TryGetValue(entity, out string? name) ? name : entity)));
        }

        return new LedgerPartitionRow(partition.Key, partition.Name, records)
        {
            Elided = hidden == 0
                ? string.Empty
                : WorksLedgerText.SummaryLedgerElided(WorkAllocation.Count(hidden))
        };
    }

    private static LedgerStaleRow Stalely(WorkStaleRef stale)
    {
        return new LedgerStaleRow(
            stale.DomainKey,
            stale.EntryId,
            string.Concat(WorkDomains.Find(stale.DomainKey)?.Name ?? stale.DomainKey, " ", stale.Title));
    }

    private void Apply(LedgerSnapshot? snapshot)
    {
        Partitions.Clear();
        Faults.Clear();

        _known = snapshot?.Entities ?? Nobody;
        _unbooked = snapshot?.Unbooked ?? [];
        _loose = snapshot?.Loose ?? [];
        _stale = snapshot?.Stale ?? [];

        Sift();

        if (snapshot is null)
        {
            Told();

            return;
        }

        foreach (LedgerPartitionRow partition in snapshot.Partitions)
        {
            Partitions.Add(partition);
        }

        Fault(
            UnbookedKind,
            WorksLedgerText.SectionLedgerUnbooked,
            snapshot.Unbooked,
            WorksLedgerText.ButtonLedgerDeclare);

        Fault(
            StaleKind,
            WorksLedgerText.SectionLedgerStale,
            [.. snapshot.Stale.Select(row => row.Display)],
            WorksLedgerText.ButtonLedgerRevise);

        Fault(
            LooseKind,
            WorksLedgerText.SectionLedgerLoose,
            snapshot.Loose,
            WorksLedgerText.ButtonLedgerAdopt);

        Fault(
            IndexKind,
            WorksLedgerText.SectionLedgerIndexes,
            snapshot.Indexes,
            WorksLedgerText.ButtonLedgerIndex);

        Fault(
            ShakyKind,
            WorksLedgerText.SectionLedgerShaky,
            snapshot.Shaky,
            string.Empty);

        Told();
    }

    private void Told()
    {
        OnPropertyChanged(nameof(IsLedgerEmpty));
        OnPropertyChanged(nameof(IsFaultless));
    }

    private void Fault(string kind, string title, IReadOnlyList<string> rows, string action)
    {
        if (rows.Count == 0)
        {
            return;
        }

        Faults.Add(new LedgerFaultRow(
            kind,
            title,
            WorkAllocation.Count(rows.Count),
            Detail(rows),
            action)
        {
            Stoppable = Lasting.Contains(kind, StringComparer.Ordinal)
        });
    }

    private static string Detail(IReadOnlyList<string> rows)
    {
        return rows.Count <= DetailCeiling
            ? string.Join(" · ", rows)
            : string.Concat(string.Join(" · ", rows.Take(DetailCeiling)), " …");
    }

    private static LedgerEntityRow Row(WorkEntityRow row)
    {
        return new LedgerEntityRow(
            row.Id,
            WorkLedger.Entity(row.Kind)?.Name ?? row.Kind,
            row.Name,
            row.FirstChapter,
            row.Origin == WorkEntityOrigin.Authored
                ? WorksLedgerText.SummaryLedgerAuthored
                : WorksLedgerText.SummaryLedgerDeclared);
    }

    private string Unbook(string workId, string chapterId)
    {
        return string.Concat(chapterId, " ", Standing(_manuscript.Standing(workId, chapterId)));
    }

    private static string Standing(WorkLedgerStanding standing)
    {
        return standing switch
        {
            WorkLedgerStanding.Stale => WorksLedgerText.SummaryLedgerStale,
            WorkLedgerStanding.Failed => WorksLedgerText.SummaryLedgerFailed,
            WorkLedgerStanding.Pending => WorksLedgerText.SummaryLedgerPending,
            WorkLedgerStanding.Booked => WorksLedgerText.SummaryLedgerBooked,
            _ => string.Empty
        };
    }

    private static string Line(
        WorkLedgerEntry entry,
        IReadOnlyList<WorkLedgerField> plain,
        string name)
    {
        List<string> parts = [];

        foreach (WorkLedgerField field in plain)
        {
            if (WorkLedgerStore.Text(entry, field.Key) is { Length: > 0 } text)
            {
                parts.Add(text);
            }
        }

        return parts.Count == 0 ? name : string.Concat(name, "：", string.Join(" · ", parts));
    }

    private sealed record LedgerSnapshot(
        IReadOnlyList<LedgerEntityRow> Entities,
        IReadOnlyList<LedgerPartitionRow> Partitions,
        IReadOnlyList<string> Unbooked,
        IReadOnlyList<string> Loose,
        IReadOnlyList<string> Shaky,
        IReadOnlyList<string> Indexes,
        IReadOnlyList<LedgerStaleRow> Stale);

    private sealed class LedgerProgress : IProgress<WorkVectorProgress>
    {
        private readonly Action<WorkVectorProgress> _report;

        public LedgerProgress(Action<WorkVectorProgress> report)
        {
            _report = report;
        }

        public void Report(WorkVectorProgress value)
        {
            _report(value);
        }
    }
}
