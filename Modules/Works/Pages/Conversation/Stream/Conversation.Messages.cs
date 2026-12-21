using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Dialogs;

namespace TY.Modules.Works;

public sealed class ConversationMessages
{
    private readonly WorkScope _scope;

    private readonly WorkSessions _sessions;

    private readonly IGenerationRunner _runner;

    private readonly IConfirm _confirm;

    private readonly ConversationTranscript _transcript;

    private readonly ConversationComposer _composer;

    private readonly ConversationTurns _turns;

    private readonly ConversationEndpoint _endpoint;

    private readonly Func<ConversationChoice?> _getCurrent;

    private readonly Func<string> _getModeKey;

    private readonly Func<bool> _getRunning;

    private readonly Func<string> _getDraft;

    private readonly Action<string> _setDraft;

    private readonly Action _planMode;

    public ConversationMessages(
        WorkScope scope,
        WorkSessions sessions,
        IGenerationRunner runner,
        IConfirm confirm,
        ConversationTranscript transcript,
        ConversationComposer composer,
        ConversationTurns turns,
        ConversationEndpoint endpoint,
        Func<ConversationChoice?> getCurrent,
        Func<string> getModeKey,
        Func<bool> getRunning,
        Func<string> getDraft,
        Action<string> setDraft,
        Action planMode)
    {
        _scope = scope;
        _sessions = sessions;
        _runner = runner;
        _confirm = confirm;
        _transcript = transcript;
        _composer = composer;
        _turns = turns;
        _endpoint = endpoint;
        _getCurrent = getCurrent;
        _getModeKey = getModeKey;
        _getRunning = getRunning;
        _getDraft = getDraft;
        _setDraft = setDraft;
        _planMode = planMode;
    }

    public void Offer(ConversationCards cards)
    {
        cards.OnPolish((workId, chapterId, token) => workId == _scope.ActiveWorkId
            ? RunDomainAsync(WorkDomains.PolishKey, chapterId, token)
            : Task.CompletedTask);
        cards.OnPolishAll(PolishEveryAsync);
    }

    private Task PolishEveryAsync(IReadOnlyList<string> chapterIds, CancellationToken token)
    {
        if (_getRunning() || chapterIds.Count == 0)
        {
            return Task.CompletedTask;
        }

        if (!_confirm.Ask(new ConfirmRequest(
                WorksText.ActionPolishEveryChapter,
                WorksText.MessagePolishEveryChapter(chapterIds.Count),
                WorksText.MenuPolishEveryChapter)))
        {
            return Task.CompletedTask;
        }

        _planMode();

        return RunDomainAsync(WorkDomains.PolishKey, chapterIds, token);
    }

    public bool ConfirmScope(GenerationApprovalScope scope)
    {
        (string title, string message) = scope switch
        {
            GenerationApprovalScope.Current => (ChatText.ApproveCurrent, ChatText.NoticeApproveCurrent),
            GenerationApprovalScope.Global => (ChatText.ApproveGlobal, ChatText.NoticeApproveGlobal),
            GenerationApprovalScope.Permanent => (ChatText.ApprovePermanent, ChatText.NoticeApprovePermanent),
            _ => (string.Empty, string.Empty)
        };

        if (message.Length == 0)
        {
            return true;
        }

        return _confirm.Ask(new ConfirmRequest(title, message, ChatText.Approve) { CancelText = ChatText.Reject });
    }

    public async Task AnswerAsync(
        ChatBubble bubble,
        bool approved,
        GenerationApprovalScope scope,
        CancellationToken token)
    {
        _transcript.Answered(bubble.CallId, approved);

        await TurnAsync(new GenerationTurn.Approval(bubble.CallId, approved, string.Empty, scope), token);
    }

    public Task TurnAsync(
        GenerationTurn turn,
        CancellationToken token,
        IReadOnlyList<GenerationReference>? references = null)
    {
        if (_getRunning() || Owned() is not { } current)
        {
            return Task.CompletedTask;
        }

        ConversationDirect? direct = turn is GenerationTurn.Resume ? _transcript.Direct : null;

        GenerationRequest request = new(current.WorkId, current.SessionKey, turn)
        {
            ScopeId = current.ScopeId,
            ModeKey = direct is null ? _getModeKey() : GenerationModes.Plan,
            TargetKey = direct?.TargetKey ?? (current.IsDomain ? current.SessionKey : string.Empty),
            EntryIds = direct?.EntryIds ?? [],
            References = references ?? [],
            ProviderKey = _endpoint.Provider,
            ModelId = _endpoint.Identifier,
            OperationId = GenerationOperation.Create()
        };

        return HeldAsync(request, current, true, token);
    }

