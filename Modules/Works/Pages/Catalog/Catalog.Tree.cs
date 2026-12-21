using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed class CatalogTree
{
    private readonly WorkLibrary _library;

    private readonly WorkTreeBuilder _builder;

    private readonly WorkScope _scope;

    private readonly WorkActivation _activation;

    private readonly WorkLedgerStore _ledgerStore;

    private readonly WorkSwitch _switch;

    private readonly ILogger _logger;

    private readonly Action _grown;

    private readonly Dispatcher? _dispatcher;

    private IReadOnlyList<WorkNode> _works = [];

    private IReadOnlyList<ITreeNode> _concept = [];

    private IReadOnlyList<ITreeNode> _ledger = [];

    private string? _conceptWorkId;

    private readonly AsyncLocal<int> _restoring = new();

    private bool _refreshing;

    private bool _refreshQueued;

    public CatalogTree(
        WorkLibrary library,
        WorkTreeBuilder builder,
        WorkScope scope,
        WorkActivation activation,
        WorkLedgerStore ledgerStore,
        WorkSwitch workSwitch,
        ILogger logger,
        Action grown)
    {
        _library = library;
        _builder = builder;
        _scope = scope;
        _activation = activation;
        _ledgerStore = ledgerStore;
        _switch = workSwitch;
        _logger = logger;
        _grown = grown;
        _dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
    }

    public bool IsEmpty { get; private set; } = true;

    public bool IsRestoring => _restoring.Value > 0;

    public IReadOnlyList<ITreeNode> Roots(WorkTreeMode mode)
    {
        return mode switch
        {
            WorkTreeMode.Manuscript => _works,
            WorkTreeMode.Ledger => _ledger,
            _ => _concept
        };
    }

    public WorkNode? FindWork(string workId)
    {
        return _works.FirstOrDefault(node => node.Id == workId);
    }

    public void Retitle(string nodeKey, string title)
    {
        WorkTreeBuilder.Retitle(_works, nodeKey, title);
        WorkTreeBuilder.Retitle(_concept, nodeKey, title);
    }

    public void Collapse()
    {
        Collapse(_works);
        Collapse(_concept);
    }

    public async Task RebuildAsync(CancellationToken token, bool resume = false)
    {
        HashSet<string> expanded = [];

        WorkTreeBuilder.CollectExpanded(_works, expanded);

        IReadOnlyList<WorkItem> works = await _library.ListAsync(token);

        _works = _builder.Manuscript(works, Activate);

        _restoring.Value++;

        try
        {
            await WorkTreeBuilder.RestoreAsync(_works, expanded, token);
        }
        finally
        {
            _restoring.Value--;
        }

        if (_scope.ActiveWorkId is { } active && works.All(item => item.Id != active || item.Orphaned))
        {
            _scope.Clear();
        }

        await ResumeAsync(token, resume);

        await RefreshConceptAsync(token);

        IsEmpty = works.Count == 0;
    }

    public async Task RegrowAsync(string workId, CancellationToken token)
    {
        WorkNode? work = _works.FirstOrDefault(node => node.Id == workId);

        if (work is not null)
        {
            HashSet<string> expanded = [];

            WorkTreeBuilder.CollectExpanded(work.Children, expanded);

            work.Reset();

            _restoring.Value++;

            try
            {
                await work.EnsureChildrenAsync(token);
                await WorkTreeBuilder.RestoreAsync(work.Children, expanded, token);
            }
            finally
            {
                _restoring.Value--;
            }
        }

        if (_scope.ActiveWorkId == workId)
        {
            HashSet<string> expanded = [];

            WorkTreeBuilder.CollectExpanded(_concept, expanded);

            await RefreshConceptAsync(token);

            _restoring.Value++;

            try
            {
                await WorkTreeBuilder.RestoreAsync(_concept, expanded, token);
            }
            finally
            {
                _restoring.Value--;
            }
        }
    }

    public async Task<bool> FollowAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is { } activated)
        {
            _activation.Remember(activated, _scope.ActiveTitle);

            if (_works.FirstOrDefault(node => node.Id == activated) is { } work)
            {
                try
                {
                    await RevealAsync(work, token);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }
        }

        if (_conceptWorkId == _scope.ActiveWorkId)
        {
            return true;
        }

        try
        {
            await RefreshConceptAsync(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception failure)
        {
            _logger.LogError(failure, "构思目录树刷新失败，作品 {WorkId}", _scope.ActiveWorkId);

            _concept = [];
            _ledger = [];
            _conceptWorkId = _scope.ActiveWorkId;
        }

        return true;
    }

    public void Touched(string workId)
    {
        if (_scope.ActiveWorkId != workId)
        {
            return;
        }

        if (_dispatcher is null)
        {
            _ = RefreshTouchedAsync(workId);

            return;
        }

        _dispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() =>
            {
                if (_scope.ActiveWorkId == workId)
                {
                    _ = RefreshTouchedAsync(workId);
                }
            }));
    }

    private async Task RefreshTouchedAsync(string workId)
    {
        if (_refreshing)
        {
            _refreshQueued = true;

            return;
        }

        _refreshing = true;

        try
        {
            do
            {
                _refreshQueued = false;

                await RegrowAsync(workId, CancellationToken.None);

                _grown();
            }
            while (_refreshQueued && _scope.ActiveWorkId == workId);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception failure)
        {
            _logger.LogWarning(failure, "域数据落盘后刷新目录树失败：{WorkId}", workId);
        }
        finally
        {
            _refreshing = false;
        }
    }

    public async Task RevealAsync(WorkNode work, CancellationToken token)
    {
        await work.EnsureChildrenAsync(token);

        if (_scope.ActiveWorkId != work.Id)
        {
            return;
        }

        _restoring.Value++;

        try
        {
            work.IsExpanded = true;

            WorkTreeBuilder.CollapseOthers(_works, work);
        }
        finally
        {
            _restoring.Value--;
        }
    }

    private async Task RefreshConceptAsync(CancellationToken token)
    {
        string? workId = _scope.ActiveWorkId;

        if (workId is not null && await _ledgerStore.RecoverAsync(workId, token))
        {
            _logger.LogWarning("作品 {WorkId} 上一次账本写回没有收尾，打开时补做了一次", workId);
        }

        _concept = workId is null ? [] : await _builder.ConceptAsync(workId, token);
        _conceptWorkId = workId;
        _ledger = workId is null ? [] : await _builder.LedgerAsync(workId, token);
    }

    private async Task ResumeAsync(CancellationToken token, bool resume)
    {
        if (!resume || _works.Count == 0)
        {
            return;
        }

        WorkNode wanted;

        if (_scope.ActiveWorkId is { } active)
        {
            if (_works.FirstOrDefault(node => node.Id == active) is not { IsExpanded: false } waiting)
            {
                return;
            }

            wanted = waiting;
        }
        else
        {
            string? remembered = await _activation.RememberedAsync(token);

            if ((_works.FirstOrDefault(node => node.Id == remembered && !node.Orphaned)
                ?? _works.FirstOrDefault(node => !node.Orphaned)) is not { } intact)
            {
                return;
            }

            wanted = intact;
        }

        await wanted.EnsureChildrenAsync(token);

        _restoring.Value++;

        try
        {
            wanted.IsExpanded = true;

            WorkTreeBuilder.CollapseOthers(_works, wanted);

            _scope.Activate(wanted.Id, wanted.Title);
        }
        finally
        {
            _restoring.Value--;
        }

        _activation.Remember(wanted.Id, wanted.Title);

        _logger.LogDebug("打开时激活了作品 {WorkId}", wanted.Id);
    }

    private bool Activate(WorkNode work)
    {
        if (IsRestoring)
        {
            return true;
        }

        if (!_switch.Admits(work.Id, work.Title))
        {
            return false;
        }

        WorkTreeBuilder.CollapseOthers(_works, work);

        _scope.Activate(work.Id, work.Title);

        return true;
    }

    private static void Collapse(IEnumerable<ITreeNode> nodes)
    {
        foreach (ITreeNode node in nodes)
        {
            node.IsExpanded = false;

            Collapse(node.Children);
        }
    }
}
