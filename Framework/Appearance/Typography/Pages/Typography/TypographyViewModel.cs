using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.Appearance.Typography;

public partial class TypographyViewModel : ObservableObject
{
    private readonly TypographyService _service;

    private readonly TypographyOptionsStore _store;

    private readonly IStorageShell _shell;

    private readonly INotifier _notifier;

    private readonly ILogger<TypographyViewModel> _logger;

    private IReadOnlyList<FontChoice> _families = [];

    private IReadOnlyList<FontChoice> _monoFamilies = [];

    private TypographyOptions _saved;

    private bool _suspendPreview;

    public TypographyViewModel(
        TypographyService service,
        TypographyOptionsStore store,
        IStorageShell shell,
        INotifier notifier,
        ILogger<TypographyViewModel> logger)
    {
        _service = service;
        _store = store;
        _shell = shell;
        _notifier = notifier;
        _logger = logger;
        _saved = service.Stored;

        _family = _saved.Family;
        _monoFamily = _saved.MonoFamily;
        _size = _saved.Size;
        _weight = _saved.Weight;
        _scale = _saved.Scale;
    }

    public IReadOnlyList<Choice<double>> AvailableSizes => TypographyService.Sizes;

    public IReadOnlyList<Choice<double>> AvailableScales => TypographyService.Scales;

    public IReadOnlyList<Choice<TypographyWeight>> AvailableWeights => TypographyService.AvailableWeights;

    public string OptionsFilePath => _store.FilePath;

    [ObservableProperty]
    private IReadOnlyList<FontChoice> _visibleFamilies = [];

    [ObservableProperty]
    private IReadOnlyList<FontChoice> _visibleMonoFamilies = [];

    [ObservableProperty]
    private string _search = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _family;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _monoFamily;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private double _size;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private TypographyWeight _weight;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private double _scale;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Refresh()
    {
        if (_families.Count > 0)
        {
            return;
        }

        (IReadOnlyList<FontChoice> families, IReadOnlyList<FontChoice> mono) = await Task.Run(
            () => (TypographyService.AvailableFamilies(), TypographyService.AvailableMonoFamilies()));

        _families = families;
        _monoFamilies = mono;

        ApplySearch();
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        await _service.SaveAsync(Current());

        _saved = _service.Stored;
        SaveCommand.NotifyCanExecuteChanged();

        Status = FormText.StatusSaved;

        _notifier.Show(
            NotificationLevel.Success,
            TypographyText.NotifySavedTitle,
            string.IsNullOrWhiteSpace(_saved.Family)
                ? TypographyText.NotifySavedFollowingSystem(_saved.Size)
                : TypographyText.NotifySavedWithFamily(_saved.Family, _saved.Size));

        _logger.LogInformation("保存字体设置，字体 {Family}，字号 {Size}", _saved.Family, _saved.Size);
    }

    private bool CanSave()
    {
        return Family != _saved.Family
            || MonoFamily != _saved.MonoFamily
            || Size != _saved.Size
            || Weight != _saved.Weight
            || Scale != _saved.Scale;
    }

    [RelayCommand]
    private void Reset()
    {
        _suspendPreview = true;

        try
        {
            Family = TypographyOptions.SystemFamily;
            MonoFamily = TypographyOptions.BuiltInMonoFamily;
            Size = TypographyOptions.DefaultSize;
            Weight = TypographyWeight.Normal;
            Scale = TypographyOptions.DefaultScale;
        }
        finally
        {
            _suspendPreview = false;
        }

        _service.Apply(Current());

        Status = FormText.StatusReset;
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    partial void OnSearchChanged(string value)
    {
        ApplySearch();
    }

    partial void OnFamilyChanged(string value)
    {
        ApplyPreview();
    }

    partial void OnMonoFamilyChanged(string value)
    {
        ApplyPreview();
    }

    partial void OnSizeChanged(double value)
    {
        ApplyPreview();
    }

    partial void OnWeightChanged(TypographyWeight value)
    {
        ApplyPreview();
    }

    partial void OnScaleChanged(double value)
    {
        ApplyPreview();
    }

    private void ApplySearch()
    {
        string keyword = Search.Trim();

        VisibleFamilies = Filter(_families, Family, keyword);
        VisibleMonoFamilies = Filter(_monoFamilies, MonoFamily, keyword);
    }

    private static IReadOnlyList<FontChoice> Filter(IReadOnlyList<FontChoice> all, string keep, string keyword)
    {
        if (keyword.Length == 0)
        {
            return all;
        }

        List<FontChoice> matched = new(all.Count);

        foreach (FontChoice choice in all)
        {
            if (choice.Value == keep || choice.Name.Contains(keyword, StringComparison.CurrentCultureIgnoreCase))
            {
                matched.Add(choice);
            }
        }

        return matched;
    }

    private void ApplyPreview()
    {
        if (_suspendPreview)
        {
            return;
        }

        _service.Apply(Current());

        Status = CanSave() ? FormText.StatusUnsaved : string.Empty;
    }

    private TypographyOptions Current()
    {
        return new TypographyOptions
        {
            Family = Family,
            MonoFamily = MonoFamily,
            Size = Size,
            Weight = Weight,
            Scale = Scale
        };
    }
}