    private ConversationChoice? Owned()
    {
        return _getCurrent() is { } current && current.WorkId == _scope.ActiveWorkId ? current : null;
    }

    private async Task HeldAsync(
        GenerationRequest request,
        ConversationChoice current,
        bool listed,
        CancellationToken token)
    {
        using IDisposable? hold = _scope.TryHold(request.WorkId);

        if (hold is null)
        {
            return;
        }

        await _turns.RunAsync(request, current, token, listed);
    }

    public Task RunDomainAsync(string domainKey, string entryId, CancellationToken token)
    {
        return RunDomainAsync(domainKey, [entryId], token);
    }

    public Task RunDomainAsync(string domainKey, IReadOnlyList<string> entryIds, CancellationToken token)
    {
        if (_getRunning()
            || domainKey.Length == 0
            || entryIds.Count == 0
            || entryIds.Any(entryId => entryId.Length == 0)
            || Owned() is not { } current)
        {
            return Task.CompletedTask;
        }

        GenerationRequest request = new(current.WorkId, current.SessionKey, new GenerationTurn.Message(string.Empty))
        {
            ScopeId = current.ScopeId,
            ModeKey = GenerationModes.Plan,
            TargetKey = domainKey,
            EntryIds = entryIds,
            ProviderKey = _endpoint.Provider,
            ModelId = _endpoint.Identifier,
            OperationId = GenerationOperation.Create()
        };

        return HeldAsync(request, current, _getModeKey() == GenerationModes.Plan, token);
    }

    public async Task GenerateScaleAsync(CancellationToken token)
    {
        if (_getRunning() || Owned() is null)
        {
            return;
        }

        string id = Guid.NewGuid().ToString("N");
        string text = WorksPlanText.RequestScaleGeneration;
        _transcript.AddUser(text, [], [], id);
        await TurnAsync(new GenerationTurn.Message(text) { Id = id }, token);
    }

    public async Task SendAsync(CancellationToken token)
    {
        ConversationPayload payload = _composer.Take(_getDraft());

        _setDraft(string.Empty);

        string messageId = Guid.NewGuid().ToString("N");

        _transcript.AddUser(
            ConversationOutbound.Spoken(payload.Spoken, payload.References, payload.Attachments),
            payload.References,
            payload.Attachments,
            messageId);

        await TurnAsync(
            new GenerationTurn.Message(payload.Spoken)
            {
                Attachments = payload.Attachments,
                Id = messageId
            },
            token,
            references: payload.References);
    }

    public async Task ResumeAsync(ChatBubble? bubble, CancellationToken token)
    {
        if (bubble is null || bubble.Kind != ChatBubbleKind.Progress)
        {
            return;
        }

        _transcript.Resuming();

        await TurnAsync(new GenerationTurn.Resume { Plan = bubble.HasTodos }, token);
    }

    public async Task<bool> ForgetAsync(ChatBubble? bubble, CancellationToken token)
    {
        if (bubble is not { CanDelete: true })
        {
            return false;
        }

        if (Owned() is not { IsDomain: false } current)
        {
            return false;
        }

        string workId = current.WorkId;

        if (bubble.Id.Length == 0)
        {
            if (_transcript.ForgetLocal(bubble))
            {
                await _sessions.SaveTranscriptAsync(
                    workId,
                    current.SessionKey,
                    _transcript.Capture(),
                    current.ScopeId,
                    token);
            }

            return false;
        }

        bool forgotten = await _sessions.ForgetTranscriptAsync(
            workId,
            current.SessionKey,
            bubble.Id,
            bubble.IsUser,
            token);

        bool removed = await _runner.RemoveAsync(
            workId,
            current.SessionKey,
            current.ScopeId,
            bubble.Id,
            bubble.IsUser,
            token);

        return forgotten || removed;
    }
}
