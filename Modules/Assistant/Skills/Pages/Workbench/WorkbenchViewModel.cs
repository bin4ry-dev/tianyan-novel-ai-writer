using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;

namespace TY.Modules.Assistant.Skills;

public partial class WorkbenchViewModel : ObservableObject
{
    private readonly ILogger<WorkbenchViewModel> _logger;

    private string _draftKey = string.Empty;

    public WorkbenchViewModel(SkillsSession session, ILogger<WorkbenchViewModel> logger)
    {
        Session = session;
        _logger = logger;

        _scope = session.Scopes.FirstOrDefault();
        _purpose = session.Purposes.FirstOrDefault();
        _orchestration = session.Orchestrations.FirstOrDefault();
        _output = session.Outputs.FirstOrDefault();
    }

    public SkillsSession Session { get; }

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private SkillChoice? _scope;

    [ObservableProperty]
    private SkillChoice? _purpose;

    [ObservableProperty]
    private SkillChoice? _orchestration;

    [ObservableProperty]
    private SkillChoice? _output;

    [ObservableProperty]
    private string _children = string.Empty;

    [ObservableProperty]
    private string _preview = string.Empty;

    [ObservableProperty]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        await Session.LoadAsync();

        Refresh();
    }

    [RelayCommand]
    private void Create()
    {
        _draftKey = string.Empty;

        Title = string.Empty;
        Children = string.Empty;
        Scope = Session.Scopes.FirstOrDefault();
        Purpose = Session.Purposes.FirstOrDefault();
        Orchestration = Session.Orchestrations.FirstOrDefault();
        Output = Session.Outputs.FirstOrDefault();
        Status = string.Empty;

        Refresh();
    }

    [RelayCommand]
    private async Task Save()
    {
        if (Title.Trim().Length == 0)
        {
            Status = SkillsText.StatusEmptyTitle;

            return;
        }

        if (_draftKey.Length == 0)
        {
            SkillPack created = await Session.CreateAsync(
                Title.Trim(),
                Scope?.Key ?? PromptScopes.Generate,
                Pick(Purpose?.Key, ModelPurpose.Chat),
                Pick(Orchestration?.Key, SkillOrchestration.Single),
                Pick(Output?.Key, SkillOutput.Text),
                Split(Children));

            _draftKey = created.Key;
        }
        else
        {
            await Session.SaveAsync(Draft());
        }

        Status = SkillsText.StatusSaved;

        Refresh();
    }

    partial void OnScopeChanged(SkillChoice? value)
    {
        Refresh();
    }

    partial void OnOrchestrationChanged(SkillChoice? value)
    {
        Refresh();
    }

    partial void OnOutputChanged(SkillChoice? value)
    {
        Refresh();
    }

    partial void OnChildrenChanged(string value)
    {
        Refresh();
    }

    private void Refresh()
    {
        SkillPlan plan = Session.Compose(Draft());

        Preview = plan.Instructions;
        Summary = plan.IsRunnable
            ? SkillsText.StatusRunnable
            : SkillsText.StatusMissing(string.Join("、", plan.Missing));
    }

    private SkillPack Draft()
    {
        return new SkillPack
        {
            Key = _draftKey,
            Title = Title.Trim(),
            PromptScope = Scope?.Key ?? PromptScopes.Generate,
            Purpose = Pick(Purpose?.Key, ModelPurpose.Chat),
            Orchestration = Pick(Orchestration?.Key, SkillOrchestration.Single),
            Output = Pick(Output?.Key, SkillOutput.Text),
            Children = Split(Children),
            IsBuiltIn = false
        };
    }

    private static TValue Pick<TValue>(string? key, TValue fallback)
        where TValue : struct, Enum
    {
        return Enum.TryParse(key, out TValue parsed) ? parsed : fallback;
    }

    private static IReadOnlyList<string> Split(string value)
    {
        return
        [
            .. value
                .Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        ];
    }
}
