using System.ComponentModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Dialogs;

namespace TY.Modules.Assistant.Skills;

public partial class PacksViewModel : ObservableObject
{
    private readonly IConfirm _confirm;

    private readonly ILogger<PacksViewModel> _logger;

    public PacksViewModel(
        SkillsSession session,
        IConfirm confirm,
        ILogger<PacksViewModel> logger)
    {
        Session = session;
        Packs = new SkillPaging(session);
        _confirm = confirm;
        _logger = logger;

        Packs.PropertyChanged += OnPacksChanged;
    }

    public SkillsSession Session { get; }

    public SkillPaging Packs { get; }

    public string Preview => Selected?.Plan.Instructions ?? string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Preview))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private SkillItem? _selected;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Load()
    {
        await Session.LoadAsync();

        Packs.RefreshIfStale();
    }

    [RelayCommand]
    private void Switch()
    {
        Selected = null;
        Status = string.Empty;

        Packs.IsOwned = !Packs.IsOwned;
    }

    private void OnPacksChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(SkillPaging.SelectedCategory))
        {
            Selected = null;
            Status = string.Empty;
        }
    }

    [RelayCommand]
    private async Task Toggle(SkillItem? item)
    {
        if (item is null || !item.IsBuiltIn)
        {
            return;
        }

        await Session.SaveStatesAsync();

        Status = SkillsText.StatusSaved;
    }

    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task Delete()
    {
        SkillItem? selected = Selected;

        if (selected is null || selected.IsBuiltIn)
        {
            return;
        }

        if (!_confirm.Ask(new ConfirmRequest(
            SkillsText.DeleteTitle,
            SkillsText.DeleteMessage,
            SkillsText.DeleteConfirm)))
        {
            return;
        }

        bool removed = await Session.TryDeleteAsync(selected.Key);

        Status = removed ? SkillsText.StatusDeleted : SkillsText.StatusDeleteFailed;

        Selected = null;

        await Session.ReloadAsync();

        Packs.Refresh();
    }

    private bool CanDelete => Packs.IsOwned && Selected is not null;
}
