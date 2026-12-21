using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Menus;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record ConversationWanted(string WorkId, string Title, ConversationChoice? Choice);

public sealed partial class ConversationCatalog : ObservableObject
{
    private readonly WorkScope _scope;

    private readonly ConversationTree _tree;

    private readonly ConversationLifecycle _lifecycle;

    private readonly WorkSwitch _switch;

    private readonly Func<ConversationChoice?> _current;

    private readonly Action<ConversationChoice?> _setCurrent;

    private readonly Func<bool> _isRunning;

    private readonly Func<CancellationToken, Task> _open;

    private readonly Func<CancellationToken, Task> _main;

    private readonly Func<IAsyncRelayCommand> _reload;

    private readonly Action<ConversationChoice?> _aim;

    private readonly Action<string> _status;

    private IReadOnlyList<MenuEntry>? _menu;

    public ConversationCatalog(
        WorkScope scope,
        ConversationTree tree,
        ConversationLifecycle lifecycle,
        WorkSwitch workSwitch,
        IConfirm confirm,
        SynchronizationContext? context,
        Func<ConversationChoice?> current,
        Action<ConversationChoice?> setCurrent,
        Func<bool> isRunning,
        Func<CancellationToken, Task> open,
        Func<CancellationToken, Task> main,
        Func<IAsyncRelayCommand> reload,
        Action<ConversationChoice?> aim,
        Action<string> status)
    {
        _scope = scope;
        _tree = tree;
        _lifecycle = lifecycle;
        _switch = workSwitch;
        _current = current;
        _setCurrent = setCurrent;
        _isRunning = isRunning;
        _open = open;
        _main = main;
        _reload = reload;
        _aim = aim;
        _status = status;

        Selection = new ConversationSelection(
            confirm,
            context,
            node => SelectedNode = node,
            setCurrent);
    }

    public ConversationSelection Selection { get; }

    public bool IsEmpty => Roots.Count == 0;

    public IReadOnlyList<MenuEntry> Menu => _menu ??= ConversationMenu.Compose(this, _reload());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<ITreeNode> _roots = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    [NotifyCanExecuteChangedFor(nameof(NewConversationCommand))]
    [NotifyCanExecuteChangedFor(nameof(RenameConversationCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteConversationCommand))]
    private ITreeNode? _selectedNode;

    public async Task RebuildAsync(CancellationToken token)
    {
        Roots = await _tree.RebuildAsync(token);
    }

    public void Show(ITreeNode? node, ConversationChoice? choice)
    {
        Selection.Show(node, choice);
    }

