using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Text;

namespace TY.Modules.Assistant.Models;

public partial class EndpointsViewModel : ObservableObject
{
    public const string KeyMask = "••••••••••••";

    private readonly IInput _input;

    private readonly IConfirm _confirm;

    private readonly ILogger<EndpointsViewModel> _logger;

    private readonly Dictionary<EndpointKind, ProviderItem> _drafts = [];

    private readonly List<IAsyncRelayCommand> _cancellable;

    private readonly EndpointsEditing _editing;

    private ProviderItem? _anchor;

    private bool _filling;

    private bool _masked;

    private bool _following;

    public EndpointsViewModel(
        ModelsSession session,
        IInput input,
        IConfirm confirm,
        ILogger<EndpointsViewModel> logger)
    {
        Session = session;
        Listing = new ModelListing(session);
        _input = input;
        _confirm = confirm;
        _logger = logger;
        _cancellable = [FetchCommand, TestCommand, TestModelCommand];

        _editing = new EndpointsEditing(
            session,
            Listing,
            input,
            confirm,
            logger,
            _drafts,
            value => Status = value,
            value => IsBusy = value,
            Follow);

        session.PropertyChanged += OnSessionChanged;

        foreach (IAsyncRelayCommand command in _cancellable)
        {
            command.PropertyChanged += OnCancellableChanged;
        }
    }

    public ModelsSession Session { get; }

    public ModelListing Listing { get; }

    public string IconKey => IconKeys.Assistant;

    public IReadOnlyList<EndpointChoice> Kinds => EndpointKinds.All;

    public bool HasProvider => SelectedProvider is not null;

    public string FetchAction => SelectedProvider is { } provider && provider.FetchedAt.Length > 0
        ? ModelsText.ButtonRefetch
        : ModelsText.ButtonFetch;

    public bool IsOfficial => SelectedKind.Kind == EndpointKind.Official;

    public bool IsManual => !IsOfficial;

    public string EndpointNamePlaceholder => IsOfficial
        ? ModelsText.NoticeOfficialEndpointName
        : string.Empty;

    public bool IsCancellable => _cancellable.Any(command => command.CanBeCanceled);

