using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.Appearance.Themes;

public partial class ThemesViewModel : ObservableObject
{
    private readonly ThemeService _service;

    private readonly ThemeOptionsStore _store;

    private readonly IStorageShell _shell;

    private readonly INotifier _notifier;

    private string _saved;

    public ThemesViewModel(ThemeService service, ThemeOptionsStore store, IStorageShell shell, INotifier notifier)
    {
        _service = service;
        _store = store;
        _shell = shell;
        _notifier = notifier;

        _saved = service.Stored;
        _selected = service.Selected;
        _effective = DescribeEffective();
        _swatches = service.Effective.CreateSwatches();
        _availableThemes = BuildChoices();
        _customPalettes = [.. service.Custom];
        _newBaseId = ThemePalettes.LightId;
    }

    public IReadOnlyList<Choice<string>> BasePalettes { get; } = ThemePalettes.BuiltIn
        .Select(palette => new Choice<string>(palette.Name, palette.Id))
        .ToList();

    public string OptionsFilePath => _store.FilePath;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _selected;

    [ObservableProperty]
    private string _effective;

    [ObservableProperty]
    private IReadOnlyList<ThemeSwatch> _swatches;

    [ObservableProperty]
    private IReadOnlyList<Choice<string>> _availableThemes;

    [ObservableProperty]
    private IReadOnlyList<CustomPalette> _customPalettes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewPaletteValidation))]
    [NotifyCanExecuteChangedFor(nameof(AddCustomCommand))]
    private string _newName = string.Empty;

    [ObservableProperty]
    private string _newBaseId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewPaletteValidation))]
    [NotifyCanExecuteChangedFor(nameof(AddCustomCommand))]
    private string _newAccent = "#FF3B82F6";

    [ObservableProperty]
    private string _status = string.Empty;

    public string? NewPaletteValidation
    {
        get
        {
            if (string.IsNullOrWhiteSpace(NewName))
            {
                return ThemesText.ValidationNameEmpty;
            }

            return ThemeColor.IsValid(NewAccent) ? null : ThemesText.ValidationAccent;
        }
    }

    partial void OnSelectedChanged(string value)
    {
        _service.Apply(value);

        Effective = DescribeEffective();
        Swatches = _service.Effective.CreateSwatches();
        Status = FormText.StatusUnsaved;
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        await _service.SaveAsync(Selected);

        _saved = Selected;
        SaveCommand.NotifyCanExecuteChanged();

        Status = FormText.StatusSaved;
        _notifier.Show(NotificationLevel.Success, ThemesText.NotifySavedTitle, ThemesText.NotifySavedMessage(_service.Effective.Name));
    }

    private bool CanSave()
    {
        return Selected != _saved;
    }

    [RelayCommand]
    private void Reset()
    {
        Selected = ThemeOptions.DefaultThemeId;
        Status = FormText.StatusReset;
    }

    [RelayCommand(CanExecute = nameof(CanAddCustom))]
    private async Task AddCustom()
    {
        CustomPalette created = await _service.AddCustomAsync(NewName.Trim(), NewBaseId, ThemeColor.Normalize(NewAccent));

        RefreshPalettes();
        NewName = string.Empty;
        Selected = created.Id;
        Status = ThemesText.StatusAdded(created.Name);
        _notifier.Show(NotificationLevel.Success, ThemesText.NotifyAddedTitle, ThemesText.NotifyAddedMessage(created.Name));
    }

    private bool CanAddCustom()
    {
        return NewPaletteValidation is null;
    }

    [RelayCommand]
    private async Task RemoveCustom(CustomPalette palette)
    {
        await _service.RemoveCustomAsync(palette.Id);

        RefreshPalettes();
        Selected = _service.Selected;
        Effective = DescribeEffective();
        Swatches = _service.Effective.CreateSwatches();
        Status = ThemesText.StatusRemoved(palette.Name);
        _notifier.Show(NotificationLevel.Warning, ThemesText.NotifyRemovedTitle, ThemesText.NotifyRemovedMessage(palette.Name));
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    private void RefreshPalettes()
    {
        AvailableThemes = BuildChoices();
        CustomPalettes = [.. _service.Custom];
    }

    private IReadOnlyList<Choice<string>> BuildChoices()
    {
        return
        [
            new Choice<string>(FormText.FollowSystem, ThemePalettes.FollowSystemId),
            .. _service.Available.Select(palette => new Choice<string>(palette.Name, palette.Id))
        ];
    }

    private string DescribeEffective()
    {
        return ThemesText.EffectiveDescription(_service.Effective.Name);
    }
}
