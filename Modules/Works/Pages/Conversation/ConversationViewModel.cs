using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Tokens;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Menus;
using TY.Framework.UI.Shell;
using TY.Framework.UI.Text;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed record ConversationChoice(string WorkId, string Title, string SessionKey, string? ScopeId, bool IsDomain);

public sealed partial class ConversationViewModel : ObservableObject, IComposerHost, IDisposable
{
    private readonly WorkScope _scope;

    private readonly WorkPlanning _planning;

    private readonly WorkSessions _sessions;

    private readonly IGenerationRunner _runner;

    private readonly IModelChoices _models;

    private readonly IConfirm _confirm;

    private readonly SynchronizationContext? _context;

    private readonly IReadOnlyList<IDisposable> _tickets;

    private readonly ConversationTranscript _transcript;

    private readonly ConversationTurns _turns;

    private readonly ConversationTree _tree;

    private readonly ConversationModels _modelList;

    private readonly ConversationComposer _composer;

    private readonly ConversationActions _actions;

    private readonly ConversationLifecycle _lifecycle;

    private readonly ConversationRebuild _rebuild;

    private readonly ConversationEndpoint _endpoint;

    private readonly ConversationMessages _messages;

    private readonly ConversationSwitch _switch;

    private bool _disposed;

    private bool _replaced;

    private string? _shown;

    private ConversationChoice? _aimed;

