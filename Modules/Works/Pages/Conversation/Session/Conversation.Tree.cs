using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Text;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed class ConversationTree
{
    private readonly WorkScope _scope;

    private readonly WorkLibrary _library;

    private readonly WorkTreeBuilder _builder;

    private readonly WorkSessions _sessions;

    private readonly WorkRemovals _removals;

    private readonly WorkDeletion _deletion;

    private readonly IInput _input;

    private readonly IConfirm _confirm;

    private IReadOnlyList<WorkNode> _works = [];

    public ConversationTree(
        WorkScope scope,
        WorkLibrary library,
        WorkTreeBuilder builder,
        WorkSessions sessions,
        WorkRemovals removals,
        WorkDeletion deletion,
        IInput input,
        IConfirm confirm)
    {
        _scope = scope;
        _library = library;
        _builder = builder;
        _sessions = sessions;
        _removals = removals;
        _deletion = deletion;
        _input = input;
        _confirm = confirm;
    }

    public IReadOnlyList<ITreeNode> Roots => [.. _works];

    public async Task<IReadOnlyList<ITreeNode>> RebuildAsync(CancellationToken token)
    {
        HashSet<string> expanded = [];

        WorkTreeBuilder.CollectExpanded(_works, expanded);

        _works = _builder.Conversations(
            await _library.ListAsync(token),
            _sessions.RowsAsync);

        await WorkTreeBuilder.RestoreAsync(_works, expanded, token);

        return [.. _works];
    }

    public IReadOnlyList<ITreeNode> Collapse()
    {
        foreach (WorkNode work in _works)
        {
            work.IsExpanded = false;
        }

        return [.. _works];
    }

    public void Retitle(string workId, string title)
    {
        WorkTreeBuilder.Retitle(_works, workId, title);
    }

    public WorkNode? FindWork(string workId)
    {
        return _works.FirstOrDefault(node => node.Id == workId);
    }

    public string Titled(string workId)
    {
        return _works.FirstOrDefault(node => node.Id == workId)?.Title ?? workId;
    }

    public WorkSessionNode? Found(string workId, string sessionKey)
    {
        return _works
            .FirstOrDefault(node => node.Id == workId)?
            .Children
            .OfType<WorkSessionNode>()
            .FirstOrDefault(node => node.SessionKey == sessionKey);
    }

    public async Task<ConversationChoice> MainAsync(
        string workId,
        string provider,
        string model,
        CancellationToken token)
    {
        ConversationRow? row = _sessions.Rows(workId)
            .OrderByDescending(candidate => candidate.SpokeAt)
            .FirstOrDefault();

        row ??= await _sessions.CreateAsync(workId, _scope.ActiveTitle, provider, model, token);

        return new ConversationChoice(workId, _scope.ActiveTitle, row.Id, null, false);
    }

    public bool Holds(ConversationChoice choice)
    {
        return choice.IsDomain || _sessions.Rows(choice.WorkId).Any(row => row.Id == choice.SessionKey);
    }

    public async Task<ITreeNode?> LocateAsync(ConversationChoice choice, CancellationToken token)
    {
        if (FindWork(choice.WorkId) is not { } work)
        {
            return null;
        }

        await work.EnsureChildrenAsync(token);

        if (!choice.IsDomain)
        {
            return Found(choice.WorkId, choice.SessionKey) ?? (ITreeNode)work;
        }

        return Domains(work.Children).FirstOrDefault(domain => domain.Key == choice.SessionKey) ?? (ITreeNode)work;
    }

    private static IEnumerable<WorkDomainNode> Domains(IEnumerable<ITreeNode> nodes)
    {
        foreach (ITreeNode node in nodes)
        {
            if (node is WorkDomainNode domain)
            {
                yield return domain;
            }

            foreach (WorkDomainNode nested in Domains(node.Children))
            {
                yield return nested;
            }
        }
    }

    public async Task<WorkItem> CreateWorkAsync(CancellationToken token)
    {
        return await _library.CreateAsync(token);
    }

    public string? AskRenameWork(WorkNode work)
    {
        string? title = _input.Ask(new InputRequest(
            WorksText.MenuRename,
            FormText.Name,
            work.Title,
            FormText.Confirm));

        return string.IsNullOrWhiteSpace(title) ? null : title.Trim();
    }

    public async Task<bool> RenameWorkAsync(string workId, string title, CancellationToken token)
    {
        if (!await _library.RenameAsync(workId, title, token))
        {
            return false;
        }

        _scope.Retitle(workId, title);

        return true;
    }

    public async Task<WorkRemoval> MeasureWorkAsync(string workId, CancellationToken token)
    {
        return await _removals.MeasureWorkAsync(workId, token);
    }

    public bool ConfirmDeleteWork(WorkNode work, WorkRemoval measured)
    {
        return _confirm.Ask(new ConfirmRequest(
            WorksText.MenuDeleteWork,
            WorksText.MessageDeleteWorkConversation(
                work.Title,
                measured.Volumes,
                measured.Chapters,
                measured.Entries,
                measured.Words),
            WorksText.MenuDeleteWork));
    }

    public async Task<bool> RemoveWorkAsync(string workId, CancellationToken token)
    {
        return await _deletion.RemoveAsync(workId, token);
    }

    public async Task<ConversationRow> CreateSessionAsync(
        string workId,
        string provider,
        string model,
        CancellationToken token)
    {
        return await _sessions.CreateAsync(
            workId,
            WorksText.DefaultConversationName(_sessions.Rows(workId).Count + 1),
            provider,
            model,
            token);
    }

    public string? AskRenameSession(WorkSessionNode session)
    {
        string? title = _input.Ask(new InputRequest(
            WorksText.MenuRenameConversation,
            FormText.Name,
            session.Title,
            FormText.Confirm));

        return string.IsNullOrWhiteSpace(title) ? null : title.Trim();
    }

    public async Task<bool> RenameSessionAsync(WorkSessionNode session, string title, CancellationToken token)
    {
        if (!await _sessions.RenameAsync(session.WorkId, session.SessionKey, title, token))
        {
            return false;
        }

        session.Title = title;

        return true;
    }

    public bool ConfirmDeleteSession(WorkSessionNode session)
    {
        return _confirm.Ask(new ConfirmRequest(
            WorksText.MenuDeleteConversation,
            WorksText.MessageDeleteConversation(session.Title),
            WorksText.MenuDeleteConversation));
    }

    public async Task<bool> RemoveSessionAsync(WorkSessionNode session, CancellationToken token)
    {
        return await _sessions.RemoveAsync(session.WorkId, session.SessionKey, token);
    }

    public static string? Owner(ITreeNode? selected)
    {
        return selected switch
        {
            WorkNode work => work.Id,
            WorkSessionNode session => session.WorkId,
            WorkDomainNode domain => domain.WorkId,
            _ => null
        };
    }

    public static ConversationChoice Choice(string workId, ConversationRow row)
    {
        return new ConversationChoice(workId, row.Title, row.Id, null, false);
    }
}
