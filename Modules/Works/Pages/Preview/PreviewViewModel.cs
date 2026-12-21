using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed record PreviewChoice(string Id, string Title);

public sealed record PreviewPart(
    string Title,
    string Tag,
    string Body,
    string Measure)
{
    public bool IsDropped { get; init; }

    public bool IsEmpty => Body.Length == 0;

    public bool HasBody => Body.Length > 0;
}

public sealed partial class PreviewViewModel : ObservableObject
{
    private readonly WorkScope _scope;

    private readonly WorkPackages _packages;

    private readonly WorkStorage _storage;

    private readonly WorkComposer _composer;

    private readonly ILogger<PreviewViewModel> _logger;

    public const int KeptChapters = 4;

    private readonly Dictionary<string, PreviewKept> _composed = new(StringComparer.Ordinal);

    private readonly List<string> _recent = [];

    private readonly Dictionary<string, IReadOnlyList<PreviewChoice>> _chapters =
        new(StringComparer.Ordinal);

    private CancellationTokenSource? _running;

    private SynchronizationContext? _context;

    private string _shown = string.Empty;

    private bool _loading;

    private bool _hidden;

    private long _scopeVersion;

    public PreviewViewModel(
        WorkScope scope,
        WorkPackages packages,
        WorkStorage storage,
        WorkComposer composer,
        WorkManuscript manuscript,
        ILogger<PreviewViewModel> logger)
    {
        _scope = scope;
        _packages = packages;
        _storage = storage;
        _composer = composer;
        _logger = logger;

        manuscript.Marked += OnMarked;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public ObservableCollection<PreviewChoice> Volumes { get; } = [];

    public ObservableCollection<PreviewChoice> Chapters { get; } = [];

    public ObservableCollection<PreviewPart> Parts { get; } = [];

    [ObservableProperty]
    private PreviewChoice? _selectedVolume;

    [ObservableProperty]
    private PreviewChoice? _selectedChapter;

    [ObservableProperty]
    private string _state = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _stand = string.Empty;

    [ObservableProperty]
    private string _tier = string.Empty;

    [ObservableProperty]
    private string _fitted = string.Empty;

    [ObservableProperty]
    private string _chain = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNotice))]
    private string _notice = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDebt))]
    private string _debt = string.Empty;

    [ObservableProperty]
    private bool _isRaw;

    public bool HasNotice => Notice.Length > 0;

    public bool HasDebt => Debt.Length > 0;

    public int Kept => _composed.Count;

    [RelayCommand]
    private void Hide()
    {
        _hidden = true;
        Interlocked.Increment(ref _scopeVersion);

        Volatile.Read(ref _running)?.Cancel();
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task LoadAsync(CancellationToken token)
    {
        _hidden = false;
        _context ??= SynchronizationContext.Current;
        string? workId = _scope.ActiveWorkId;
        long version = Interlocked.Increment(ref _scopeVersion);
        using IDisposable? hold = workId is null ? null : _scope.TryHold(workId);

        if (workId is not null && (hold is null || !Current(workId, version)))
        {
            return;
        }

        PreviewSnapshot snapshot = await Task.Run(() => Collect(workId), token);

        if (!Current(workId, version))
        {
            return;
        }

        _loading = true;

        try
        {
            Apply(snapshot);
        }
        finally
        {
            _loading = false;
        }

        if (SelectedChapter is { } chapter)
        {
            await ComposeAsync(chapter.Id, token);
        }
    }

    partial void OnSelectedVolumeChanged(PreviewChoice? value)
    {
        Chapters.Clear();
        Clear();

        if (value is null)
        {
            SelectedChapter = null;

            return;
        }

        foreach (PreviewChoice chapter in Chaptered(value.Id))
        {
            Chapters.Add(chapter);
        }

        SelectedChapter = Chapters.FirstOrDefault();
    }

    partial void OnSelectedChapterChanged(PreviewChoice? value)
    {
        if (value is null)
        {
            Clear();

            return;
        }

        if (_loading)
        {
            return;
        }

        ComposeCommand.Execute(value.Id);
    }

    partial void OnIsRawChanged(bool value)
    {
        _ = value;

        if (SelectedChapter is { } chapter && _composed.ContainsKey(chapter.Id))
        {
            ComposeCommand.Execute(chapter.Id);
        }
    }

    private void OnMarked(string workId)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            Refresh(workId);

            return;
        }

        _context.Post(state => Refresh((string)state!), workId);
    }

    private void Refresh(string workId)
    {
        if (_hidden
            || !string.Equals(_shown, workId, StringComparison.Ordinal)
            || !string.Equals(_scope.ActiveWorkId, workId, StringComparison.Ordinal))
        {
            return;
        }

        Forget();

        if (SelectedChapter is { } chapter)
        {
            ComposeCommand.Execute(chapter.Id);
        }
    }

    [RelayCommand]
    private async Task ComposeAsync(string chapterId, CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId || chapterId.Length == 0)
        {
            return;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return;
        }

        if (_composed.TryGetValue(chapterId, out PreviewKept? held))
        {
            Recent(chapterId);
            Show(held.Composition);

            if (await HoldsAsync(held, token)
                || !Current(workId, version)
                || SelectedChapter?.Id != chapterId
                || !_composed.TryGetValue(chapterId, out PreviewKept? current)
                || !ReferenceEquals(current, held))
            {
                return;
            }

            _composed.Remove(chapterId);
            _recent.Remove(chapterId);
        }

        CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(token);
        CancellationToken running = linked.Token;

        if (Interlocked.Exchange(ref _running, linked) is { } earlier)
        {
            earlier.Cancel();
        }

        Clear();

        Stand = WorksPackageText.StatusPreviewComposing;

        try
        {
            AgentBudget budget = await Task.Run(() => _composer.Budget, running);

            if (!Current(workId, version))
            {
                return;
            }

            WorkComposition composed = await _composer.ComposeAsync(workId, chapterId, running);

            if (!Current(workId, version)
                || linked.IsCancellationRequested
                || SelectedChapter?.Id != chapterId)
            {
                return;
            }

            Keep(chapterId, new PreviewKept(composed, budget));

            Show(composed);
        }
        catch (OperationCanceledException)
        {
            if (Volatile.Read(ref _running) == linked && Current(workId, version))
            {
                Stand = string.Empty;
            }
        }
        catch (Exception failure) when (!linked.IsCancellationRequested && Current(workId, version))
        {
            _logger.LogWarning(failure, "章节 {ChapterId} 的上下文没能组装出来", chapterId);

            Clear();

            Stand = WorksPackageText.StatusPreviewFailed;
        }
        finally
        {
            Interlocked.CompareExchange(ref _running, null, linked);
            linked.Dispose();
        }
    }

    private void Keep(string chapterId, PreviewKept kept)
    {
        _composed[chapterId] = kept;

        Recent(chapterId);

        while (_recent.Count > KeptChapters)
        {
            _composed.Remove(_recent[0]);
            _recent.RemoveAt(0);
        }
    }

    private void Recent(string chapterId)
    {
        _recent.Remove(chapterId);
        _recent.Add(chapterId);
    }

    private void Forget()
    {
        _composed.Clear();
        _recent.Clear();
    }

    private async Task<bool> HoldsAsync(PreviewKept held, CancellationToken token)
    {
        try
        {
            return await Task.Run(() => _composer.Budget, token) == held.Budget;
        }
        catch (OperationCanceledException)
        {
            return true;
        }
    }

    private void Clear()
    {
        Parts.Clear();

        Stand = string.Empty;
        Tier = string.Empty;
        Fitted = string.Empty;
        Chain = string.Empty;
        Notice = string.Empty;
        Debt = string.Empty;
    }

    private void Show(WorkComposition composed)
    {
        Parts.Clear();

        Stand = composed.Stand switch
        {
            WorkCompositionStand.Ready => WorksPackageText.StatusPreviewReady,
            WorkCompositionStand.Asks => WorksPackageText.StatusPreviewAsks,
            WorkCompositionStand.Blocked => WorksPackageText.StatusPreviewBlocked,
            _ => WorksPackageText.NonePreviewChapter
        };

        Notice = composed.Notice;
        Debt = composed.Debt.Length == 0
            ? string.Empty
            : WorksPackageText.NoticePreviewDebt(composed.Debt);

        if (composed.Stand == WorkCompositionStand.Unavailable)
        {
            Tier = string.Empty;
            Fitted = string.Empty;
            Chain = string.Empty;

            return;
        }

        Tier = Named(composed.Tier);
        Fitted = composed.Budget.IsKnown
            ? WorksPackageText.SummaryPreviewFitted(
                Counted(composed.Budget.FittedTokens),
                Counted(composed.Budget.BudgetTokens))
            : WorksPackageText.SummaryPreviewUnknown;

        Chain = Chained(composed.Budget);

        if (composed.Stand == WorkCompositionStand.Blocked && composed.Sections.Count == 0)
        {
            return;
        }

        Parts.Add(new PreviewPart(
            WorksPackageText.SectionPreviewSystem,
            "role + output_contract",
            composed.SystemPrompt,
            WorksPackageText.SummaryPreviewSection(Counted(composed.SystemTokens))));

        foreach (WorkCompositionSection section in composed.Sections)
        {
            Parts.Add(Parted(section));
        }
    }

    private static string Chained(WorkCompositionBudget budget)
    {
        if (!budget.IsKnown)
        {
            return string.Empty;
        }

        if (!budget.IsWindowKnown)
        {
            return WorksPackageText.SummaryPreviewShortChain(
                Counted(budget.InputTokens),
                Counted(budget.HistoryTokens),
                WorkAllocation.Count(budget.HistoryChapters),
                Counted(budget.EnvelopeTokens),
                Counted(budget.SafetyTokens),
                Counted(budget.BudgetTokens));
        }

        return WorksPackageText.SummaryPreviewChain(
            Counted(budget.ContextTokens),
            Counted(budget.OutputTokens),
            Counted(budget.HistoryTokens),
            WorkAllocation.Count(budget.HistoryChapters),
            Counted(budget.EnvelopeTokens),
            Counted(budget.SafetyTokens),
            Counted(budget.BudgetTokens));
    }

    private PreviewPart Parted(WorkCompositionSection section)
    {
        string measure = section.Dropped
            ? WorksPackageText.SummaryPreviewDropped(Counted(section.Shadow))
            : section.Shadow > 0
                ? WorksPackageText.SummaryPreviewTrimmed(
                    Counted(section.Tokens),
                    Counted(section.Shadow))
                : WorksPackageText.SummaryPreviewSection(Counted(section.Tokens));

        return new PreviewPart(
            Titled(section.Key),
            section.Key,
            IsRaw ? Wrapped(section) : section.Body,
            measure)
        {
            IsDropped = section.Dropped
        };
    }

    private static string Wrapped(WorkCompositionSection section)
    {
        return section.Body.Length == 0
            ? string.Empty
            : string.Concat("<", section.Key, ">\n", section.Body, "\n</", section.Key, ">");
    }

    private static string Titled(string key)
    {
        return key switch
        {
            WorkBudgetSections.Constraints => WorksPackageText.SectionPreviewConstraints,
            WorkBudgetSections.ChapterPlan => WorksPackageText.SectionPreviewPlan,
            WorkBudgetSections.ChangesSkeleton => WorksPackageText.SectionPreviewSkeleton,
            WorkBudgetSections.References => WorksPackageText.SectionPreviewReferences,
            WorkBudgetSections.Background => WorksPackageText.SectionPreviewBackground,
            WorkBudgetSections.Memory => WorksPackageText.SectionPreviewMemory,
            _ => WorksPackageText.SectionPreviewTask
        };
    }

    private static string Named(WorkBudgetTier tier)
    {
        return tier switch
        {
            WorkBudgetTier.Full => WorksPackageText.TierPreviewFull,
            WorkBudgetTier.LeanMemory => WorksPackageText.TierPreviewLeanMemory,
            WorkBudgetTier.DigestMemory => WorksPackageText.TierPreviewDigestMemory,
            WorkBudgetTier.NoMemory => WorksPackageText.TierPreviewNoMemory,
            WorkBudgetTier.LeanDesign => WorksPackageText.TierPreviewLeanDesign,
            WorkBudgetTier.TrimmedDesign => WorksPackageText.TierPreviewTrimmedDesign,
            _ => WorksPackageText.TierPreviewBlocked
        };
    }

    private static string Counted(int tokens)
    {
        return WorkAllocation.Count(tokens);
    }

    private IReadOnlyList<PreviewChoice> Chaptered(string volumeId)
    {
        return _chapters.TryGetValue(volumeId, out IReadOnlyList<PreviewChoice>? held) ? held : [];
    }

    private bool Current(string? workId, long version)
    {
        return !_hidden
            && version == Interlocked.Read(ref _scopeVersion)
            && string.Equals(workId, _scope.ActiveWorkId, StringComparison.Ordinal);
    }

    private PreviewSnapshot Collect(string? workId)
    {
        if (workId is null)
        {
            return new PreviewSnapshot(WorksPackageText.StatusPackageNever, string.Empty, []);
        }

        WorkPackageManifest? manifest = _packages.Manifest(workId);
        string state = WorkPackages.Overall(_packages.Freshness(workId, manifest)) switch
        {
            WorkPackageState.Latest => WorksPackageText.StatusPackageLatest,
            WorkPackageState.Changed => WorksPackageText.StatusPackageChanged,
            _ => WorksPackageText.StatusPackageNever
        };

        if (manifest is null)
        {
            return new PreviewSnapshot(state, string.Empty, []) { WorkId = workId };
        }

        Dictionary<string, IReadOnlyList<PreviewChoice>> chapters = new(StringComparer.Ordinal);

        foreach (string volumeId in manifest.Volumes)
        {
            chapters[volumeId] =
            [
                .. (_packages.Content(workId, volumeId)?.Slices ?? [])
                    .Select(slice => new PreviewChoice(slice.Chapter, Numbered(slice)))
            ];
        }

        return new PreviewSnapshot(
            state,
            WorksPackageText.SummaryPreviewScale(
                WorkAllocation.Count(manifest.Volumes.Count),
                WorkAllocation.Count(manifest.Chapters)),
            [.. manifest.Volumes.Select(volumeId => new PreviewChoice(volumeId, Titled(workId, volumeId)))])
        {
            WorkId = workId,
            Chapters = chapters
        };
    }

    private void Apply(PreviewSnapshot snapshot)
    {
        bool same = snapshot.WorkId.Length > 0
            && string.Equals(snapshot.WorkId, _shown, StringComparison.Ordinal);
        string? keptVolume = same ? SelectedVolume?.Id : null;
        string? keptChapter = same ? SelectedChapter?.Id : null;

        _shown = snapshot.WorkId;

        Volumes.Clear();
        Chapters.Clear();
        Forget();
        _chapters.Clear();

        Clear();

        foreach ((string volumeId, IReadOnlyList<PreviewChoice> chapters) in snapshot.Chapters)
        {
            _chapters[volumeId] = chapters;
        }

        State = snapshot.State;
        Summary = snapshot.Summary;

        foreach (PreviewChoice volume in snapshot.Volumes)
        {
            Volumes.Add(volume);
        }

        SelectedVolume = null;
        SelectedVolume = Volumes.FirstOrDefault(choice => choice.Id == keptVolume) ?? Volumes.FirstOrDefault();

        if (Chapters.FirstOrDefault(choice => choice.Id == keptChapter) is { } kept)
        {
            SelectedChapter = kept;
        }
    }

    private static string Numbered(WorkPackageSlice slice)
    {
        return slice.Number <= 0
            ? slice.Title
            : string.Concat(WorkAllocation.Count(slice.Number), " ", slice.Title);
    }

    private string Titled(string workId, string volumeId)
    {
        foreach (WorkIndexEntry entry in _storage.Entries(workId, WorkDomains.VolumeKey))
        {
            if (string.Equals(entry.Id, volumeId, StringComparison.Ordinal))
            {
                return entry.Title;
            }
        }

        return volumeId;
    }

    private sealed record PreviewSnapshot(
        string State,
        string Summary,
        IReadOnlyList<PreviewChoice> Volumes)
    {
        public string WorkId { get; init; } = string.Empty;

        public IReadOnlyDictionary<string, IReadOnlyList<PreviewChoice>> Chapters { get; init; } =
            new Dictionary<string, IReadOnlyList<PreviewChoice>>(StringComparer.Ordinal);
    }

    private sealed record PreviewKept(WorkComposition Composition, AgentBudget Budget);
}
