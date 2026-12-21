using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Language;

public partial class LanguageViewModel : ObservableObject
{
    private readonly LanguageService _service;

    private readonly LanguageOptionsStore _store;

    private readonly IStorageShell _shell;

    private readonly IAppRestart _restart;

    private readonly INotifier _notifier;

    private string _savedTag;

    private RegionFormatSource _savedRegionFormat;

    public LanguageViewModel(
        LanguageService service,
        LanguageOptionsStore store,
        IStorageShell shell,
        IAppRestart restart,
        INotifier notifier)
    {
        _service = service;
        _store = store;
        _shell = shell;
        _restart = restart;
        _notifier = notifier;

        _savedTag = service.Stored;
        _savedRegionFormat = service.StoredRegionFormat;
        _selected = _savedTag;
        _regionFormat = _savedRegionFormat;
        _effective = LanguageText.EffectiveDescription(service.Effective.Label);
        _effectiveFormats = LanguageText.EffectiveFormats(service.EffectiveFormats.NativeName);
        _coverage = LanguageText.CoveragePending;
    }

    public IReadOnlyList<Choice<string>> AvailableLanguages { get; } =
    [
        new Choice<string>(FormText.FollowSystem, LanguageCatalog.FollowSystemTag),
        .. LanguageCatalog.All.Select(entry => new Choice<string>(entry.Label, entry.Tag))
    ];

    public IReadOnlyList<Choice<RegionFormatSource>> AvailableRegionFormats { get; } =
    [
        new Choice<RegionFormatSource>(LanguageText.RegionFollowLanguage, RegionFormatSource.FollowLanguage),
        new Choice<RegionFormatSource>(FormText.FollowSystem, RegionFormatSource.FollowSystem)
    ];

    public string OptionsFilePath => _store.FilePath;

    public bool CanRestart => _restart.CanRestart;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _selected;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private RegionFormatSource _regionFormat;

    [ObservableProperty]
    private string _effective;

    [ObservableProperty]
    private string _effectiveFormats;

    [ObservableProperty]
    private string _coverage;

    [ObservableProperty]
    private string _status = string.Empty;

    [RelayCommand]
    private async Task Refresh()
    {
        LanguageEntry entry = LanguageCatalog.Resolve(Selected);
        LanguageCoverage coverage = LanguageCoverages.Known(entry)
            ?? await Task.Run(() => LanguageCoverages.Of(entry));

        Coverage = Describe(coverage);
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task Save()
    {
        await _service.SaveAsync(Selected, RegionFormat);

        _savedTag = _service.Stored;
        _savedRegionFormat = _service.StoredRegionFormat;
        SaveCommand.NotifyCanExecuteChanged();

        Status = LanguageText.StatusRestart;

        _notifier.Show(
            NotificationLevel.Success,
            LanguageText.NotifySavedTitle,
            LanguageText.NotifySavedMessage(LanguageCatalog.Resolve(_savedTag).Label));
    }

    private bool CanSave()
    {
        return Selected != _savedTag || RegionFormat != _savedRegionFormat;
    }

    [RelayCommand]
    private void Reset()
    {
        Selected = LanguageCatalog.FollowSystemTag;
        RegionFormat = RegionFormatSource.FollowLanguage;
        Status = FormText.StatusReset;
    }

    [RelayCommand]
    private void RestartNow()
    {
        if (!_restart.CanRestart)
        {
            Status = LanguageText.StatusRestartFailed;

            return;
        }

        _restart.Request();
    }

    [RelayCommand]
    private async Task OpenConfigDirectory()
    {
        if (!await _shell.TryOpenDirectoryAsync(_store.DirectoryPath))
        {
            Status = FormText.OpenConfigDirectoryFailed;
        }
    }

    partial void OnSelectedChanged(string value)
    {
        Status = CanSave() ? LanguageText.StatusPending : string.Empty;

        RefreshCommand.Execute(null);
    }

    partial void OnRegionFormatChanged(RegionFormatSource value)
    {
        Status = CanSave() ? LanguageText.StatusPending : string.Empty;
    }

    private static string Describe(LanguageCoverage coverage)
    {
        return coverage.IsComplete
            ? LanguageText.CoverageComplete
            : LanguageText.CoveragePartial(coverage.Percent);
    }
}
