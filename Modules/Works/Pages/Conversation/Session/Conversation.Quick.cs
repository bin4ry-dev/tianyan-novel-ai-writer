using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Menus;

namespace TY.Modules.Works;

public sealed partial class ConversationQuick : ObservableObject
{
    public static ModelOption Unset { get; } = new(string.Empty, string.Empty, ChatText.Unset);

    public static ModelOption Follow { get; } = new(string.Empty, string.Empty, ChatText.FollowChat);

    private readonly IModelChoices _models;

    private readonly ILogger _logger;

    private readonly Lock _gate = new();

    private bool _filling;

    private readonly HashSet<string> _collapsed = new(StringComparer.Ordinal);

    private string _selectedProvider = string.Empty;

    private string _selectedModel = string.Empty;

    private IReadOnlyList<ModelOption> _candidateSnapshot = [];

    private IReadOnlyList<string> _effortSnapshot = [];

    private bool _effortsIncludeOff;

    private IReadOnlyList<int> _tierSnapshot = [];

    public ConversationQuick(IModelChoices models, ILogger logger)
    {
        _models = models;
        _logger = logger;

        Thinkings =
        [
            new Choice<bool?>(ChatText.Default, null),
            new Choice<bool?>(ChatText.SwitchOn, true),
            new Choice<bool?>(ChatText.SwitchOff, false)
        ];

        Fasts =
        [
            new Choice<bool?>(ChatText.Default, null),
            new Choice<bool?>(ChatText.SwitchOn, true),
            new Choice<bool?>(ChatText.SwitchOff, false)
        ];

        _thinking = Thinkings[0];
        _fast = Fasts[0];
        _effort = new Choice<string>(ChatText.Default, string.Empty);
        _tier = new Choice<int?>(ChatText.Default, null);

        Efforts.Add(_effort);
        Tiers.Add(_tier);
    }

    public ObservableCollection<ModelOption> Candidates { get; } = [];

    public ObservableCollection<ModelOption> FollowCandidates { get; } = [];

    public IReadOnlyList<Choice<bool?>> Thinkings { get; }

    public IReadOnlyList<Choice<bool?>> Fasts { get; }

    public ObservableCollection<Choice<string>> Efforts { get; } = [];