    public ConversationViewModel(
        WorkScope scope,
        WorkSessions sessions,
        WorkLibrary library,
        WorkTreeBuilder builder,
        WorkRemovals removals,
        WorkDeletion deletion,
        IGenerationRunner runner,
        IModelChoices models,
        ConversationCards cards,
        ConversationHandoff handoff,
        IInput input,
        IConfirm confirm,
        IBusyRegistry busy,
        INotifier notifier,
        IClipboard clipboard,
        IDocumentPicker picker,
        WorkWordGateStore gates,
        IPromptCatalog prompts,
        ITokenCounter counter,
        WorkPlanning planning,
        TimeProvider clock,
        ILogger<ConversationViewModel> logger)
    {
        _planning = planning;
        _scope = scope;
        _sessions = sessions;
        _runner = runner;
        _models = models;
        _confirm = confirm;
        _context = SynchronizationContext.Current;

        _tree = new ConversationTree(
            scope,
            library,
            builder,
            sessions,
            removals,
            deletion,
            input,
            confirm);

        _composer = new ConversationComposer(sessions, builder, picker, confirm, scope, logger);

        _actions = new ConversationActions(clipboard);

        WorkSwitch workSwitch = new(scope, library, confirm);

        _lifecycle = new ConversationLifecycle(_tree, scope, sessions, runner, workSwitch, confirm);

        Catalog = new ConversationCatalog(
            scope,
            _tree,
            _lifecycle,
            workSwitch,
            confirm,
            _context,
            () => Current,
            choice => Current = choice,
            () => IsRunning,
            OpenAsync,
            SelectMainAsync,
            () => ReloadCommand,
            choice => _aimed = choice,
            value => Status = value);

        _modelList = new ConversationModels(
            models,
            sessions,
            logger,
            Models,
            () => Model,
            value => Silently(() => Model = value),
            () => IsAuto,
            value => Silently(() => IsAuto = value),
            () =>
            {
                OnPropertyChanged(nameof(CanCompose));
                OnPropertyChanged(nameof(ModelCaption));
                SendCommand.NotifyCanExecuteChanged();
            });

        Quick = new ConversationQuick(models, logger);

        Gates = new ConversationGates(gates, prompts, logger, value => Status = value);

        Modes =
        [
            new ChatChoice(ChatText.ModeStep, GenerationModes.Step),
            new ChatChoice(ChatText.ModePlan, GenerationModes.Plan)
        ];

        _endpoint = new ConversationEndpoint(
            scope,
            sessions,
            runner,
            _modelList,
            Quick,
            Models,
            Modes,
            () => Model,
            value => Model = value,
            () => IsAuto,
            value => IsAuto = value,
            value => Mode = value);

        Usage = new UsageMeter(counter, clock);

        _transcript = new ConversationTranscript(
            Messages,
            Usage,
            cards,
            clock,
            logger,
            value => Status = value,
            AnswerAsync,
            ConfirmScope)
        {
            Produced = _scope.Touch,
            Stance = () => Quick.SupportsThinking
                ? ConversationThinkingStance.Reasons
                : ConversationThinkingStance.NoTier
        };

        _transcript.PlanChanged = () => PlanBar.Show(_transcript.Plan);

        _rebuild = new ConversationRebuild(sessions, runner, _transcript, confirm, logger);

        _turns = new ConversationTurns(
            runner,
            sessions,
            busy,
            notifier,
            _transcript,
            handoff,
            logger,
            References,
            Attachments,
            () => Draft,
            value => Draft = value,
            value => IsRunning = value,
            value => Status = value,
            () => (_endpoint.PinnedProvider, _endpoint.PinnedModel),
            Stepwise);

        _messages = new ConversationMessages(
            scope,
            sessions,
            runner,
            confirm,
            _transcript,
            _composer,
            _turns,
            _endpoint,
            () => Current,
            () => Mode?.Key ?? GenerationModes.Step,
            () => IsRunning,
            () => Draft,
            value => Draft = value,
            () => Mode = Modes[1]);

        _messages.Offer(cards);

        _switch = new ConversationSwitch(
            scope,
            runner,
            _tree,
            _turns,
            _transcript,
            _modelList,
            _composer,
            _endpoint,
            _rebuild,
            Catalog.Show,
            PlanBar,
            Usage,
            _context,
            value => Status = value,
            value => Draft = value,
            () => OnPropertyChanged(nameof(CanCompose)),
            logger);

        _mode = Modes[0];

        Messages.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoMessages));

        References.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasReferences));
            SendCommand.NotifyCanExecuteChanged();
        };

        Attachments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAttachments));
            SendCommand.NotifyCanExecuteChanged();
        };

        Models.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CanCompose));
            OnPropertyChanged(nameof(ModelCaption));
            SendCommand.NotifyCanExecuteChanged();
        };

        _tickets =
        [
            scope.OnChanged(_ => Reset()),
            scope.OnRetitled(_tree.Retitle),
            sessions.OnLost(sessionKey => _switch.ReportLost(sessionKey))
        ];

        models.Changed += OnModelsChanged;
        planning.Confirmed += OnScaleConfirmed;
    }

    public async Task<bool> StopAsync(CancellationToken token)
    {
        if (_disposed)
        {
            return true;
        }

        await _turns.StopAsync(token);

        if (!_composer.TryFlushDraft(Draft))
        {
            _turns.ResumeAfterBlockedExit();
            Status = WorksText.StatusDraftSaveFailed;
            _confirm.Ask(new ConfirmRequest(WorksText.NavigationTitle, Status, FormText.Confirm)
            {
                ShowsCancelButton = false
            });

            return false;
        }

        Dispose();

        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _composer.PersistDraft(Draft);
        _composer.Drafts.Dispose();

        _disposed = true;

        _models.Changed -= OnModelsChanged;
        _planning.Confirmed -= OnScaleConfirmed;

        foreach (IDisposable ticket in _tickets)
        {
            ticket.Dispose();
        }

        _turns.Abandon();
    }

    public ObservableCollection<ChatBubble> Messages { get; } = [];

    public ObservableCollection<GenerationReference> References => _composer.References;

    public ObservableCollection<GenerationAttachment> Attachments => _composer.Attachments;

    public ObservableCollection<ITreeNode> ReferenceRoots => _composer.Roots;

    [ObservableProperty]
    private Func<ITreeNode, bool>? _referenceFilter;

    public void FilterReferences(string keyword)
    {
        string trimmed = keyword.Trim();

        ReferenceFilter = trimmed.Length == 0
            ? null
            : node => WorkTreeBuilder.Reference(node) is { } reference
                && reference.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
    }

    public bool HasNoMessages => Messages.Count == 0;

    public bool HasReferences => References.Count > 0;

    public bool HasAttachments => Attachments.Count > 0;

    public IReadOnlyList<ChatChoice> Modes { get; }

    public ObservableCollection<ChatChoice> Models { get; } = [];

    public UsageMeter Usage { get; }

    public ConversationQuick Quick { get; }

    public ConversationGates Gates { get; }

    public bool HasWork => _scope.ActiveWorkId is not null;

    public IReadOnlyList<ComposerAction> Actions =>
    [
        new ComposerAction(WorksPlanText.ScaleAction, WorksPlanText.ScaleActionPick, PlanScaleCommand)
    ];

    public bool IsDomainConversation => Current?.IsDomain == true;

    public bool CanCompose =>
        HasWork && Current is { IsDomain: false } && HasChatModel && !IsRunning && !_rebuild.Blocked;

    private bool HasChatModel => Models.Count > 0 && (IsAuto || Model is not null);

    public string ModelCaption =>
        Models.Count == 0
            ? ChatText.ModelNone
            : IsAuto || Model is null
                ? ChatText.ModelAuto
                : Model.Title;

    public ConversationCatalog Catalog { get; }

    ICommand IComposerHost.SendCommand => SendCommand;

    ICommand IComposerHost.StopCommand => StopCommand;

    void IComposerHost.BeginTuning(object? row)
    {
        if (row is not ChatChoice choice)
        {
            return;
        }

        (string provider, string model) = ConversationModels.Endpoint(choice);

        Quick.BeginTuning(provider, model);
    }

    void IComposerHost.EndTuning()
    {
        bool wasEditing = Quick.IsEditing;

        Quick.EndTuning();

        if (wasEditing)
        {
            RefreshModelTitlesCommand.Execute(null);
        }
    }

    void IComposerHost.FocusQuickSlot(string slot)
    {
        Quick.Focus(slot);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompose))]
    [NotifyPropertyChangedFor(nameof(IsDomainConversation))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private ConversationChoice? _current;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private string _draft = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompose))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isRunning;

    [ObservableProperty]
    private ChatChoice? _mode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompose))]
    [NotifyPropertyChangedFor(nameof(ModelCaption))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private ChatChoice? _model;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCompose))]
    [NotifyPropertyChangedFor(nameof(ModelCaption))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    private bool _isAuto = true;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task LoadAsync(CancellationToken token)
    {
        try
        {
            string? active = _scope.ActiveWorkId;

            await ReloadTreeAsync(token);

            if (active is { } workId)
            {
                await _sessions.RowsAsync(workId, token);
            }

            _replaced = await _modelList.RefreshAsync(token);

            await SelectMainAsync(token);

            _shown = active;

            if (_replaced && Status.Length == 0)
            {
                Status = WorksText.NoticeModelGone;
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshModelTitlesAsync(CancellationToken token)
    {
        await _modelList.RefreshAsync(token);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RefreshModelsAsync(CancellationToken token)
    {
        Status = await _endpoint.RefreshAsync(Current, Status, token);
    }

    private void OnModelsChanged()
    {
        _switch.Marshalled(() => RefreshModelsCommand.Execute(null));
    }

    private void OnScaleConfirmed(WorkPlanningConfirmed confirmed)
    {
        _switch.Marshalled(() =>
        {
            if (_disposed || confirmed.WorkId != _scope.ActiveWorkId)
            {
                return;
            }

            string modeKey = confirmed.Planned ? GenerationModes.Plan : GenerationModes.Step;

            if (IsRunning)
            {
                _endpoint.Remember(modeKey);

                return;
            }

            Mode = Modes.First(choice => choice.Key == modeKey);
        });
    }

    private Task ReloadTreeAsync(CancellationToken token)
    {
        return Catalog.RebuildAsync(token);
    }

    private async Task SelectMainAsync(CancellationToken token)
    {
        ConversationChoice? aimed = _aimed;

        _aimed = null;

        await _switch.MainAsync(aimed, token);
    }

    [RelayCommand]
    private async Task ReloadAsync(CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested
                && _scope.ActiveWorkId is { } workId
                && workId != _shown)
            {
                await LoadAsync(token);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync(CancellationToken token)
    {
        await _messages.SendAsync(token);
    }

    [RelayCommand]
    private void Attach()
    {
        _composer.Attach();
    }

    public async Task GenerateScaleAsync(string workId, bool planned, CancellationToken token)
    {
        if (IsRunning || _scope.ActiveWorkId != workId)
        {
            return;
        }

        if (ReloadCommand.ExecutionTask is { IsCompleted: false } loading)
        {
            await loading.WaitAsync(token);
        }

        if (Current is not { IsDomain: false } current || current.WorkId != workId)
        {
            await LoadAsync(token);
        }

        if (_scope.ActiveWorkId != workId || Current is not { IsDomain: false })
        {
            return;
        }

        _endpoint.Remember(planned ? GenerationModes.Plan : GenerationModes.Step);
        await _endpoint.RememberModeAsync(Current, Mode!.Key, token);
        await _messages.GenerateScaleAsync(token);
    }

    [RelayCommand]
    private async Task PlanScaleAsync(CancellationToken token)
    {
        if (IsRunning || _scope.ActiveWorkId is not { Length: > 0 } workId)
        {
            return;
        }

        WorkPlanningResult result = await Task.Run(() => _planning.Ask(workId), token);

        if (_scope.ActiveWorkId == workId)
        {
            Status = result.Record is { } record
                ? WorksPlanText.SummaryScaleSettled(record.GenreKey, record.TotalChapters, record.TotalVolumes)
                : result.Notice;

            if (result.Confirmed)
            {
                await GenerateScaleAsync(workId, result.Planned, token);
            }
        }
    }

    [RelayCommand]
    private void RemoveAttachment(GenerationAttachment? attachment)
    {
        _composer.RemoveAttachment(attachment);
    }

    [RelayCommand]
    private void ActivateReference(ITreeNode? node)
    {
        if (WorkTreeBuilder.Reference(node) is not { } reference)
        {
            return;
        }

        if (_composer.Contains(reference))
        {
            _composer.RemoveReference(reference);

            return;
        }

        if (_composer.IsFull)
        {
            Status = ChatText.NoticeReferenceLimit(ConversationComposer.ReferenceLimit);

            return;
        }

        _composer.AddReference(reference);
    }

    [RelayCommand]
    private void RemoveReference(GenerationReference? reference)
    {
        _composer.RemoveReference(reference);
    }

    [RelayCommand(CanExecute = nameof(HasWork))]
    private async Task LoadReferencesAsync(CancellationToken token)
    {
        if (_scope.ActiveWorkId is { } workId)
        {
            await _composer.LoadRootsAsync(workId, token);
        }
    }

    [RelayCommand]
    private void Stop()
    {
        _turns.Stop();
    }

    [RelayCommand]
    private async Task ActAsync(ChatBubble? bubble, CancellationToken token)
    {
        if (IsRunning)
        {
            if (bubble is { Kind: ChatBubbleKind.Progress })
            {
                Stop();
            }

            return;
        }

        await _messages.ResumeAsync(bubble, token);
    }

    public ConversationPlanBar PlanBar { get; } = new();

    [RelayCommand]
    private async Task CopySelectionAsync(string? text)
    {
        if (await _actions.CopyTextAsync(text) is { } failure)
        {
            Status = failure;
        }
    }

    [RelayCommand]
    private async Task CopyAsync(ChatBubble? bubble)
    {
        if (await _actions.CopyAsync(bubble) is { } failure)
        {
            Status = failure;
        }
    }

    [RelayCommand]
    private async Task DeleteMessageAsync(ChatBubble? bubble, CancellationToken token)
    {
        if (await _messages.ForgetAsync(bubble, token))
        {
            await OpenAsync(token);
        }
    }

    [RelayCommand]
    private async Task RememberModeAsync(CancellationToken token)
    {
        await _endpoint.RememberModeAsync(Current, Mode?.Key ?? GenerationModes.Step, token);
    }

    [RelayCommand]
    private async Task ChooseModelAsync(CancellationToken token)
    {
        await _endpoint.ChooseAsync(Current, token);
    }

    private bool ConfirmScope(GenerationApprovalScope scope)
    {
        return _messages.ConfirmScope(scope);
    }

    private Task AnswerAsync(
        ChatBubble bubble,
        bool approved,
        GenerationApprovalScope scope,
        CancellationToken token)
    {
        return _messages.AnswerAsync(bubble, approved, scope, token);
    }

    [RelayCommand]
    private async Task OpenAsync(CancellationToken token)
    {
        try
        {
            await RestoreAsync(token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RestoreAsync(CancellationToken token)
    {
        await _switch.RestoreAsync(Current, token);
    }

    private void Silently(Action change)
    {
        _endpoint.Silently(change);
    }

    private void Stepwise()
    {
        if (Mode?.Key == GenerationModes.Plan)
        {
            Mode = Modes[0];
        }
    }

    private void Reset()
    {
        string? previous = _shown;
        _shown = null;

        if (previous is not null)
        {
            _runner.Release(previous);
        }

        _composer.PersistDraft(Draft);

        Draft = string.Empty;

        Status = _switch.Clear();

        OnPropertyChanged(nameof(HasWork));
        OnPropertyChanged(nameof(CanCompose));

        if (_scope.ActiveWorkId is not null)
        {
            ReloadCommand.Execute(null);
        }
    }

    private bool CanSend()
    {
        return CanCompose && (Draft.Trim().Length > 0 || References.Count > 0 || Attachments.Count > 0);
    }

    partial void OnDraftChanged(string value)
    {
        Usage.Draft(value);
    }

    partial void OnIsRunningChanged(bool value)
    {
        Catalog.Refresh();
    }

    partial void OnCurrentChanged(ConversationChoice? value)
    {
        Catalog.Refresh();
    }

    partial void OnCurrentChanging(ConversationChoice? oldValue, ConversationChoice? newValue)
    {
        _composer.PersistDraft(Draft);
    }

    partial void OnModeChanged(ChatChoice? value)
    {
        if (_endpoint.Remembering(value))
        {
            RememberModeCommand.Execute(null);
        }
    }

    partial void OnModelChanged(ChatChoice? value)
    {
        if (_endpoint.Pinning(value))
        {
            ChooseModelCommand.Execute(null);
        }
    }

    partial void OnIsAutoChanged(bool value)
    {
        if (_endpoint.Switching(value))
        {
            ChooseModelCommand.Execute(null);
        }
    }
}
