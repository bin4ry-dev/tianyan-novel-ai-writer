using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Collections;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Menus;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public partial class CatalogViewModel : ObservableObject
{
    private readonly WorkLibrary _library;

    private readonly WorkStructure _structure;

    private readonly WorkStorage _storage;

    private readonly WorkScope _scope;

    private readonly WorkExports _exports;

    private readonly IStorageShell _shell;

    private readonly SheetPages _sheets;

    private readonly ProsePages _prose;

    private readonly WorkNavigator _navigator;

    private readonly WorkPlanning _planning;

    private readonly WorkSwitch _workSwitch;

    private readonly Func<string, bool, CancellationToken, Task> _generateScale;

    private readonly PackagingPages _packaging;

    private readonly LedgerPages _ledgerPages;

    private readonly PreviewPages _previewPages;

    private readonly AuditPages _auditPages;

    private readonly ILogger<CatalogViewModel> _logger;

    private readonly CatalogDrop _drop;

    private readonly CatalogTree _tree;

    private readonly CatalogLifecycle _lifecycle;

    private readonly Dispatcher? _dispatcher;

    private long _scopeVersion;

    private long _selectionVersion;

    public CatalogViewModel(
        WorkLibrary library,
        WorkStructure structure,
        WorkStorage storage,
        WorkTreeBuilder builder,
        WorkScope scope,
        WorkActivation activation,
        IInput input,
        IConfirm confirm,
        WorkRemovals removals,
        WorkRevisions revisions,
        WorkDeletion deletion,
        WorkExports exports,
        IStorageShell shell,
        SheetPages sheets,
        ProsePages prose,
        PackagingPages packaging,
        LedgerPages ledger,
        PreviewPages preview,
        AuditPages audit,
        WorkLedgerStore ledgerStore,
        WorkNavigator navigator,
        WorkPlanning planning,
        ILogger<CatalogViewModel> logger,
        Func<string, bool, CancellationToken, Task> generateScale)
    {
        _generateScale = generateScale;
        _planning = planning;
        _library = library;
        _structure = structure;
        _storage = storage;
        _scope = scope;
        _exports = exports;
        _shell = shell;
        _sheets = sheets;
        _prose = prose;
        _packaging = packaging;
        _ledgerPages = ledger;
        _previewPages = preview;
        _auditPages = audit;
        _navigator = navigator;
        _logger = logger;
        _drop = new CatalogDrop(storage, placement => MoveCommand.Execute(placement));
        WorkSwitch workSwitch = new(scope, library, confirm);
        _workSwitch = workSwitch;
        _tree = new CatalogTree(library, builder, scope, activation, ledgerStore, workSwitch, logger, Grown);
        _lifecycle = new CatalogLifecycle(
            library,
            structure,
            scope,
            activation,
            removals,
            revisions,
            deletion,
            _tree,
            sheets,
            prose,
            workSwitch,
            input,
            confirm);
        _selectedMode = WorkModes.Find(WorkModes.Default);

        _dispatcher = Dispatcher.FromThread(Thread.CurrentThread);

        scope.OnChanged(workId =>
        {
            Interlocked.Increment(ref _scopeVersion);
            Followed(workId);
        });
        scope.OnRetitled(Retitled);
        scope.OnTouched(_tree.Touched);
        scope.OnReopened(() => LoadCommand.Execute(null));
        _navigator.OnLocated(Located);
    }

    public event Action<ITreeNode>? Reveals;

    public ITreeDropTarget Drop => _drop;

    public IReadOnlyList<WorkModeRow> Modes => WorkModes.Table;

    [ObservableProperty]
    private WorkModeRow _selectedMode;

    [ObservableProperty]
    private IReadOnlyList<ITreeNode> _roots = [];

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveNotice))]
    private string _activeTitle = string.Empty;

    [ObservableProperty]
    private ITreeNode? _selectedNode;

    [ObservableProperty]
    private string _filter = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [ObservableProperty]
    private bool _isSearching;

    [ObservableProperty]
    private Func<ITreeNode, bool>? _treeFilter;

    public WorkTreeMode Mode => SelectedMode.Mode;

    public string SearchHint => IsSearching ? CollectionsText.SearchClose : CollectionsText.Search;

    public string ActiveNotice => string.IsNullOrEmpty(ActiveTitle) ? string.Empty : WorksText.NoticeActiveWork(ActiveTitle);

    public IReadOnlyList<MenuEntry> Menu =>
        MenuEntries.Compose(
            [
                new MenuEntry(WorksText.MenuNewWork, NewWorkCommand),
                new MenuEntry(WorksText.MenuNewChild, NewChildCommand),
                new MenuEntry(WorksText.MenuRename, RenameCommand),
                Categories(),
                new MenuEntry(WorksPlanText.MenuScale, ScaleCommand),
                new MenuEntry(WorksText.MenuMoveUp, MoveUpCommand),
                new MenuEntry(WorksText.MenuMoveDown, MoveDownCommand),
                new MenuEntry(WorksText.MenuDelete, DeleteCommand),
                new MenuEntry(WorksText.MenuExport, ExportCommand)
            ],
            MenuEntries.Standard(CollapseAllCommand, LoadCommand));

    private MenuEntry Categories()
    {
        WorkEntryNode? entry = SelectedNode as WorkEntryNode;
        IReadOnlyList<WorkCategoryRow> rows = entry is null
            ? []
            : WorkCategories.Fixed(entry.DomainKey);

        if (rows.Count < 2)
        {
            return new MenuEntry(WorksText.MenuRecategorize, string.Empty, null, null) { IsEnabled = false };
        }

        string standing = entry!.CategoryKey ?? WorkCategories.Fallback(entry.DomainKey)?.Key ?? string.Empty;

        return new MenuEntry(WorksText.MenuRecategorize, string.Empty, null, null)
        {
            Detail = WorkCategories.Find(entry.DomainKey, standing)?.Name ?? string.Empty,
            Children =
            [
                .. rows.Select(row => new MenuEntry(row.Name, string.Empty, RecategorizeCommand, row.Key)
                {
                    IsChecked = row.Key == standing
                })
            ]
        };
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken token)
    {
        _structure.Forget();

        try
        {
            await RebuildAsync(token, true);
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand]
    private async Task NewWorkAsync(CancellationToken token)
    {
        WorkItem created;

        try
        {
            created = await _library.CreateAsync(token);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Status = WorksText.StatusWorkCreateFailed;

            return;
        }
        catch (InvalidOperationException)
        {
            Status = WorksText.StatusRestoreBusy;

            return;
        }

        await RebuildAsync(token);

        SelectedNode = _tree.FindWork(created.Id);
    }

    [RelayCommand(CanExecute = nameof(CanNewChild))]
    private async Task NewChildAsync(CancellationToken token)
    {
        if (CatalogLifecycle.Target(SelectedNode, Mode) is not { } target)
        {
            return;
        }

        if (await _lifecycle.CreateEntryAsync(target, token) is not { } created)
        {
            Status = WorksText.StatusPositionRefused;

            return;
        }

        await RegrowAsync(target.WorkId, token);

        SelectedNode = Find(Roots, string.Concat(target.WorkId, "|", target.DomainKey, "|", created.Id));
    }

    private bool CanNewChild()
    {
        return CatalogLifecycle.Target(SelectedNode, Mode) is not null;
    }

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync(CancellationToken token)
    {
        bool recovering = SelectedNode is WorkNode { Orphaned: true };

        if (!await _lifecycle.RenameAsync(SelectedNode, token))
        {
            return;
        }

        ActiveTitle = _scope.ActiveTitle;

        if (recovering)
        {
            await RebuildAsync(token);
        }
    }

    private bool CanRename()
    {
        return SelectedNode is WorkNode or WorkEntryNode;
    }

    [RelayCommand]
    private async Task RecategorizeAsync(string? categoryKey, CancellationToken token)
    {
        if (SelectedNode is not WorkEntryNode entry)
        {
            return;
        }

        try
        {
            if (await _lifecycle.RecategorizeAsync(entry, categoryKey, token) is not { } wanted)
            {
                return;
            }

            Status = WorksText.StatusRecategorized(entry.Title, wanted.Name);

            await RegrowAsync(entry.WorkId, token);

            Reveal(entry.NodeKey);
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenEntry))]
    private async Task OpenEntryAsync(CancellationToken token)
    {
        if (SelectedNode is WorkLedgerLeafNode leaf)
        {
            Show(leaf.LeafKey);

            return;
        }

        try
        {
            if (SelectedNode is WorkCategoryNode category)
            {
                await _sheets.OpenReadOnlyAsync(category.WorkId, category.DomainKey, category.Title, token);

                return;
            }

            if (SelectedNode is WorkDomainNode domain && domain.Children.Count == 0)
            {
                await _sheets.OpenReadOnlyAsync(domain.WorkId, domain.Key, domain.Title, token);

                return;
            }

            if (SelectedNode is not WorkEntryNode entry)
            {
                return;
            }

            if (Mode == WorkTreeMode.Manuscript && ProsePages.Opens(entry.DomainKey))
            {
                await _prose.OpenAsync(entry.WorkId, entry.Id, entry.Title, token);

                return;
            }

            await _sheets.OpenAsync(entry.WorkId, entry.DomainKey, entry.Id, entry.Title, token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool CanOpenEntry()
    {
        return SelectedNode switch
        {
            WorkLedgerLeafNode => true,
            WorkCategoryNode category => SheetPages.Opens(category.DomainKey),
            WorkDomainNode domain => domain.Children.Count == 0 && SheetPages.Opens(domain.Key),
            WorkEntryNode entry => SheetPages.Opens(entry.DomainKey)
                || (Mode == WorkTreeMode.Manuscript && ProsePages.Opens(entry.DomainKey)),
            _ => false
        };
    }

    private void Show(string leafKey)
    {
        switch (leafKey)
        {
            case WorkLedgerLeaves.Package:
                _packaging.Open();

                break;

            case WorkLedgerLeaves.Preview:
                _previewPages.Open();

                break;

            case WorkLedgerLeaves.Audit:
                _auditPages.Open();

                break;

            default:
                _ledgerPages.Open();

                break;
        }
    }

    [RelayCommand]
    private async Task MoveAsync(WorkPlacement? placement, CancellationToken token)
    {
        if (placement is null)
        {
            return;
        }

        try
        {
            if (await _structure.MoveAsync(
                placement.WorkId,
                placement.DomainKey,
                placement.EntryId,
                placement.ParentId,
                placement.Index,
                token))
            {
                await RegrowAsync(placement.WorkId, token);

                Reveal(string.Concat(placement.WorkId, "|", placement.DomainKey, "|", placement.EntryId));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private Task MoveUpAsync(CancellationToken token)
    {
        return ShiftAsync(-1, token);
    }

    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private Task MoveDownAsync(CancellationToken token)
    {
        return ShiftAsync(1, token);
    }

    private bool CanMoveUp()
    {
        return Neighbours(-1);
    }

    private bool CanMoveDown()
    {
        return Neighbours(1);
    }

    private bool Neighbours(int step)
    {
        if (SelectedNode is not WorkEntryNode entry || WorkFrame.Structural(entry.DomainKey))
        {
            return false;
        }

        IReadOnlyList<WorkIndexEntry> rows = _storage.Entries(entry.WorkId, entry.DomainKey);
        WorkIndexEntry? self = null;

        for (int index = 0; index < rows.Count; index++)
        {
            if (rows[index].Id == entry.Id)
            {
                self = rows[index];

                break;
            }
        }

        if (self is null)
        {
            return false;
        }

        Func<WorkIndexEntry, bool>? counts = Counts(entry);

        for (int index = 0; index < rows.Count; index++)
        {
            WorkIndexEntry row = rows[index];

            if (ReferenceEquals(row, self) || row.ParentId != self.ParentId)
            {
                continue;
            }

            if (counts is not null && !counts(row))
            {
                continue;
            }

            if (Math.Sign(WorkStorage.Compare(row, self)) == step)
            {
                return true;
            }
        }

        return false;
    }

    private Func<WorkIndexEntry, bool>? Counts(WorkEntryNode entry)
    {
        return Mode == WorkTreeMode.Manuscript && entry.DomainKey == WorkDomains.ChapterKey
            ? WorkTreeBuilder.Written
            : null;
    }

    private async Task ShiftAsync(int step, CancellationToken token)
    {
        if (SelectedNode is not WorkEntryNode entry)
        {
            return;
        }

        try
        {
            if (await _structure.ShiftAsync(
                entry.WorkId,
                entry.DomainKey,
                entry.Id,
                step,
                Counts(entry),
                token))
            {
                await RegrowAsync(entry.WorkId, token);

                Reveal(entry.NodeKey);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void Reveal(string nodeKey)
    {
        if (Find(Roots, nodeKey) is { } found)
        {
            SelectedNode = found;

            Reveals?.Invoke(found);
        }
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync(CancellationToken token)
    {
        try
        {
            switch (SelectedNode)
            {
                case WorkNode work when await _lifecycle.RemoveWorkAsync(work, token):
                    SelectedNode = null;

                    await RebuildAsync(token);

                    break;

                case WorkEntryNode entry when await _lifecycle.RemoveEntryAsync(entry, token):
                    SelectedNode = null;

                    await RegrowAsync(entry.WorkId, token);

                    break;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool CanDelete()
    {
        return SelectedNode is WorkNode or WorkEntryNode;
    }

    [RelayCommand(CanExecute = nameof(CanScale))]
    private async Task ScaleAsync(CancellationToken token)
    {
        if (SelectedNode is not WorkNode work)
        {
            return;
        }

        if (_scope.Holds(work.Id))
        {
            return;
        }

        WorkPlanningResult settled = await Task.Run(() => _planning.Ask(work.Id), token);

        if (!settled.Confirmed || settled.Record is null)
        {
            Status = settled.Notice;

            return;
        }

        await RegrowAsync(work.Id, token);
        Status = WorksPlanText.SummaryScaleSettled(
            settled.Record.GenreKey,
            settled.Record.TotalChapters,
            settled.Record.TotalVolumes);

        if (_workSwitch.Request(work.Id, work.Title) is WorkSwitchOutcome.Current or WorkSwitchOutcome.Switched)
        {
            await _generateScale(work.Id, settled.Planned, token);
        }
    }

    private bool CanScale()
    {
        return SelectedNode is WorkNode;
    }

    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync(CancellationToken token)
    {
        if (SelectedNode is not WorkNode work)
        {
            return;
        }

        long scopeVersion = Interlocked.Read(ref _scopeVersion);
        long selectionVersion = Interlocked.Read(ref _selectionVersion);
        using IDisposable? hold = _scope.TryHold(work.Id);

        if (hold is null || !ExportCurrent(work.Id, scopeVersion, selectionVersion))
        {
            return;
        }

        try
        {
            if (await _exports.RunAsync(work.Id, work.Title, token) is not { } done
                || !ExportCurrent(work.Id, scopeVersion, selectionVersion))
            {
                return;
            }

            Status = WorksText.StatusExported(done.Chapters, done.Entries);

            await _shell.TryOpenDirectoryAsync(done.Directory);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private bool ExportCurrent(string workId, long scopeVersion, long selectionVersion)
    {
        return scopeVersion == Interlocked.Read(ref _scopeVersion)
            && selectionVersion == Interlocked.Read(ref _selectionVersion)
            && SelectedNode is WorkNode selected
            && selected.Id == workId;
    }

    private bool CanExport()
    {
        return SelectedNode is WorkNode;
    }

    [RelayCommand]
    private void CollapseAll()
    {
        _tree.Collapse();

        Roots = [.. Active()];
    }

    partial void OnSelectedModeChanged(WorkModeRow value)
    {
        Roots = [.. Active()];

        NewChildCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        OpenEntryCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedNodeChanging(ITreeNode? oldValue, ITreeNode? newValue)
    {
        Interlocked.Increment(ref _selectionVersion);
    }

    partial void OnSelectedNodeChanged(ITreeNode? value)
    {
        NewChildCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        OpenEntryCommand.NotifyCanExecuteChanged();
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        ExportCommand.NotifyCanExecuteChanged();
    }

    partial void OnFilterChanged(string value)
    {
        string wanted = value.Trim();

        TreeFilter = wanted.Length == 0 ? null : node => Matches(node, wanted);
    }

    partial void OnIsSearchingChanged(bool value)
    {
        OnPropertyChanged(nameof(SearchHint));

        if (!value)
        {
            Filter = string.Empty;
        }
    }

    private static bool Matches(ITreeNode node, string wanted)
    {
        return node is WorkTreeNode { } titled
            && node is WorkEntryNode or WorkNode
            && (titled.Title.Contains(wanted, StringComparison.CurrentCultureIgnoreCase)
                || titled.Label.Contains(wanted, StringComparison.CurrentCultureIgnoreCase));
    }

    private IReadOnlyList<ITreeNode> Active()
    {
        return _tree.Roots(Mode);
    }

    private async Task RebuildAsync(CancellationToken token, bool resume = false)
    {
        await _tree.RebuildAsync(token, resume);

        IsEmpty = _tree.IsEmpty;
        ActiveTitle = _scope.ActiveTitle;
        Roots = [.. Active()];
    }

    private async Task RegrowAsync(string workId, CancellationToken token)
    {
        await _tree.RegrowAsync(workId, token);

        Roots = [.. Active()];
    }

    private void Grown()
    {
        Roots = [.. Active()];
    }

    private void Followed(string? workId)
    {
        if (_tree.IsRestoring)
        {
            return;
        }

        ActiveTitle = _scope.ActiveTitle;

        ActivateCommand.Execute(null);
    }

    private void Retitled(string workId, string title)
    {
        _tree.Retitle(workId, title);

        ActiveTitle = _scope.ActiveTitle;
    }

    private void Located(WorkLocation location)
    {
        if (_dispatcher is null)
        {
            _ = LocateAsync(location);

            return;
        }

        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _ = LocateAsync(location)));
    }

    private async Task LocateAsync(WorkLocation location)
    {
        if (_scope.ActiveWorkId != location.WorkId)
        {
            return;
        }

        try
        {
            SelectedMode = WorkModes.Find(location.Mode);

            string nodeKey = string.Concat(location.WorkId, "|", location.DomainKey, "|", location.EntryId);

            if (location.Mode == WorkTreeMode.Manuscript
                && _tree.FindWork(location.WorkId) is { } work)
            {
                await work.EnsureChildrenAsync(CancellationToken.None);

                Roots = [.. Active()];
            }

            if (Find(Roots, nodeKey) is null)
            {
                await RegrowAsync(location.WorkId, CancellationToken.None);
            }

            if (_dispatcher is null)
            {
                Reveal(nodeKey);
            }
            else
            {
                await _dispatcher.InvokeAsync(() => { Reveal(nodeKey); }, DispatcherPriority.Background);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception failure)
        {
            _logger.LogWarning(failure, "从对话卡片定位目录树失败：{WorkId}", location.WorkId);
        }
    }

    [RelayCommand]
    private async Task ActivateAsync(CancellationToken token)
    {
        if (await _tree.FollowAsync(token))
        {
            Roots = [.. Active()];
        }
    }

    private static ITreeNode? Find(IEnumerable<ITreeNode> nodes, string nodeKey)
    {
        foreach (ITreeNode node in nodes)
        {
            if (node is not WorkTreeNode work)
            {
                continue;
            }

            if (work.NodeKey == nodeKey)
            {
                return work;
            }

            ITreeNode? found = Find(work.Children, nodeKey);

            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
