using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed class ConversationEndpoint
{
    private readonly WorkScope _scope;

    private readonly WorkSessions _sessions;

    private readonly IGenerationRunner _runner;

    private readonly ConversationModels _models;

    private readonly ConversationQuick _quick;

    private readonly ObservableCollection<ChatChoice> _options;

    private readonly IReadOnlyList<ChatChoice> _modes;

    private readonly Func<ChatChoice?> _getModel;

    private readonly Action<ChatChoice?> _setModel;

    private readonly Func<bool> _getAuto;

    private readonly Action<bool> _setAuto;

    private readonly Action<ChatChoice> _setMode;

    private bool _restoring;

    public ConversationEndpoint(
        WorkScope scope,
        WorkSessions sessions,
        IGenerationRunner runner,
        ConversationModels models,
        ConversationQuick quick,
        ObservableCollection<ChatChoice> options,
        IReadOnlyList<ChatChoice> modes,
        Func<ChatChoice?> getModel,
        Action<ChatChoice?> setModel,
        Func<bool> getAuto,
        Action<bool> setAuto,
        Action<ChatChoice> setMode)
    {
        _scope = scope;
        _sessions = sessions;
        _runner = runner;
        _models = models;
        _quick = quick;
        _options = options;
        _modes = modes;
        _getModel = getModel;
        _setModel = setModel;
        _getAuto = getAuto;
        _setAuto = setAuto;
        _setMode = setMode;
    }

    public bool IsRestoring => _restoring;

    public string Provider => ConversationModels.Endpoint(Sending()).Provider;

    public string Identifier => ConversationModels.Endpoint(Sending()).Model;

    public string PinnedProvider => _getAuto() ? string.Empty : ConversationModels.Endpoint(_getModel()).Provider;

    public string PinnedModel => _getAuto() ? string.Empty : ConversationModels.Endpoint(_getModel()).Model;

    public void Silently(Action change)
    {
        _restoring = true;

        try
        {
            change();
        }
        finally
        {
            _restoring = false;
        }
    }

    public void Remember(string modeKey)
    {
        if (_modes.FirstOrDefault(choice => choice.Key == modeKey) is { } stored)
        {
            Silently(() => _setMode(stored));
        }
    }

    public void Refill()
    {
        _quick.Refresh(Provider, Identifier);
    }

    private ChatChoice? Sending()
    {
        return _getAuto() ? _options.FirstOrDefault() : _getModel();
    }

    public async Task RememberModeAsync(ConversationChoice? current, string modeKey, CancellationToken token)
    {
        if (current is not { IsDomain: false } chosen || chosen.WorkId != _scope.ActiveWorkId)
        {
            return;
        }

        await _runner.RememberAsync(
            new GenerationRequest(chosen.WorkId, chosen.SessionKey, new GenerationTurn.Resume())
            {
                ScopeId = chosen.ScopeId,
                ModeKey = modeKey,
                ProviderKey = Provider,
                ModelId = Identifier
            },
            token);
    }

    public async Task<bool> ChooseAsync(ConversationChoice? current, CancellationToken token)
    {
        if (current is not { IsDomain: false } chosen || chosen.WorkId != _scope.ActiveWorkId)
        {
            return false;
        }

        try
        {
            await _sessions.ChooseAsync(chosen.WorkId, chosen.SessionKey, PinnedProvider, PinnedModel, token);

            await _models.PromoteAsync(PinnedProvider, PinnedModel, token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        Refill();

        return true;
    }

    public async Task<string> RefreshAsync(ConversationChoice? current, string status, CancellationToken token)
    {
        if (_quick.IsEditing)
        {
            Refill();

            return status;
        }

        bool replaced = await _models.RefreshAsync(token);

        Refill();

        if (current is not { IsDomain: false } chosen)
        {
            return status;
        }

        if (chosen.WorkId == _scope.ActiveWorkId)
        {
            await _sessions.ChooseAsync(chosen.WorkId, chosen.SessionKey, PinnedProvider, PinnedModel, token);
        }

        return _models.Advisory(replaced, status);
    }

    public void Pinned()
    {
        Silently(() => _setAuto(false));
    }

    public void Automatic()
    {
        Silently(() => _setModel(null));
    }

    public bool Preferred()
    {
        if (_getModel() is null && _options.Count > 0)
        {
            _setModel(_options[0]);

            return false;
        }

        return true;
    }

    public bool Remembering(ChatChoice? mode)
    {
        return !_restoring && mode is not null;
    }

    public bool Pinning(ChatChoice? model)
    {
        if (_restoring || model is null)
        {
            return false;
        }

        Pinned();

        return true;
    }

    public bool Switching(bool auto)
    {
        if (_restoring)
        {
            return false;
        }

        if (!auto)
        {
            return Preferred();
        }

        Automatic();

        return true;
    }
}
