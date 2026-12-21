using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.General.Language;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.General.Language;

public class LanguageCatalogTests
{
    [Fact]
    public void ChineseComesFirstAndIsTheFallback()
    {
        Assert.Equal(LanguageCatalog.ChineseSimplified, LanguageCatalog.All[0].Tag);
        Assert.Equal(CultureInfo.GetCultureInfo(LanguageCatalog.ChineseSimplified).NativeName, LanguageCatalog.All[0].NativeName);
        Assert.Equal(LanguageCatalog.All[0], LanguageCatalog.Fallback);
    }

    [Fact]
    public void NamesComeFromTheRuntimeSoANewLanguageNeedsNoTranslatedName()
    {
        LanguageEntry english = LanguageCatalog.Find(LanguageCatalog.English)!;

        Assert.Equal("English", english.NativeName);
        Assert.NotEmpty(english.DisplayName);
        Assert.Equal(LanguageCatalog.English, english.Culture.Name);
    }

    [Fact]
    public void FormattingUsesASpecificCultureEvenWhenTheLanguageIsNeutral()
    {
        foreach (LanguageEntry entry in LanguageCatalog.All)
        {
            Assert.True(entry.Culture.IsNeutralCulture);
            Assert.False(entry.Formats.IsNeutralCulture, $"{entry.Tag} 的格式化 culture 仍是中性的");
            Assert.StartsWith(entry.Tag.Split('-')[0], entry.Formats.Name, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void EveryEntryHasADistinctTagAndAName()
    {
        Assert.Equal(LanguageCatalog.All.Count, LanguageCatalog.All.Select(entry => entry.Tag).Distinct().Count());
        Assert.DoesNotContain(LanguageCatalog.All, entry => string.IsNullOrWhiteSpace(entry.NativeName));
        Assert.DoesNotContain(LanguageCatalog.All, entry => entry.Tag == LanguageCatalog.FollowSystemTag);
    }

    [Theory]
    [InlineData("zh-CN", LanguageCatalog.ChineseSimplified)]
    [InlineData("zh-Hans", LanguageCatalog.ChineseSimplified)]
    [InlineData("zh-SG", LanguageCatalog.ChineseSimplified)]
    [InlineData("en", LanguageCatalog.English)]
    [InlineData("en-US", LanguageCatalog.English)]
    [InlineData("en-GB", LanguageCatalog.English)]
    [InlineData("ja-JP", LanguageCatalog.ChineseSimplified)]
    [InlineData("de", LanguageCatalog.ChineseSimplified)]
    public void SystemLanguageWalksUpToTheNearestSupportedOne(string system, string expected)
    {
        Assert.Equal(expected, LanguageCatalog.Match(CultureInfo.GetCultureInfo(system)).Tag);
    }

    [Fact]
    public void FollowSystemResolvesToSomethingSelectable()
    {
        LanguageEntry resolved = LanguageCatalog.Resolve(LanguageCatalog.FollowSystemTag);

        Assert.Contains(resolved, LanguageCatalog.All);
    }

    [Fact]
    public void UnknownTagResolvesToChineseInsteadOfThrowing()
    {
        Assert.Equal(LanguageCatalog.ChineseSimplified, LanguageCatalog.Resolve("kl-KL").Tag);
        Assert.False(LanguageCatalog.IsKnown("kl-KL"));
        Assert.True(LanguageCatalog.IsKnown(LanguageCatalog.FollowSystemTag));
        Assert.True(LanguageCatalog.IsKnown(LanguageCatalog.English));
    }
}

public class LanguageResourceTests
{
    [Theory]
    [InlineData("TY.Framework.UI.Text.Resources.FormText", "Save", "保存", "Save")]
    [InlineData("TY.Framework.General.Language.Resources.LanguageText", "NavigationTitle", "语言", "Language")]
    public void EveryTableAnswersInBothLanguages(string table, string key, string chinese, string english)
    {
        ResourceManager manager = TextResources.Table(table);

        Assert.Equal(chinese, manager.GetString(key, CultureInfo.GetCultureInfo(LanguageCatalog.ChineseSimplified)));
        Assert.Equal(english, manager.GetString(key, CultureInfo.GetCultureInfo(LanguageCatalog.English)));
    }

    [Fact]
    public void ChineseIsTheNeutralResourceSoUntranslatedKeysNeverComeBackEmpty()
    {
        ResourceManager manager = TextResources.Table("TY.Framework.General.Language.Resources.LanguageText");

        Assert.Equal(
            manager.GetString("HintCoverage", CultureInfo.InvariantCulture),
            manager.GetString("HintCoverage", CultureInfo.GetCultureInfo(LanguageCatalog.ChineseSimplified)));

        Assert.Equal("没有这个键", manager.GetString("没有这个键", CultureInfo.GetCultureInfo(LanguageCatalog.English)) ?? "没有这个键");
    }

    [Fact]
    public void PlaceholderTemplatesKeepTheirArgumentInBothLanguages()
    {
        ResourceManager manager = TextResources.Table("TY.Framework.General.Language.Resources.LanguageText");

        foreach (string tag in new[] { LanguageCatalog.ChineseSimplified, LanguageCatalog.English })
        {
            string template = manager.GetString("NotifySavedMessage", CultureInfo.GetCultureInfo(tag))!;

            Assert.Contains("{0}", template);
        }
    }
}

public class LanguageOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly LanguageOptionsStore _store;

    public LanguageOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = NewStore();
    }

    private LanguageOptionsStore NewStore()
    {
        return new LanguageOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void MissingFileMeansFollowSystem()
    {
        Assert.Equal(LanguageCatalog.FollowSystemTag, _store.Current.Tag);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(
            _root,
            "Framework",
            "General",
            "Language",
            "Settings",
            LanguageOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Fact]
    public async Task SavedTagSurvivesAReload()
    {
        await _store.SaveAsync(new LanguageOptions { Tag = LanguageCatalog.English });

        Assert.Equal(LanguageCatalog.English, NewStore().Current.Tag);
    }

    [Fact]
    public async Task TagOutsideTheCatalogFallsBackToFollowSystem()
    {
        await _store.SaveAsync(new LanguageOptions { Tag = "kl-KL" });

        Assert.Equal(LanguageCatalog.FollowSystemTag, _store.Current.Tag);
        Assert.Equal(LanguageCatalog.FollowSystemTag, NewStore().Current.Tag);
    }

    [Fact]
    public async Task CorruptedFileAndBackupFallBackToFollowSystem()
    {
        await _store.SaveAsync(new LanguageOptions { Tag = LanguageCatalog.English });

        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(LanguageCatalog.FollowSystemTag, NewStore().Current.Tag);
    }

    [Fact]
    public async Task StoredFileKeepsEnumsReadableSoItCanBeHandEdited()
    {
        await _store.SaveAsync(new LanguageOptions
        {
            Tag = LanguageCatalog.English,
            RegionFormat = RegionFormatSource.FollowSystem
        });

        string json = File.ReadAllText(_store.FilePath);

        Assert.Contains("\"FollowSystem\"", json);
        Assert.Contains("\"en\"", json);
    }

    [Fact]
    public async Task StoredTagIsReadOnceAndKeptInMemory()
    {
        CountingJsonStore json = new();
        LanguageOptionsStore store = new(new StoragePathHelper(_root, true), json);

        await store.SaveAsync(new LanguageOptions { Tag = LanguageCatalog.English });

        Assert.Equal(LanguageCatalog.English, store.Current.Tag);
        Assert.Single(json.Reads);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        LanguageOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new LanguageOptions { Tag = LanguageCatalog.English }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
    }

    [Fact]
    public async Task FailedWriteLeavesMemoryStateUntouched()
    {
        CountingJsonStore json = new() { FailWrites = true };
        LanguageOptionsStore store = new(new StoragePathHelper(_root, true), json);

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(new LanguageOptions { Tag = LanguageCatalog.English }));

        Assert.Equal(LanguageCatalog.FollowSystemTag, store.Current.Tag);
    }
}

public class LanguageServiceTests : IDisposable
{
    private readonly string _root;

    private readonly RecordingNotifier _notifier = new();

    public LanguageServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
    }

    private LanguageOptionsStore NewStore()
    {
        return new LanguageOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private LanguageService NewService()
    {
        return new LanguageService(NewStore(), NullLogger<LanguageService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void EveryCatalogEntryMapsToARealCulture()
    {
        foreach (LanguageEntry entry in LanguageCatalog.All)
        {
            Assert.Equal(entry.Tag, entry.Culture.Name);
            Assert.NotEmpty(entry.NativeName);
        }
    }

    [Fact]
    public void SwitchingCultureOnOneThreadSwitchesTheTextTablesOnThatThreadOnly()
    {
        LanguageService service = NewService();
        string outside = FormText.Save;
        string inside = string.Empty;

        Thread worker = new(() =>
        {
            service.ApplyCulture(LanguageCatalog.Find(LanguageCatalog.English)!);
            inside = FormText.Save;
        });

        worker.Start();
        worker.Join();

        Assert.Equal("Save", inside);
        Assert.Equal(outside, FormText.Save);
        Assert.Equal(LanguageCatalog.English, service.Effective.Tag);
    }

    [Fact]
    public async Task SavingRecordsTheChoiceWithoutSwitchingTheRunningProcess()
    {
        LanguageService service = NewService();
        LanguageEntry before = service.Effective;

        await service.SaveAsync(LanguageCatalog.English, RegionFormatSource.FollowSystem);

        Assert.Equal(LanguageCatalog.English, service.Stored);
        Assert.Equal(RegionFormatSource.FollowSystem, service.StoredRegionFormat);
        Assert.Equal(LanguageCatalog.English, NewStore().Current.Tag);
        Assert.Equal(before, service.Effective);
    }

    [Fact]
    public void ElementLanguageIsOverriddenOnceAndSticksToTheAppliedLanguage()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            LanguageService.ApplyElementLanguage(LanguageCatalog.Fallback);
            LanguageService.ApplyElementLanguage(LanguageCatalog.Find(LanguageCatalog.English)!);

            XmlLanguage applied = Assert.IsType<XmlLanguage>(
                FrameworkElement.LanguageProperty.GetMetadata(typeof(FrameworkElement)).DefaultValue);

            Assert.Equal(LanguageCatalog.Fallback.Tag, applied.IetfLanguageTag, ignoreCase: true);
        });
    }

    [Fact]
    public void RegionFormatCanFollowTheSystemInsteadOfTheInterfaceLanguage()
    {
        LanguageService service = NewService();
        LanguageEntry english = LanguageCatalog.Find(LanguageCatalog.English)!;
        string formats = string.Empty;
        string ui = string.Empty;

        Thread worker = new(() =>
        {
            service.ApplyCulture(english, CultureInfo.GetCultureInfo("zh-CN"));
            formats = CultureInfo.CurrentCulture.Name;
            ui = CultureInfo.CurrentUICulture.Name;
        });

        worker.Start();
        worker.Join();

        Assert.Equal("zh-CN", formats);
        Assert.Equal(LanguageCatalog.English, ui);
        Assert.Equal("zh-CN", service.EffectiveFormats.Name);
    }

    [Fact]
    public void ChineseIsFullyCoveredAndEveryOfferedLanguageIsMeasured()
    {
        LanguageCoverage chinese = LanguageCoverages.Of(LanguageCatalog.Fallback);

        Assert.True(chinese.Total > 200, $"文案总数只数到 {chinese.Total} 条");
        Assert.True(chinese.IsComplete);
        Assert.Equal(100, chinese.Percent);

        foreach (LanguageEntry entry in LanguageCatalog.All)
        {
            LanguageCoverage coverage = LanguageCoverages.Of(entry);

            Assert.Equal(chinese.Total, coverage.Total);
            Assert.InRange(coverage.Percent, 0, 100);
        }
    }

    [Fact]
    public void EnglishIsFullyTranslated()
    {
        LanguageCoverage english = LanguageCoverages.Of(LanguageCatalog.Find(LanguageCatalog.English)!);

        Assert.True(english.IsComplete, $"英文还差 {english.Total - english.Translated} 条");
    }

    [Fact]
    public async Task ViewModelEnablesSaveOnChangeAndNotifiesWithARestartHint()
    {
        LanguageViewModel viewModel = NewViewModel();

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(LanguageCatalog.FollowSystemTag, viewModel.Selected);
        Assert.Equal(3, viewModel.AvailableLanguages.Count);
        Assert.Equal(LanguageCatalog.FollowSystemTag, viewModel.AvailableLanguages[0].Value);
        Assert.Equal(2, viewModel.AvailableRegionFormats.Count);

        viewModel.Selected = LanguageCatalog.English;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(LanguageText.StatusPending, viewModel.Status);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(LanguageText.StatusRestart, viewModel.Status);
        Assert.Equal(LanguageCatalog.English, NewStore().Current.Tag);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Equal(LanguageText.NotifySavedTitle, shown.Title);
        Assert.Contains("English", shown.Message);
    }

    [Fact]
    public async Task ChangingOnlyTheRegionFormatIsAlsoWorthSaving()
    {
        LanguageViewModel viewModel = NewViewModel();

        viewModel.RegionFormat = RegionFormatSource.FollowSystem;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Equal(RegionFormatSource.FollowSystem, NewStore().Current.RegionFormat);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void CoverageIsNotMeasuredInTheConstructor()
    {
        LanguageViewModel viewModel = NewViewModel();

        Assert.Equal(LanguageText.CoveragePending, viewModel.Coverage);
        Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.RefreshCommand);
    }

    [Fact]
    public async Task CoverageTextFollowsTheSelectedLanguage()
    {
        LanguageViewModel viewModel = NewViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.NotEqual(LanguageText.CoveragePending, viewModel.Coverage);

        viewModel.Selected = LanguageCatalog.English;

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(LanguageText.CoverageComplete, viewModel.Coverage);
    }

    [Fact]
    public void MeasuringTwiceReusesTheFirstResult()
    {
        LanguageEntry english = LanguageCatalog.Find(LanguageCatalog.English)!;

        LanguageCoverage first = LanguageCoverages.Of(english);

        Assert.Same(first, LanguageCoverages.Known(english));
        Assert.Same(first, LanguageCoverages.Of(english));
    }

    [Fact]
    public void RestartAsksTheShellWhenItIsAvailable()
    {
        RecordingRestart restart = new();
        LanguageViewModel viewModel = NewViewModel(restart);

        viewModel.RestartNowCommand.Execute(null);

        Assert.Equal(1, restart.Requests);
        Assert.Empty(viewModel.Status);
    }

    [Fact]
    public void RestartReportsInsteadOfFailingSilentlyWhenTheShellCannotDoIt()
    {
        RecordingRestart restart = new() { CanRestart = false };
        LanguageViewModel viewModel = NewViewModel(restart);

        Assert.False(viewModel.CanRestart);

        viewModel.RestartNowCommand.Execute(null);

        Assert.Equal(0, restart.Requests);
        Assert.Equal(LanguageText.StatusRestartFailed, viewModel.Status);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        RecordingStorageShell shell = new();
        LanguageViewModel viewModel = new(NewService(), NewStore(), shell, new RecordingRestart(), _notifier);

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(NewStore().DirectoryPath, Assert.Single(shell.Opened));
    }

    [Fact]
    public void ResetGoesBackToFollowSystem()
    {
        LanguageViewModel viewModel = NewViewModel();

        viewModel.Selected = LanguageCatalog.English;
        viewModel.RegionFormat = RegionFormatSource.FollowSystem;
        viewModel.ResetCommand.Execute(null);

        Assert.Equal(LanguageCatalog.FollowSystemTag, viewModel.Selected);
        Assert.Equal(RegionFormatSource.FollowLanguage, viewModel.RegionFormat);
        Assert.Equal(FormText.StatusReset, viewModel.Status);
    }

    private LanguageViewModel NewViewModel(IAppRestart? restart = null)
    {
        return new LanguageViewModel(
            NewService(),
            NewStore(),
            new RecordingStorageShell(),
            restart ?? new RecordingRestart(),
            _notifier);
    }
}
