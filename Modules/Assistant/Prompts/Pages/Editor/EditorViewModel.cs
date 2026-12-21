using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Assistant.Prompts;

public partial class EditorViewModel : ObservableObject
{
    private readonly ILogger<EditorViewModel> _logger;

    private string _draftKey = string.Empty;

    public EditorViewModel(PromptsSession session, ILogger<EditorViewModel> logger)
    {
        Session = session;
        _logger = logger;
        _scope = session.Scopes.FirstOrDefault();
    }

    public PromptsSession Session { get; }

    public string VariablesSummary => PromptsText.SummaryVariables(Variables.Count);

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private PromptScopeChoice? _scope;

    [ObservableProperty]
    private string _body = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<string> _variables = [];

    [ObservableProperty]
    private string _preview = string.Empty;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private Task Load()
    {
        return Session.LoadAsync();
    }

    [RelayCommand]
    private void Create()
    {
        _draftKey = string.Empty;

        Title = string.Empty;
        Body = string.Empty;
        Scope = Session.Scopes.FirstOrDefault();
        Status = string.Empty;
    }

    [RelayCommand]
    private async Task Save()
    {
        if (Title.Trim().Length == 0)
        {
            Status = PromptsText.StatusEmptyTitle;

            return;
        }

        string scope = Scope?.Key ?? string.Empty;

        if (_draftKey.Length == 0)
        {
            PromptRecord created = await Session.CreateAsync(Title.Trim(), scope, Body);

            _draftKey = created.Key;
        }
        else
        {
            await Session.SaveAsync(new PromptRecord
            {
                Key = _draftKey,
                Title = Title.Trim(),
                Scope = scope,
                Body = Body,
                IsBuiltIn = false
            });
        }

        Status = PromptsText.StatusSaved;
    }

    partial void OnBodyChanged(string value)
    {
        Refresh();
    }

    private void Refresh()
    {
        IReadOnlyList<string> names = PromptVariables.Names(Body);

        Variables = names;
        Preview = PromptVariables.Preview(Body, names);

        OnPropertyChanged(nameof(VariablesSummary));
    }
}
