using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Icons;

namespace TY.Modules.Assistant.Models;

public partial class ParametersViewModel : ObservableObject
{
    private readonly ILogger<ParametersViewModel> _logger;

    private int _seen = -1;

    public ParametersViewModel(ModelsSession session, ILogger<ParametersViewModel> logger)
    {
        Session = session;
        _logger = logger;

        session.PropertyChanged += OnSessionChanged;
    }

    public ModelsSession Session { get; }

    public string IconKey => IconKeys.Assistant;

    public IReadOnlyList<Choice<TuningScope>> Scopes { get; } =
    [
        new Choice<TuningScope>(ModelsText.ScopeEndpoint, TuningScope.Endpoint),
        new Choice<TuningScope>(ModelsText.ScopeModel, TuningScope.Model)
    ];

    public ObservableCollection<ModelItem> EnabledModels { get; } = [];

    public bool IsModelScope => SelectedScope.Value == TuningScope.Model;

    public bool IsEndpointScope => !IsModelScope;

    public string ModelHeader => IsModelScope && EnabledModels.Count == 0 && Session.CurrentEndpoint is not null
        ? ModelsText.NoticeModelHeader(ModelsText.ModelsNoneEnabled)
        : ModelsText.FieldModel;

    public string NoticeEndpoint => Session.CurrentEndpoint is null ? ModelsText.EndpointsNone : string.Empty;

    public string EndpointAction => Session.CurrentEndpoint?.IsEnabled == false
        ? ModelsText.ButtonStartEndpoint
        : ModelsText.ButtonStopEndpoint;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsModelScope))]
    [NotifyPropertyChangedFor(nameof(IsEndpointScope))]
    [NotifyPropertyChangedFor(nameof(ModelHeader))]
    private Choice<TuningScope> _selectedScope =
        new(ModelsText.ScopeEndpoint, TuningScope.Endpoint);

    [ObservableProperty]
    private ModelItem? _selectedTunedModel;

    [ObservableProperty]
    private TuningItem _tuning = new(ModelTuning.Empty, ReasoningEfforts.Vocabulary, true);

    [ObservableProperty]
    private LimitsItem? _limits;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleEndpointCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        await Session.LoadAsync();

        if (_seen != Session.Revision)
        {
            Refresh();
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        IsBusy = true;

        try
        {
            string report = Collect();

            await Session.SaveAsync();

            Status = report.Length > 0 ? report : ModelsText.StatusSaved;

            Refresh();
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            _logger.LogError(failure, "参数没能落盘，磁盘上还是上一次保存的内容");

            Status = ModelsText.StatusSaveFailed;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanToggleEndpoint))]
    private async Task ToggleEndpoint()
    {
        ProviderItem? endpoint = Session.CurrentEndpoint;

        if (endpoint is null)
        {
            Status = ModelsText.StatusNoEndpoint;

            return;
        }

        IsBusy = true;

        bool previous = endpoint.IsEnabled;

        try
        {
            endpoint.IsEnabled = !previous;

            await Session.SaveAsync();

            Status = endpoint.IsEnabled
                ? ModelsText.StatusEndpointStarted(endpoint.Title)
                : ModelsText.StatusEndpointStopped(endpoint.Title);
        }
        catch (Exception failure) when (ModelsOptionsStore.IsWriteFailure(failure))
        {
            endpoint.IsEnabled = previous;

            _logger.LogError(failure, "端点启停没能落盘，界面已经退回上次保存的样子：{Endpoint}", endpoint.Key);

            Status = ModelsText.StatusSaveFailed;
        }
        finally
        {
            OnPropertyChanged(nameof(EndpointAction));

            IsBusy = false;
        }
    }

    [RelayCommand]
    private void Automatic()
    {
        ModelItem? model = SelectedTunedModel;

        if (model is null)
        {
            Status = ModelsText.StatusNoModel;

            return;
        }

        ModelRow next = Session.Resolver.Describe(model.Row with { IsUserEdited = false });

        model.Replace(next, Session.Resolver.Resolve(next));

        Build();
    }

    partial void OnSelectedScopeChanged(Choice<TuningScope> value)
    {
        Build();
    }

    partial void OnSelectedTunedModelChanged(ModelItem? value)
    {
        Build();
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ModelsSession.CurrentEndpoint))
        {
            Refresh();
        }
    }

    private void Refresh()
    {
        _seen = Session.Revision;

        EnabledModels.Clear();

        foreach (ModelItem item in Session.RowsFor(Session.CurrentEndpoint).Where(item => item.IsEnabled))
        {
            EnabledModels.Add(item);
        }

        if (SelectedTunedModel is null || !EnabledModels.Contains(SelectedTunedModel))
        {
            SelectedTunedModel = EnabledModels.FirstOrDefault();
        }

        OnPropertyChanged(nameof(ModelHeader));
        OnPropertyChanged(nameof(NoticeEndpoint));
        OnPropertyChanged(nameof(EndpointAction));

        ToggleEndpointCommand.NotifyCanExecuteChanged();

        Build();
    }

    private void Build()
    {
        if (SelectedScope.Value == TuningScope.Endpoint)
        {
            Tuning = new TuningItem(
                Session.CurrentEndpoint?.Template ?? ModelTuning.Empty,
                ReasoningEfforts.Vocabulary,
                true);
            Limits = null;

            return;
        }

        ModelItem? model = SelectedTunedModel;

        if (model is null)
        {
            Tuning = new TuningItem(ModelTuning.Empty, [], false);
            Limits = null;

            return;
        }

        Tuning = new TuningItem(
            model.Row.Knobs,
            model.Profile.SelectableEfforts,
            model.Profile.HasBudget,
            model.Profile);

        Limits = new LimitsItem(model.Row, model.Profile);
    }

    private string Collect()
    {
        List<string> rejected = [];

        if (SelectedScope.Value == TuningScope.Endpoint)
        {
            ProviderItem? endpoint = Session.CurrentEndpoint;

            if (endpoint is null)
            {
                return ModelsText.StatusNoEndpoint;
            }

            endpoint.Template = Tuning.Apply(rejected).Normalized();

            if (rejected.Count > 0)
            {
                return ModelsText.StatusIgnored(string.Join("、", rejected));
            }

            return ModelsText.StatusTemplateSaved(
                Session.RowsFor(endpoint).Count(item => item.Row.Knobs.IsEmpty));
        }

        ModelItem? model = SelectedTunedModel;

        if (model is null)
        {
            return ModelsText.StatusNoModel;
        }

        ModelRow next = model.Row with { Tuning = Tuning.Apply(rejected).Normalized() };

        if (Limits is not null)
        {
            ModelRow edited = Limits.Apply(next, rejected);
            ModelRow automatic = Session.Resolver.Describe(next with { IsUserEdited = false });

            bool differs = edited.Kind != automatic.Kind
                || edited.Context != automatic.Context
                || edited.MaxOutput != automatic.MaxOutput
                || edited.Tools != automatic.Tools
                || edited.Vision != automatic.Vision
                || edited.Streaming != automatic.Streaming
                || edited.Temperature != automatic.Temperature;

            next = differs
                ? edited with { IsUserEdited = true }
                : automatic with { Tuning = edited.Tuning, IsUserEdited = false };
        }

        model.Replace(next, Session.Resolver.Resolve(next));

        return rejected.Count > 0 ? ModelsText.StatusIgnored(string.Join("、", rejected)) : string.Empty;
    }

    private bool CanSave()
    {
        return !IsBusy;
    }

    private bool CanToggleEndpoint()
    {
        return !IsBusy && Session.CurrentEndpoint is not null;
    }
}
