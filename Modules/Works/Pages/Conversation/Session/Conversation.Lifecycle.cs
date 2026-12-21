using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Menus;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record ConversationRenamed(string WorkId, string SessionKey, string Title);

public sealed record ConversationCreated(string WorkId, ConversationRow Row);

public static class ConversationMenu
{
    public static IReadOnlyList<MenuEntry> Compose(ConversationCatalog catalog, ICommand reload)
    {
        return MenuEntries.Compose(
            [
                new MenuEntry(WorksText.MenuConversationGroup, string.Empty, null, null)
                {
                    Children =
                    [
                        new MenuEntry(WorksText.MenuNewConversation, catalog.NewConversationCommand),
                        new MenuEntry(WorksText.MenuRenameConversation, catalog.RenameConversationCommand),
                        new MenuEntry(WorksText.MenuDeleteConversation, catalog.DeleteConversationCommand),
                        new MenuEntry(WorksText.MenuClearAll, catalog.ClearAllConversationsCommand)
                    ]
                },
                new MenuEntry(WorksText.MenuWorkGroup, string.Empty, null, null)
                {
                    Children =
                    [
                        new MenuEntry(WorksText.MenuNewWork, catalog.NewCommand),
                        new MenuEntry(WorksText.MenuDeleteWork, catalog.DeleteCommand)
                    ]
                }
            ],
            MenuEntries.Standard(catalog.CollapseAllCommand, reload));
    }
}

public sealed class ConversationLifecycle
{
    private readonly ConversationTree _tree;

    private readonly WorkScope _scope;

    private readonly WorkSessions _sessions;

    private readonly IGenerationRunner _runner;

    private readonly WorkSwitch _switch;

    private readonly IConfirm _confirm;

    private long _scopeVersion;

    public ConversationLifecycle(
        ConversationTree tree,
        WorkScope scope,
        WorkSessions sessions,
        IGenerationRunner runner,
        WorkSwitch workSwitch,
        IConfirm confirm)
    {
        _tree = tree;
        _scope = scope;
        _sessions = sessions;
        _runner = runner;
        _switch = workSwitch;
        _confirm = confirm;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public async Task<WorkItem> CreateWorkAsync(CancellationToken token)
    {
        return await _tree.CreateWorkAsync(token);
    }

    public async Task RenameWorkAsync(ITreeNode? selected, CancellationToken token)
    {
        if (selected is not WorkNode work || _tree.AskRenameWork(work) is not { } trimmed)
        {
            return;
        }

        await _tree.RenameWorkAsync(work.Id, trimmed, token);
    }

    public async Task<bool> RemoveWorkAsync(ITreeNode? selected, CancellationToken token)
    {
        if (selected is not WorkNode work || !_switch.Releasable(work.Id, work.Title))
        {
            return false;
        }

        WorkRemoval measured = await _tree.MeasureWorkAsync(work.Id, token);

        return _tree.ConfirmDeleteWork(work, measured)
            && _switch.Releasable(work.Id, work.Title)
            && await _tree.RemoveWorkAsync(work.Id, token);
    }

    public async Task<ConversationCreated?> CreateConversationAsync(
        string provider,
        string model,
        CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            return null;
        }

        return new ConversationCreated(
            workId,
            await _tree.CreateSessionAsync(workId, provider, model, token));
    }

    public async Task<ConversationRenamed?> RenameConversationAsync(
        ITreeNode? selected,
        CancellationToken token)
    {
        if (selected is not WorkSessionNode session || _tree.AskRenameSession(session) is not { } trimmed)
        {
            return null;
        }

        return await _tree.RenameSessionAsync(session, trimmed, token)
            ? new ConversationRenamed(session.WorkId, session.SessionKey, trimmed)
            : null;
    }

    public async Task<WorkSessionNode?> RemoveConversationAsync(ITreeNode? selected, CancellationToken token)
    {
        if (selected is not WorkSessionNode session || !_tree.ConfirmDeleteSession(session))
        {
            return null;
        }

        if (!await _tree.RemoveSessionAsync(session, token))
        {
            return null;
        }

        _runner.Release(session.WorkId, session.SessionKey);

        return session;
    }

    public async Task<bool> ClearEveryConversationAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            return false;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        string title = _scope.ActiveTitle;

        if (!_switch.Releasable(workId, title))
        {
            return false;
        }

        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return false;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            WorksText.MenuClearAll,
            WorksText.MessageClearAll(title),
            WorksText.MenuClearAll))
            || !Current(workId, version))
        {
            return false;
        }

        await _runner.ClearAsync(workId, token);

        await _sessions.DeleteTranscriptsAsync(workId, token);

        await _sessions.ClearEveryTurnAsync(workId, token);

        return Current(workId, version);
    }

    private bool Current(string workId, long version)
    {
        return version == Interlocked.Read(ref _scopeVersion)
            && _scope.ActiveWorkId == workId;
    }
}
