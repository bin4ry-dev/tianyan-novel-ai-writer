using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;

namespace TY.Modules.Works;

public sealed class ConversationModels
{
    private readonly IModelChoices _models;

    private readonly WorkSessions _sessions;

    private readonly ILogger _logger;

    private readonly ObservableCollection<ChatChoice> _options;

    private readonly Func<ChatChoice?> _getSelected;

    private readonly Action<ChatChoice?> _setSelected;

    private readonly Func<bool> _getAuto;

    private readonly Action<bool> _setAuto;

    private readonly Action _afterRefresh;

    private readonly SemaphoreSlim _gate = new(1, 1);

    public ConversationModels(
        IModelChoices models,
        WorkSessions sessions,
        ILogger logger,
        ObservableCollection<ChatChoice> options,
        Func<ChatChoice?> getSelected,
        Action<ChatChoice?> setSelected,
        Func<bool> getAuto,
        Action<bool> setAuto,
        Action afterRefresh)
    {
        _models = models;
        _sessions = sessions;
        _logger = logger;
        _options = options;
        _getSelected = getSelected;
        _setSelected = setSelected;
        _getAuto = getAuto;
        _setAuto = setAuto;
        _afterRefresh = afterRefresh;
    }

    public async Task<bool> RefreshAsync(CancellationToken token)
    {
        await _gate.WaitAsync(token);

        try
        {
            (IReadOnlyList<ModelOption> offered, ModelOption? primary) = await Task.Run(
                () => (_models.ForChat(), _models.Quick(ModelRole.Chat, string.Empty, string.Empty).Primary),
                token);

            string? selectedKey = _getSelected()?.Key;

            _options.Clear();

            foreach (ModelOption option in offered)
            {
                _options.Add(new ChatChoice(option.Title, Keyed(option.ProviderKey, option.ModelId)));
            }

            bool replaced = false;

            if (_getAuto())
            {
                _setSelected(null);
            }
            else
            {
                ChatChoice? kept = selectedKey is null
                    ? null
                    : _options.FirstOrDefault(choice => choice.Key == selectedKey);

                if (kept is null)
                {
                    replaced = selectedKey is not null;

                    if (replaced)
                    {
                        _logger.LogWarning("上次选的模型不在可用清单里，改回 AUTO：{Model}", selectedKey);
                    }

                    _setAuto(true);
                    _setSelected(null);
                }
                else
                {
                    _setSelected(Found(primary) ?? kept);
                }
            }

            _afterRefresh();

            return replaced;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PromoteAsync(string providerKey, string modelId, CancellationToken token)
    {
        if (providerKey.Length == 0 || modelId.Length == 0)
        {
            return;
        }

        ModelQuickView view = _models.Quick(ModelRole.Chat, providerKey, modelId);

        ModelOption? chosen = view.Candidates.FirstOrDefault(option =>
            option.ProviderKey == providerKey && option.ModelId == modelId);

        if (chosen is null || Same(view.Primary, chosen))
        {
            return;
        }

        ModelOption? fallback = Same(view.Fallback, chosen) ? view.Primary : view.Fallback;

        try
        {
            await _models.AssignAsync(ModelRole.Chat, chosen, fallback, token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "下拉选中的模型没能写回「对话」这一档的首选：{Model}", modelId);
        }
    }

    public async Task RestoreAsync(string workId, ConversationChoice conversation, CancellationToken token)
    {
        if (conversation.IsDomain)
        {
            return;
        }

        ConversationRow? row = _sessions.Rows(workId)
            .FirstOrDefault(candidate => candidate.Id == conversation.SessionKey);

        if (row is null || row.ProviderKey.Length == 0)
        {
            _setAuto(true);
            _setSelected(null);

            return;
        }

        if (_options.FirstOrDefault(choice => choice.Key == Keyed(row.ProviderKey, row.ModelId)) is not { } stored)
        {
            _setAuto(true);
            _setSelected(null);

            return;
        }

        _setAuto(false);
        _setSelected(stored);

        await PromoteAsync(row.ProviderKey, row.ModelId, token);
    }

    private ChatChoice? Found(ModelOption? option)
    {
        if (option is null)
        {
            return null;
        }

        string key = Keyed(option.ProviderKey, option.ModelId);

        return _options.FirstOrDefault(choice => choice.Key == key);
    }

    private static string Keyed(string providerKey, string modelId)
    {
        return providerKey + "|" + modelId;
    }

    public string Advisory(bool replaced, string current)
    {
        if (_options.Count == 0)
        {
            return WorksText.NoticeNoChatModel;
        }

        if (replaced)
        {
            return WorksText.NoticeModelGone;
        }

        return current == WorksText.NoticeNoChatModel ? string.Empty : current;
    }

    public string Situation(bool ready, bool isDomain)
    {
        if (isDomain)
        {
            return ready ? WorksText.NoticeDomainReadOnly : WorksText.NoticeNoDomainModel;
        }

        return ready && _options.Count > 0 ? string.Empty : WorksText.NoticeNoChatModel;
    }

    private static bool Same(ModelOption? left, ModelOption? right)
    {
        return left is not null
            && right is not null
            && left.ProviderKey == right.ProviderKey
            && left.ModelId == right.ModelId;
    }

    public static (string Provider, string Model) Endpoint(ChatChoice? choice)
    {
        if (choice is null)
        {
            return (string.Empty, string.Empty);
        }

        string[] parts = choice.Key.Split('|');

        return parts.Length == 2 ? (parts[0], parts[1]) : (string.Empty, string.Empty);
    }
}