    public bool CanEditAssignments => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOfficial))]
    [NotifyPropertyChangedFor(nameof(IsManual))]
    [NotifyPropertyChangedFor(nameof(EndpointNamePlaceholder))]
    private EndpointChoice _selectedKind = EndpointKinds.All[0];

    [ObservableProperty]
    private ProviderItem? _selectedOfficial;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProvider))]
    [NotifyPropertyChangedFor(nameof(FetchAction))]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    private ProviderItem? _selectedProvider;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditAssignments))]
    [NotifyCanExecuteChangedFor(nameof(FetchCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestCommand))]
    [NotifyCanExecuteChangedFor(nameof(TestModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(ApplyAssignmentCommand))]
    [NotifyCanExecuteChangedFor(nameof(NewEndpointCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveEndpointCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveModelCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleScopeCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleEnabledOnlyCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        await Session.LoadAsync();

        if (SelectedProvider is null || IsStale(SelectedProvider))
        {
            Follow(Session.CurrentEndpoint);
        }

        Listing.RefreshIfStale();
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task Fetch(CancellationToken token)
    {
        IsBusy = true;
        Status = ModelsText.StatusFetching;

        try
        {
            ProviderItem? endpoint = await Store();

            if (endpoint is null)
            {
                return;
            }

            ModelFetchResult result = await Session.FetchAsync(endpoint, token);

            Status = result.Succeeded
                ? ModelsText.StatusFetched(result.Added, result.Retired)
                : result.Failure is { } reason
                    ? Describe(reason, ModelsText.StatusFetchFailed)
                    : ModelsText.StatusFetchFailed;

            Listing.Refresh();

            OnPropertyChanged(nameof(FetchAction));
        }
        catch (OperationCanceledException)
        {
            Status = ModelsText.StatusCanceled;
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, SelectedProvider?.Title ?? string.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanAct))]
    private async Task Test(CancellationToken token)
    {
        if (!TryAddress(out ProviderItem? endpoint))
        {
            ShowTestResult(ModelsText.ButtonTest);

            return;
        }

        IsBusy = true;
        Status = ModelsText.StatusTesting;

        try
        {
            ProbeResult result = await Session.ProbeAsync(endpoint, Typed(), token);

            Status = Describe(result, ModelsText.StatusReachable(result.Count));

            if (result.Succeeded)
            {
                if (_confirm.Ask(new ConfirmRequest(
                    ModelsText.ButtonTest,
                    Status,
                    ModelsText.ButtonFetch)
                {
                    CancelText = FormText.Confirm
                }))
                {
                    await Fetch(token);
                }

                return;
            }

            ShowTestResult(ModelsText.ButtonTest);
        }
        catch (OperationCanceledException)
        {
            Status = ModelsText.StatusCanceled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanTestModel))]
    private async Task TestModel(ModelItem? model, CancellationToken token)
    {
        ProviderItem? endpoint = model is null ? null : Session.EndpointOf(model);

        if (endpoint is null || model is null)
        {
            Status = ModelsText.StatusNoModel;
            ShowTestResult(ModelsText.ButtonTestModel);

            return;
        }

        if (endpoint.EffectiveUrl.Length == 0)
        {
            Status = ModelsText.StatusNoAddress;
            ShowTestResult(ModelsText.ButtonTestModel);

            return;
        }

        if (model.Kind != ModelKind.Chat)
        {
            Status = ModelsText.StatusKindNotTestable(ModelKinds.Title(model.Kind));
            ShowTestResult(ModelsText.ButtonTestModel);

            return;
        }

        IsBusy = true;
        Status = ModelsText.StatusTesting;

        try
        {
            string password = ReferenceEquals(SelectedProvider, endpoint) ? Typed() : string.Empty;

            ProbeResult result = await Session.ProbeChatAsync(endpoint, model.Row.Id, password, token);

            Status = Describe(result, ModelsText.StatusModelReachable(model.Title));
            ShowTestResult(ModelsText.ButtonTestModel);
        }
        catch (OperationCanceledException)
        {
            Status = ModelsText.StatusCanceled;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowTestResult(string title)
    {
        _confirm.Ask(new ConfirmRequest(title, Status, FormText.Confirm)
        {
            ShowsCancelButton = false
        });
    }

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void Stop()
    {
        foreach (IAsyncRelayCommand command in _cancellable.Where(command => command.CanBeCanceled))
        {
            command.Cancel();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        IsBusy = true;

        try
        {
            if (await Store() is not null)
            {
                Status = ModelsText.StatusSaved;
            }
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            SaveFailed(failure, SelectedProvider?.Title ?? string.Empty);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void NewEndpoint()
    {
        if (!_confirm.Ask(new ConfirmRequest(
            ModelsText.ButtonNewEndpoint,
            ModelsText.ConfirmNewEndpoint,
            FormText.Confirm)))
        {
            return;
        }

        Blank();

        Status = ModelsText.StatusNewEndpoint;
    }

    [RelayCommand(CanExecute = nameof(CanEditModels))]
    private Task RemoveEndpoint()
    {
        return _editing.RemoveEndpointAsync();
    }

    [RelayCommand(CanExecute = nameof(CanEditModels))]
    private Task AddModel()
    {
        return _editing.AddModelAsync();
    }

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanEditModel))]
    private Task ToggleModel(ModelItem? model)
    {
        return _editing.ToggleModelAsync(model);
    }

    [RelayCommand(AllowConcurrentExecutions = true, CanExecute = nameof(CanSaveAssignment))]
    private Task ApplyAssignment(AssignmentItem? assignment)
    {
        return _editing.ApplyAssignmentAsync(assignment);
    }

    [RelayCommand(CanExecute = nameof(CanEditModel))]
    private Task RemoveModel(ModelItem? model)
    {
        return _editing.RemoveModelAsync(model);
    }

    [RelayCommand(CanExecute = nameof(CanEditModels))]
    private Task EnableAll()
    {
        return _editing.BulkAsync(true);
    }

    [RelayCommand(CanExecute = nameof(CanEditModels))]
    private Task DisableAll()
    {
        return _editing.BulkAsync(false);
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private void ToggleScope()
    {
        Status = string.Empty;

        Listing.IsEvery = !Listing.IsEvery;
    }

    [RelayCommand(CanExecute = nameof(CanBrowse))]
    private void ToggleEnabledOnly()
    {
        Status = string.Empty;

        Listing.IsEnabledOnly = !Listing.IsEnabledOnly;
    }

    partial void OnSelectedKindChanged(EndpointChoice value)
    {
        Rebind();
    }

    partial void OnSelectedOfficialChanged(ProviderItem? value)
    {
        if (SelectedKind.Kind == EndpointKind.Official)
        {
            Rebind();
        }
    }

    partial void OnSelectedProviderChanged(ProviderItem? value)
    {
        Fill(value);
    }

    partial void OnPasswordChanged(string value)
    {
        if (!_filling)
        {
            _masked = false;
        }
    }

    private void Fill(ProviderItem? endpoint)
    {
        _filling = true;

        try
        {
            _masked = endpoint?.HasKey == true;

            Password = _masked ? KeyMask : string.Empty;
        }
        finally
        {
            _filling = false;
        }
    }

    private string Typed()
    {
        return _masked ? string.Empty : Password;
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(ModelsSession.CurrentEndpoint))
        {
            return;
        }

        Follow();

        AddModelCommand.NotifyCanExecuteChanged();
        EnableAllCommand.NotifyCanExecuteChanged();
        DisableAllCommand.NotifyCanExecuteChanged();
        TestModelCommand.NotifyCanExecuteChanged();
        RemoveEndpointCommand.NotifyCanExecuteChanged();
    }

    private void OnCancellableChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(IsCancellable));

        StopCommand.NotifyCanExecuteChanged();
    }

    private void SaveFailed(Exception failure, string subject)
    {
        _editing.SaveFailed(failure, subject);
    }

    private ProviderItem? FirstOfficial()
    {
        return Session.Officials.Count > 0 ? Session.Officials[0] : null;
    }

    private bool IsStale(ProviderItem endpoint)
    {
        return !Session.Providers.Contains(endpoint) && !_drafts.ContainsValue(endpoint);
    }

    private void Follow()
    {
        if (IsBusy)
        {
            return;
        }

        Follow(Session.CurrentEndpoint);
    }

    private void Follow(ProviderItem? endpoint)
    {
        if (_following)
        {
            return;
        }

        _following = true;

        try
        {
            if (endpoint is null)
            {
                _anchor = null;

                SelectedOfficial = FirstOfficial();
                SelectedKind = EndpointKinds.Find(EndpointKind.Official);

                Rebind();

                return;
            }

            Adopt(endpoint);

            Fill(endpoint);
        }
        finally
        {
            _following = false;
        }
    }

    private void Rebind()
    {
        if (SelectedKind.Kind == EndpointKind.Official)
        {
            SelectedProvider = SelectedOfficial;

            return;
        }

        SelectedProvider = _anchor is not null && _anchor.Kind == SelectedKind.Kind
            ? _anchor
            : Draft(SelectedKind.Kind);
    }

    private void Adopt(ProviderItem? endpoint)
    {
        if (endpoint is null)
        {
            return;
        }

        _anchor = endpoint.IsCustom ? endpoint : null;

        if (endpoint.IsOfficial)
        {
            SelectedOfficial = endpoint;
        }

        SelectedKind = EndpointKinds.Find(endpoint.Kind);

        Rebind();
    }

    private ProviderItem Draft(EndpointKind kind)
    {
        if (!_drafts.TryGetValue(kind, out ProviderItem? draft))
        {
            draft = Session.Draft(kind);

            _drafts[kind] = draft;
        }

        return draft;
    }

    private void Blank()
    {
        _filling = true;

        try
        {
            _masked = false;
            Password = string.Empty;
        }
        finally
        {
            _filling = false;
        }

        if (SelectedKind.Kind == EndpointKind.Official)
        {
            return;
        }

        _anchor = null;

        _drafts.Remove(SelectedKind.Kind);

        Rebind();
    }

    private async Task<ProviderItem?> Store()
    {
        if (!TryAddress(out ProviderItem? endpoint))
        {
            return null;
        }

        ProviderItem stored;
        string typed = Typed();

        if (Session.Providers.Contains(endpoint))
        {
            endpoint.IsEnabled = true;

            await Session.SaveAsync(endpoint, typed);

            stored = endpoint;
        }
        else
        {
            stored = await Session.CommitAsync(endpoint, typed);
        }

        Session.CurrentEndpoint = stored;

        Follow(stored);

        return stored;
    }

    private bool TryAddress([NotNullWhen(true)] out ProviderItem? endpoint)
    {
        endpoint = SelectedProvider;

        if (endpoint is null)
        {
            Status = ModelsText.StatusNoEndpoint;

            return false;
        }

        if (string.IsNullOrWhiteSpace(endpoint.EffectiveUrl))
        {
            Status = ModelsText.StatusNoAddress;

            return false;
        }

        if (!ModelProtocols.IsHttpAddress(endpoint.EffectiveUrl))
        {
            Status = ModelsText.StatusInvalidAddress;

            return false;
        }

        if (!EndpointHeaders.IsValid(endpoint.ParsedHeaders) || !EndpointHeaders.IsValidValue(Typed()))
        {
            Status = ModelsText.StatusInvalidRequest;

            return false;
        }

        return true;
    }

    private static string Describe(ProbeResult result, string success)
    {
        if (result.Succeeded)
        {
            return success;
        }

        string head = result.Outcome switch
        {
            ProbeOutcome.Mismatch => ModelsText.StatusMismatch,
            ProbeOutcome.Empty => ModelsText.StatusCatalogEmpty,
            ProbeOutcome.WebPage => ModelsText.StatusWebPage,
            ProbeOutcome.Unauthorized => ModelsText.StatusUnauthorized,
            ProbeOutcome.NotFound => ModelsText.StatusNotFound,
            ProbeOutcome.Throttled => ModelsText.StatusThrottled,
            ProbeOutcome.Refused => ModelsText.StatusRefused,
            ProbeOutcome.Blocked => ModelsText.StatusBlocked,
            ProbeOutcome.InvalidAddress => ModelsText.StatusInvalidAddress,
            ProbeOutcome.InvalidRequest => ModelsText.StatusInvalidRequest,
            _ => ModelsText.StatusUnreachable
        };

        return result.Detail.Length == 0 ? head : ModelsText.StatusWithDetail(head, result.Detail);
    }

    private bool CanAct()
    {
        return !IsBusy && SelectedProvider is not null;
    }

    private bool CanTestModel(ModelItem? model)
    {
        return !IsBusy && Session.CurrentEndpoint is not null && model is not null;
    }

    private bool CanStop()
    {
        return IsCancellable;
    }

    private bool CanSave()
    {
        return !IsBusy;
    }

    private bool CanBrowse()
    {
        return !IsBusy;
    }

    private bool CanEditModels()
    {
        return !IsBusy && Session.CurrentEndpoint is not null;
    }

    private bool CanEditModel(ModelItem? model)
    {
        return !IsBusy && model is not null;
    }

    private bool CanSaveAssignment(AssignmentItem? assignment)
    {
        return !IsBusy && assignment is not null;
    }
}
