using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Dialogs;

namespace TY.Modules.Assistant.Prompts;

public partial class ListingViewModel : ObservableObject
{
    private readonly IConfirm _confirm;

    private readonly ILogger<ListingViewModel> _logger;

    public ListingViewModel(
        PromptsSession session,
        IConfirm confirm,
        ILogger<ListingViewModel> logger)
    {
        Session = session;
        Prompts = new PromptPaging(session);
        _confirm = confirm;
        _logger = logger;

        Prompts.PropertyChanged += OnPromptsChanged;
    }

    public PromptsSession Session { get; }

    public PromptPaging Prompts { get; }

    public string Preview => Selected?.Record.Body ?? string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private PromptItem? _selected;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        await Session.LoadAsync();

        Prompts.RefreshIfStale();
    }

    [RelayCommand]
    private void Switch()
    {
        Selected = null;
        Status = string.Empty;

        Prompts.IsOwned = !Prompts.IsOwned;
    }

    private void OnPromptsChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(PromptPaging.SelectedCategory))
        {
            Selected = null;
            Status = string.Empty;
        }
    }

    [RelayCommand]
    private async Task Toggle(PromptItem? item)
    {
        if (item is null)
        {
            return;
        }

        await Session.ToggleAsync(item);

        Status = PromptsText.StatusSaved;
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task Delete()
    {
        PromptItem? selected = Selected;

        if (selected is null || selected.IsBuiltIn)
        {
            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            PromptsText.DeleteTitle,
            PromptsText.DeleteMessage,
            PromptsText.DeleteConfirm)))
        {
            return;
        }

        string scope = selected.Record.Scope;
        bool wasEnabled = selected.IsEnabled;

        bool removed = await Session.TryDeleteAsync(selected.Key);

        Status = removed ? PromptsText.StatusDeleted : PromptsText.StatusDeleteFailed;

        Selected = null;

        await Session.ReloadAsync();

        if (removed && wasEnabled)
        {
            await Session.RestoreBuiltInAsync(scope);
        }

        Prompts.Refresh();
    }

    private bool CanDelete => Prompts.IsOwned && Selected is not null;
}