    public void Refresh()
    {
        NewConversationCommand.NotifyCanExecuteChanged();
        DeleteConversationCommand.NotifyCanExecuteChanged();
        ClearAllConversationsCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task NewAsync(CancellationToken token)
    {
        WorkItem created;

        try
        {
            created = await _lifecycle.CreateWorkAsync(token);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            _status(WorksText.StatusWorkCreateFailed);

            return;
        }
        catch (InvalidOperationException)
        {
            _status(WorksText.StatusRestoreBusy);

            return;
        }

        await RebuildAsync(token);

        _switch.Adopt(created.Id, created.Title);
    }

    [RelayCommand(CanExecute = nameof(CanRename))]
    private async Task RenameAsync(CancellationToken token)
    {
        await _lifecycle.RenameWorkAsync(SelectedNode, token);
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync(CancellationToken token)
    {
        if (!await _lifecycle.RemoveWorkAsync(SelectedNode, token))
        {
            return;
        }

        SelectedNode = null;

        await RebuildAsync(token);
    }

    [RelayCommand(CanExecute = nameof(CanStartConversation))]
    private async Task NewConversationAsync(CancellationToken token)
    {
        if (await _lifecycle.CreateConversationAsync(string.Empty, string.Empty, token) is not { } created)
        {
            return;
        }

        await RebuildAsync(token);

        Show(
            _tree.Found(created.WorkId, created.Row.Id),
            ConversationTree.Choice(created.WorkId, created.Row));

        await _open(token);
    }

    [RelayCommand(CanExecute = nameof(CanTouchConversation))]
    private async Task RenameConversationAsync(CancellationToken token)
    {
        if (await _lifecycle.RenameConversationAsync(SelectedNode, token) is not { } renamed)
        {
            return;
        }

        if (_current() is { } current
            && current.WorkId == renamed.WorkId
            && current.SessionKey == renamed.SessionKey)
        {
            _setCurrent(current with { Title = renamed.Title });
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemoveConversation))]
    private async Task DeleteConversationAsync(CancellationToken token)
    {
        if (await _lifecycle.RemoveConversationAsync(SelectedNode, token) is not { } removed)
        {
            return;
        }

        bool shown = _current() is { } current
            && current.WorkId == removed.WorkId
            && current.SessionKey == removed.SessionKey;

        SelectedNode = null;

        await RebuildAsync(token);

        if (!shown)
        {
            return;
        }

        Show(null, null);

        await _main(token);
    }

    [RelayCommand(CanExecute = nameof(CanClearConversation))]
    private async Task ClearAllConversationsAsync(CancellationToken token)
    {
        if (await _lifecycle.ClearEveryConversationAsync(token))
        {
            await _open(token);
        }
    }

    [RelayCommand]
    private void CollapseAll()
    {
        Roots = _tree.Collapse();
    }

    [RelayCommand]
    private async Task OpenNodeAsync(ITreeNode? node, CancellationToken token)
    {
        try
        {
            if (await ReachAsync(node, token) is not { } reached)
            {
                return;
            }

            _setCurrent(reached);

            await _open(token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task<ConversationChoice?> ReachAsync(ITreeNode? node, CancellationToken token)
    {
        if (Wanted(node) is not { } wanted)
        {
            return null;
        }

        _aim(wanted.Choice);

        WorkSwitchOutcome outcome = _switch.Request(wanted.WorkId, wanted.Title);

        if (outcome != WorkSwitchOutcome.Current)
        {
            if (outcome != WorkSwitchOutcome.Switched)
            {
                _aim(null);

                Selection.Revert();
            }

            return null;
        }

        _aim(null);

        return wanted.Choice ?? await _tree.MainAsync(wanted.WorkId, string.Empty, string.Empty, token);
    }

    private ConversationWanted? Wanted(ITreeNode? node)
    {
        return node switch
        {
            WorkNode work => new ConversationWanted(work.Id, work.Title, null),
            WorkSessionNode session => new ConversationWanted(
                session.WorkId,
                _tree.Titled(session.WorkId),
                new ConversationChoice(session.WorkId, session.Title, session.SessionKey, null, false)),
            WorkDomainNode domain => new ConversationWanted(
                domain.WorkId,
                _tree.Titled(domain.WorkId),
                new ConversationChoice(domain.WorkId, domain.Title, domain.Key, null, true)),
            _ => null
        };
    }

    private bool HasWork()
    {
        return _scope.ActiveWorkId is not null;
    }

    private bool CanRename()
    {
        return SelectedNode is WorkNode;
    }

    private bool CanDelete()
    {
        return SelectedNode is WorkNode;
    }

    private bool CanTouchConversation()
    {
        return SelectedNode is WorkSessionNode;
    }

    private bool CanStartConversation()
    {
        return HasWork() && !_isRunning();
    }

    private bool CanRemoveConversation()
    {
        return CanTouchConversation() && !_isRunning();
    }

    private bool CanClearConversation()
    {
        return HasWork() && !_isRunning();
    }

    partial void OnSelectedNodeChanging(ITreeNode? oldValue, ITreeNode? newValue)
    {
        Selection.Remember(oldValue);
    }

    partial void OnSelectedNodeChanged(ITreeNode? value)
    {
        if (Selection.IsSwitching || value is null)
        {
            return;
        }

        if (_isRunning() && (ConversationTree.Owner(value) is not { } owner || owner == _scope.ActiveWorkId))
        {
            Selection.Refuse();

            return;
        }

        OpenNodeCommand.Execute(value);
    }
}