    public ObservableCollection<Choice<int?>> Tiers { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditThinking))]
    private bool _supportsThinking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditThinking))]
    private bool _togglesThinking;

    [ObservableProperty]
    private bool _canEditEffort;

    [ObservableProperty]
    private bool _canEditTier;

    [ObservableProperty]
    private bool _canEditFast;

    [ObservableProperty]
    private string _tuned = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Editing))]
    [NotifyPropertyChangedFor(nameof(RoleTag))]
    [NotifyPropertyChangedFor(nameof(TuningStatus))]
    private string _role = string.Empty;

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private bool _isEditing;

    public bool CanEditThinking => SupportsThinking && TogglesThinking;

    [ObservableProperty]
    private ModelOption? _primary;

    [ObservableProperty]
    private ModelOption? _fallback;

    [ObservableProperty]
    private ModelOption? _structuredPrimary;

    [ObservableProperty]
    private ModelOption? _structuredFallback;

    [ObservableProperty]
    private ModelOption? _polishPrimary;

    [ObservableProperty]
    private ModelOption? _polishFallback;

    public string TuningStatus => Role.Length == 0 ? string.Empty : ChatText.NoticeTuningRole(Role);

    [ObservableProperty]
    private Choice<bool?> _thinking;

    [ObservableProperty]
    private Choice<string> _effort;

    [ObservableProperty]
    private Choice<int?> _tier;

    [ObservableProperty]
    private Choice<bool?> _fast;

    private IReadOnlyList<MenuEntry>? _built;

    public IReadOnlyList<MenuEntry> Menu => _built ??= ConversationTuneMenu.Build(this);

    private ModelOption? _anchor;

    private QuickSlot _slot;

    public string Editing => Bracketed(_anchor?.Title ?? ChatText.Unset);

    public string RoleTag => Role.Length == 0 ? string.Empty : "（" + Role + "）";

    private string Bracketed(string head)
    {
        return Role.Length == 0 ? head : head + "（" + Role + "）";
    }

    private enum QuickSlot
    {
        None,
        ChatPrimary,
        ChatFallback,
        StructuredPrimary,
        StructuredFallback,
        PolishPrimary,
        PolishFallback
    }

    private void Restack(bool refreshEditing = false)
    {
        _built = null;

        OnPropertyChanged(nameof(Menu));

        if (refreshEditing)
        {
            OnPropertyChanged(nameof(Editing));
        }
    }

    public bool IsGroupExpanded(string title)
    {
        return !_collapsed.Contains(title);
    }

    [RelayCommand]
    private void ToggleGroup(string? title)
    {
        if (string.IsNullOrEmpty(title))
        {
            return;
        }

        if (!_collapsed.Add(title))
        {
            _collapsed.Remove(title);
        }

        Restack();
    }

    public void BeginTuning(string providerKey, string modelId)
    {
        bool same = _anchor is not null
            && _anchor.ProviderKey == providerKey
            && _anchor.ModelId == modelId;

        if (same && IsEditing)
        {
            EndTuning();

            return;
        }

        if (!Fill(providerKey, modelId))
        {
            EndTuning();

            return;
        }

        IsOpen = false;
        IsEditing = true;
    }

    public void EndTuning()
    {
        IsEditing = false;
    }

    public void Focus(string slot)
    {
        QuickSlot wanted = slot switch
        {
            "ChatPrimary" => QuickSlot.ChatPrimary,
            "ChatFallback" => QuickSlot.ChatFallback,
            "StructuredPrimary" => QuickSlot.StructuredPrimary,
            "StructuredFallback" => QuickSlot.StructuredFallback,
            "PolishPrimary" => QuickSlot.PolishPrimary,
            "PolishFallback" => QuickSlot.PolishFallback,
            _ => QuickSlot.None
        };

        if (wanted == QuickSlot.None)
        {
            return;
        }

        Reanchor(Held(wanted), wanted);
    }

    private ModelOption? Held(QuickSlot slot)
    {
        return slot switch
        {
            QuickSlot.ChatPrimary => Primary,
            QuickSlot.ChatFallback => Fallback,
            QuickSlot.StructuredPrimary => StructuredPrimary,
            QuickSlot.StructuredFallback => StructuredFallback,
            QuickSlot.PolishPrimary => PolishPrimary,
            QuickSlot.PolishFallback => PolishFallback,
            _ => null
        };
    }

    public void Refresh(string providerKey, string modelId)
    {
        _selectedProvider = providerKey;
        _selectedModel = modelId;

        if ((IsEditing || IsOpen) && _anchor is { } anchor)
        {
            if (!Fill(anchor.ProviderKey, anchor.ModelId))
            {
                EndTuning();
                Fill(providerKey, modelId);
            }

            return;
        }

        Fill(providerKey, modelId);
    }

    public bool Fill(string providerKey, string modelId)
    {
        ModelQuickView view = _models.Quick(ModelRole.Chat, providerKey, modelId);
        ModelQuickView structured = _models.Quick(ModelRole.Structured, providerKey, modelId);
        ModelQuickView polish = _models.Quick(ModelRole.Polish, providerKey, modelId);

        bool anchored;

        lock (_gate)
        {
            _filling = true;

            try
            {
                SyncCandidates(view.Candidates);

                Primary = Match(view.Primary);
                Fallback = Match(view.Fallback);
                StructuredPrimary = MatchFollow(structured.Primary);
                StructuredFallback = MatchFollow(structured.Fallback);
                PolishPrimary = MatchFollow(polish.Primary);
                PolishFallback = MatchFollow(polish.Fallback);

                _anchor = Anchored(providerKey, modelId, view);
                _slot = SlotFor(_anchor);

                Adopt(view);
            }
            finally
            {
                _filling = false;
            }

            anchored = _anchor is not null
                && _anchor.ProviderKey == providerKey
                && _anchor.ModelId == modelId;
        }

        Restack(true);

        return anchored;
    }

    private void Reanchor(ModelOption? option, QuickSlot slot)
    {
        if (ConversationChoices.Real(option) is not { } real)
        {
            return;
        }

        ModelQuickView view = _models.Quick(ModelRole.Chat, real.ProviderKey, real.ModelId);

        lock (_gate)
        {
            _filling = true;

            try
            {
                _anchor = real;
                _slot = slot;

                Adopt(view);
            }
            finally
            {
                _filling = false;
            }
        }

        Restack(true);
    }

    private void Adopt(ModelQuickView view)
    {
        Role = Label(_slot);

        SupportsThinking = view.SupportsThinking;
        TogglesThinking = view.CanEditThinking;
        CanEditEffort = view.Efforts.Count > 0;
        CanEditFast = view.SupportsFast;

        SyncEfforts(view.Efforts, view.CanTurnOffThinking && !view.CanEditThinking);
        SyncTiers(view.Tiers);

        CanEditTier = Tiers.Count > 2;

        Thinking = ConversationChoices.Pick(Thinkings, view.Thinking);
        Effort = ConversationChoices.Pick(Efforts, view.Effort);
        Tier = ConversationChoices.Pick(Tiers, view.ContextTier);
        Fast = ConversationChoices.Pick(Fasts, view.Fast);
        Tuned = Describe(view);
    }

    private void SyncCandidates(IReadOnlyList<ModelOption> candidates)
    {
        if (ConversationChoices.SameCandidates(_candidateSnapshot, candidates))
        {
            return;
        }

        Candidates.Clear();
        Candidates.Add(Unset);

        FollowCandidates.Clear();
        FollowCandidates.Add(Follow);

        foreach (ModelOption option in candidates)
        {
            Candidates.Add(option);
            FollowCandidates.Add(option);
        }

        _candidateSnapshot = [.. candidates];
    }

    private void SyncEfforts(IReadOnlyList<string> efforts, bool includesOff)
    {
        if (_effortsIncludeOff == includesOff && ConversationChoices.SameStrings(_effortSnapshot, efforts))
        {
            return;
        }

        Efforts.Clear();
        Efforts.Add(new Choice<string>(ChatText.Default, string.Empty));

        if (includesOff)
        {
            Efforts.Add(new Choice<string>(ChatText.SwitchOff, GenerationEfforts.Off));
        }

        foreach (string effort in efforts)
        {
            Efforts.Add(new Choice<string>(effort, effort));
        }

        _effortSnapshot = [.. efforts];
        _effortsIncludeOff = includesOff;
    }

    private void SyncTiers(IReadOnlyList<int> tiers)
    {
        if (ConversationChoices.SameTiers(_tierSnapshot, tiers))
        {
            return;
        }

        Tiers.Clear();
        Tiers.Add(new Choice<int?>(ChatText.Default, null));

        foreach (int tier in tiers)
        {
            Tiers.Add(new Choice<int?>(ConversationChoices.Sized(tier), tier));
        }

        _tierSnapshot = [.. tiers];
    }

    private ModelOption? Anchored(string providerKey, string modelId, ModelQuickView view)
    {
        foreach (ModelOption option in view.Candidates)
        {
            if (option.ProviderKey == providerKey && option.ModelId == modelId)
            {
                return option;
            }
        }

        return ConversationChoices.Real(Primary) ?? ConversationChoices.Real(Fallback);
    }

    private QuickSlot SlotFor(ModelOption? anchor)
    {
        if (anchor is null)
        {
            return QuickSlot.None;
        }

        if (ConversationChoices.Same(Primary, anchor))
        {
            return QuickSlot.ChatPrimary;
        }

        if (ConversationChoices.Same(Fallback, anchor))
        {
            return QuickSlot.ChatFallback;
        }

        if (ConversationChoices.Same(StructuredPrimary, anchor))
        {
            return QuickSlot.StructuredPrimary;
        }

        if (ConversationChoices.Same(StructuredFallback, anchor))
        {
            return QuickSlot.StructuredFallback;
        }

        if (ConversationChoices.Same(PolishPrimary, anchor))
        {
            return QuickSlot.PolishPrimary;
        }

        return ConversationChoices.Same(PolishFallback, anchor) ? QuickSlot.PolishFallback : QuickSlot.None;
    }

    private static string Label(QuickSlot slot)
    {
        return slot switch
        {
            QuickSlot.ChatPrimary => Slotted(ChatText.PurposeChat, ChatText.Primary),
            QuickSlot.ChatFallback => Slotted(ChatText.PurposeChat, ChatText.Fallback),
            QuickSlot.StructuredPrimary => Slotted(ChatText.PurposeStructured, ChatText.Primary),
            QuickSlot.StructuredFallback => Slotted(ChatText.PurposeStructured, ChatText.Fallback),
            QuickSlot.PolishPrimary => Slotted(ChatText.PurposePolish, ChatText.Primary),
            QuickSlot.PolishFallback => Slotted(ChatText.PurposePolish, ChatText.Fallback),
            _ => string.Empty
        };
    }

    private static string Slotted(string purpose, string slot)
    {
        return purpose + " · [" + slot + "]";
    }

    private string Describe(ModelQuickView view)
    {
        if (_anchor is null)
        {
            return ChatText.Unset;
        }

        if (!view.SupportsThinking)
        {
            return view.ThinksSilently
                ? ChatText.SummaryModelThinksAlways(_anchor.Title)
                : ChatText.SummaryModelNoThinking(_anchor.Title);
        }

        return ChatText.SummaryModelTuned(_anchor.Title);
    }

    private ModelOption Match(ModelOption? assigned)
    {
        if (assigned is null)
        {
            return Unset;
        }

        foreach (ModelOption option in Candidates)
        {
            if (option.ProviderKey == assigned.ProviderKey && option.ModelId == assigned.ModelId)
            {
                return option;
            }
        }

        return Unset;
    }

    private ModelOption MatchFollow(ModelOption? assigned)
    {
        return assigned is null ? Follow : Match(assigned);
    }

    public ModelTuneEdit Edited => new()
    {
        Thinking = Thinking.Value,
        Effort = Effort.Value,
        ContextTier = Tier.Value,
        Fast = Fast.Value
    };

    [RelayCommand]
    private void PickThinking(Choice<bool?>? choice)
    {
        if (choice is not null)
        {
            Thinking = choice;
        }
    }

    [RelayCommand]
    private void PickEffort(Choice<string>? choice)
    {
        if (choice is not null)
        {
            Effort = choice;
        }
    }

    [RelayCommand]
    private void PickTier(Choice<int?>? choice)
    {
        if (choice is not null)
        {
            Tier = choice;
        }
    }

    [RelayCommand]
    private void PickFast(bool? wanted)
    {
        Fast = ConversationChoices.Pick(Fasts, wanted);
    }

    [RelayCommand]
    private async Task AssignAsync(CancellationToken token)
    {
        try
        {
            await _models.AssignAsync(ModelRole.Chat, ConversationChoices.Real(Primary), ConversationChoices.Real(Fallback), token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "快捷面板改「对话」这一档的分配没能落盘");
        }
    }

    [RelayCommand]
    private async Task StructuredAssignAsync(CancellationToken token)
    {
        try
        {
            await _models.AssignAsync(ModelRole.Structured, ConversationChoices.Real(StructuredPrimary), ConversationChoices.Real(StructuredFallback), token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "快捷面板改「结构化」这一档的分配没能落盘");
        }
    }

    [RelayCommand]
    private async Task PolishAssignAsync(CancellationToken token)
    {
        try
        {
            await _models.AssignAsync(ModelRole.Polish, ConversationChoices.Real(PolishPrimary), ConversationChoices.Real(PolishFallback), token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "快捷面板改「润色」这一档的分配没能落盘");
        }
    }

    [RelayCommand]
    private async Task TuneAsync(CancellationToken token)
    {
        if (_anchor is null)
        {
            return;
        }

        try
        {
            await _models.TuneAsync(_anchor, Edited, token);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            _logger.LogError(failure, "快捷面板改这个模型的参数没能落盘：{Model}", _anchor.ModelId);
        }
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            EndTuning();
            Fill(_selectedProvider, _selectedModel);
        }
    }

    partial void OnPrimaryChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.ChatPrimary);
        }

        Push(AssignCommand);
    }

    partial void OnFallbackChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.ChatFallback);
        }

        Push(AssignCommand);
    }

    partial void OnStructuredPrimaryChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.StructuredPrimary);
        }

        Push(StructuredAssignCommand);
    }

    partial void OnStructuredFallbackChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.StructuredFallback);
        }

        Push(StructuredAssignCommand);
    }

    partial void OnPolishPrimaryChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.PolishPrimary);
        }

        Push(PolishAssignCommand);
    }

    partial void OnPolishFallbackChanged(ModelOption? value)
    {
        if (!_filling)
        {
            Reanchor(value, QuickSlot.PolishFallback);
        }

        Push(PolishAssignCommand);
    }

    partial void OnThinkingChanged(Choice<bool?> value)
    {
        Restack();
        Push(TuneCommand);
    }

    partial void OnEffortChanged(Choice<string> value)
    {
        Restack();
        Push(TuneCommand);
    }

    partial void OnTierChanged(Choice<int?> value)
    {
        Restack();
        Push(TuneCommand);
    }

    partial void OnFastChanged(Choice<bool?> value)
    {
        Restack();
        Push(TuneCommand);
    }

    private void Push(IAsyncRelayCommand command)
    {
        if (_filling)
        {
            return;
        }

        command.Execute(null);
    }
}
