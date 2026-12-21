using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Controls;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using Xunit;

namespace TY.Tests.Framework.Appearance.Typography;

public class TypographyScaleTests
{
    [Fact]
    public void StepsAreUniqueAndOrderedFromSmallToLarge()
    {
        double[] offsets = TypographyScale.Steps.Select(step => step.Offset).ToArray();

        Assert.Equal(offsets.OrderBy(offset => offset), offsets);
        Assert.Equal(TypographyScale.Steps.Count, TypographyScale.Steps.Select(step => step.Key).Distinct().Count());
    }

    [Fact]
    public void BaseStepCarriesNoOffsetSoItEqualsTheChosenSize()
    {
        TypographyStep baseStep = Assert.Single(TypographyScale.Steps, step => step.Key == TypographyScale.BaseKey);

        Assert.Equal(0, baseStep.Offset);
        Assert.Equal(
            TypographyOptions.DefaultSize,
            TypographyScale.CreateResources(new TypographyOptions())[TypographyScale.BaseKey]);
    }

    [Fact]
    public void ResourcesCoverEveryStepPlusFamiliesWeightAndScale()
    {
        ResourceDictionary resources = TypographyScale.CreateResources(new TypographyOptions { Size = 14 });

        Assert.Equal(TypographyScale.Steps.Count + 5, resources.Count);

        foreach (TypographyStep step in TypographyScale.Steps)
        {
            Assert.Equal(14 + step.Offset, Assert.IsType<double>(resources[step.Key]));
        }

        Assert.IsType<FontFamily>(resources[TypographyScale.FamilyKey]);
        Assert.IsType<FontFamily>(resources[TypographyScale.MonoFamilyKey]);
        Assert.IsType<FontWeight>(resources[TypographyScale.WeightKey]);
        Assert.Equal(TypographyOptions.DefaultScale, Assert.IsType<double>(resources[TypographyScale.ScaleKey]));
        Assert.Equal(
            System.Math.Round(14 * TypographyScale.LineHeightRatio, 1),
            Assert.IsType<double>(resources[TypographyScale.LineHeightKey]));
    }

    [Fact]
    public void SmallestStepStaysReadableAtTheSmallestSize()
    {
        ResourceDictionary resources = TypographyScale.CreateResources(
            new TypographyOptions { Size = TypographyOptions.MinimumSize });

        foreach (TypographyStep step in TypographyScale.Steps)
        {
            Assert.True((double)resources[step.Key] >= 8, $"{step.Key} 缩到了 {resources[step.Key]}");
        }
    }

    [Fact]
    public void EmptyFamilyFallsBackToTheDefaultFamily()
    {
        Assert.Equal(TypographyScale.DefaultFamily, TypographyScale.Resolve(TypographyOptions.SystemFamily).Source);
        Assert.Equal(TypographyScale.DefaultFamily, TypographyScale.Resolve("   ").Source);
    }

    [Fact]
    public void ChosenFamilyIsUsedAsGiven()
    {
        Assert.Equal("宋体", TypographyScale.Resolve("宋体").Source);
    }

    [Fact]
    public void MonoFamilyIgnoresTheChosenFamilySoPathsAndLogsStayAligned()
    {
        ResourceDictionary resources = TypographyScale.CreateResources(new TypographyOptions { Family = "宋体" });

        Assert.Equal(TypographyScale.MonoFamily, ((FontFamily)resources[TypographyScale.MonoFamilyKey]).Source);
    }
}

public class TypographyOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly TypographyOptionsStore _store;

    public TypographyOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = NewStore();
    }

    private TypographyOptionsStore NewStore()
    {
        return new TypographyOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void MissingFileFallsBackToSystemFontAtTheDefaultSize()
    {
        Assert.Equal(TypographyOptions.SystemFamily, _store.Current.Family);
        Assert.Equal(TypographyOptions.DefaultSize, _store.Current.Size);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(
            _root,
            "Framework",
            "Appearance",
            "Typography",
            "Settings",
            TypographyOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Theory]
    [InlineData(0, TypographyOptions.MinimumSize)]
    [InlineData(-4, TypographyOptions.MinimumSize)]
    [InlineData(999, TypographyOptions.MaximumSize)]
    [InlineData(12.4, 12)]
    [InlineData(12.5, 13)]
    public void SizeIsClampedAndRoundedOntoAnOfferedChoice(double stored, double expected)
    {
        double normalized = new TypographyOptions { Size = stored }.Normalized().Size;

        Assert.Equal(expected, normalized);
        Assert.Contains(normalized, TypographyService.Sizes.Select(choice => choice.Value));
    }

    [Fact]
    public async Task SavedOptionsSurviveAReload()
    {
        await _store.SaveAsync(new TypographyOptions { Family = "宋体", Size = 17 });

        TypographyOptions reloaded = NewStore().Current;

        Assert.Equal("宋体", reloaded.Family);
        Assert.Equal(17, reloaded.Size);
    }

    [Fact]
    public async Task CorruptedFileAndBackupFallBackToDefault()
    {
        await _store.SaveAsync(new TypographyOptions { Family = "宋体", Size = 18 });

        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(TypographyOptions.DefaultSize, NewStore().Current.Size);
        Assert.Equal(TypographyOptions.SystemFamily, NewStore().Current.Family);
    }

    [Fact]
    public async Task StoredFileKeepsEnumsReadableSoItCanBeHandEdited()
    {
        await _store.SaveAsync(new TypographyOptions { Weight = TypographyWeight.SemiBold, MonoFamily = "Consolas" });

        string json = File.ReadAllText(_store.FilePath);

        Assert.Contains("\"SemiBold\"", json);
        Assert.Contains("\"Consolas\"", json);
    }

    [Fact]
    public async Task StoredOptionsAreReadOnceAndKeptInMemory()
    {
        CountingJsonStore json = new();
        TypographyOptionsStore store = new(new StoragePathHelper(_root, true), json);

        await store.SaveAsync(new TypographyOptions { Size = 16 });

        Assert.Equal(16, store.Current.Size);
        Assert.Single(json.Reads);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        TypographyOptionsStore store = new(new StoragePathHelper(_root, true), json);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(store.SaveAsync(new TypographyOptions { Size = 15 }));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
    }

    [Fact]
    public async Task FailedWriteLeavesMemoryStateUntouched()
    {
        CountingJsonStore json = new() { FailWrites = true };
        TypographyOptionsStore store = new(new StoragePathHelper(_root, true), json);

        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(new TypographyOptions { Size = 19 }));

        Assert.Equal(TypographyOptions.DefaultSize, store.Current.Size);
    }
}

public class TypographyServiceTests : IDisposable
{
    private readonly string _root;

    public TypographyServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
    }

    private TypographyService NewService()
    {
        return new TypographyService(
            new TypographyOptionsStore(new StoragePathHelper(_root, true), new JsonStore()),
            NullLogger<TypographyService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void OfferedSizesCoverTheWholeRangeInWholeNumbers()
    {
        double[] values = TypographyService.Sizes.Select(choice => choice.Value).ToArray();

        Assert.Equal(TypographyOptions.MaximumSize - TypographyOptions.MinimumSize + 1, values.Length);
        Assert.Equal(TypographyOptions.MinimumSize, values[0]);
        Assert.Equal(TypographyOptions.MaximumSize, values[^1]);
        Assert.Contains(TypographyOptions.DefaultSize, values);

        foreach (double value in values)
        {
            Assert.Equal(value, new TypographyOptions { Size = value }.Normalized().Size);
        }
    }

    [Fact]
    public void FamilyChoicesStartWithFollowSystemAndCarryNoDuplicates()
    {
        IReadOnlyList<FontChoice> families = TypographyService.AvailableFamilies();

        Assert.Equal(TypographyOptions.SystemFamily, families[0].Value);
        Assert.Equal(FormText.FollowSystem, families[0].Name);
        Assert.True(families.Count > 1, "系统里一个字体都没枚举到");
        Assert.Equal(families.Count, families.Select(choice => choice.Value).Distinct().Count());
        Assert.DoesNotContain(families.Skip(1), choice => string.IsNullOrWhiteSpace(choice.Name));
        Assert.DoesNotContain(families, choice => choice.Preview is null);
    }

    [Fact]
    public void MonoChoicesStartWithTheBuiltInChainAndReuseTheSameFontList()
    {
        IReadOnlyList<FontChoice> mono = TypographyService.AvailableMonoFamilies();
        IReadOnlyList<FontChoice> families = TypographyService.AvailableFamilies();

        Assert.Equal(TypographyOptions.BuiltInMonoFamily, mono[0].Value);
        Assert.Equal(TypographyText.MonoBuiltIn, mono[0].Name);
        Assert.Equal(TypographyScale.MonoFamily, mono[0].Preview.Source);
        Assert.Equal(families.Count, mono.Count);
        Assert.Equal(
            families.Skip(1).Select(choice => choice.Value),
            mono.Skip(1).Select(choice => choice.Value));
    }

    [Fact]
    public void TheSystemFontListIsEnumeratedOnceAndSharedByBothPickers()
    {
        IReadOnlyList<FontChoice> families = TypographyService.AvailableFamilies();
        IReadOnlyList<FontChoice> mono = TypographyService.AvailableMonoFamilies();
        IReadOnlyList<FontChoice> again = TypographyService.AvailableFamilies();

        Assert.True(families.Count > 1, "系统里一个字体都没枚举到");

        for (int index = 1; index < families.Count; index++)
        {
            Assert.Same(families[index], mono[index]);
            Assert.Same(families[index], again[index]);
        }
    }

    [Fact]
    public void OfferedScalesCoverTheWholeRangeInFivePercentSteps()
    {
        double[] values = TypographyService.Scales.Select(choice => choice.Value).ToArray();

        Assert.Equal(TypographyOptions.MinimumScale, values[0]);
        Assert.Equal(TypographyOptions.MaximumScale, values[^1]);
        Assert.Contains(TypographyOptions.DefaultScale, values);

        foreach (double value in values)
        {
            Assert.Equal(value, new TypographyOptions { Scale = value }.Normalized().Scale, 3);
        }
    }

    [Fact]
    public void EveryWeightIsOfferedAndMapsToARealFontWeight()
    {
        Assert.Equal(TypographyScale.Weights.Count, TypographyService.AvailableWeights.Count);

        foreach (Choice<TypographyWeight> choice in TypographyService.AvailableWeights)
        {
            Assert.NotEmpty(choice.Name);
            Assert.Equal(
                TypographyScale.Weights.Single(option => option.Weight == choice.Value).Value,
                TypographyScale.ResolveWeight(choice.Value));
        }
    }

    [Fact]
    public void MergeKeepsOneDictionaryEvenWhenOtherLayersEditTheCollection()
    {
        TypographyService service = NewService();
        Collection<ResourceDictionary> merged = [new ResourceDictionary()];

        service.Merge(merged, new TypographyOptions { Size = 15 });

        Assert.Equal(2, merged.Count);
        Assert.Equal(15d, merged[^1][TypographyScale.BaseKey]);

        merged[0] = new ResourceDictionary();
        service.Merge(merged, new TypographyOptions { Size = 16 });

        Assert.Equal(2, merged.Count);
        Assert.Equal(16d, merged[^1][TypographyScale.BaseKey]);

        merged.Insert(0, new ResourceDictionary());
        service.Merge(merged, new TypographyOptions { Size = 17 });

        Assert.Equal(3, merged.Count);
        Assert.Equal(17d, merged[^1][TypographyScale.BaseKey]);
    }

    [Fact]
    public void ApplyingWithoutAnApplicationIsSkippedInsteadOfThrowing()
    {
        NewService().ApplyStored();
    }
}

public class TypographyViewModelTests : IDisposable
{
    private readonly string _root;

    private readonly RecordingNotifier _notifier = new();

    public TypographyViewModelTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
    }

    private TypographyOptionsStore NewStore()
    {
        return new TypographyOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private TypographyViewModel NewViewModel()
    {
        return new TypographyViewModel(
            new TypographyService(NewStore(), NullLogger<TypographyService>.Instance),
            NewStore(),
            new RecordingStorageShell(),
            _notifier,
            NullLogger<TypographyViewModel>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void OpensOnTheStoredValuesWithNothingToSave()
    {
        TypographyViewModel viewModel = NewViewModel();

        Assert.Equal(TypographyOptions.SystemFamily, viewModel.Family);
        Assert.Equal(TypographyOptions.DefaultSize, viewModel.Size);
        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Empty(viewModel.Status);
    }

    [Fact]
    public async Task SaveBecomesAvailableOnChangeAndPersistsTheChoice()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Size = 16;

        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(FormText.StatusSaved, viewModel.Status);
        Assert.Equal(16, NewStore().Current.Size);
    }

    [Fact]
    public async Task SavingNotifiesWithTheFontAndSize()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Family = "宋体";
        viewModel.Size = 18;

        await viewModel.SaveCommand.ExecuteAsync(null);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Equal(TypographyText.NotifySavedTitle, shown.Title);
        Assert.Contains("宋体", shown.Message);
        Assert.Contains(TypographyText.SizeChoice(18), shown.Message);
    }

    [Fact]
    public async Task SystemFontIsDescribedInsteadOfShowingAnEmptyName()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Size = 14;

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.Contains(FormText.FollowSystem, Assert.Single(_notifier.Shown).Message);
    }

    [Fact]
    public async Task ResetGoesBackToTheDefaultsAndStaysUnsaved()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Family = "宋体";
        viewModel.Size = 20;

        await viewModel.SaveCommand.ExecuteAsync(null);

        viewModel.ResetCommand.Execute(null);

        Assert.Equal(TypographyOptions.SystemFamily, viewModel.Family);
        Assert.Equal(TypographyOptions.DefaultSize, viewModel.Size);
        Assert.Equal(FormText.StatusReset, viewModel.Status);
        Assert.True(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(20, NewStore().Current.Size);
    }

    [Fact]
    public async Task ResetAppliesEveryDefaultInOnePassInsteadOfOncePerField()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Family = "宋体";
        viewModel.MonoFamily = "Consolas";
        viewModel.Size = 20;
        viewModel.Weight = TypographyWeight.SemiBold;
        viewModel.Scale = 1.25;

        await viewModel.SaveCommand.ExecuteAsync(null);

        List<string> reported = [];

        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TypographyViewModel.Status))
            {
                reported.Add(viewModel.Status);
            }
        };

        viewModel.ResetCommand.Execute(null);

        Assert.Equal([FormText.StatusReset], reported);
    }

    [Fact]
    public async Task BlankSearchKeepsTheWholeListAndMatchingIgnoresCase()
    {
        TypographyViewModel viewModel = NewViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        IReadOnlyList<FontChoice> all = viewModel.VisibleFamilies;

        viewModel.Search = "   ";

        Assert.Same(all, viewModel.VisibleFamilies);

        viewModel.Search = "consolas";

        Assert.Contains(viewModel.VisibleFamilies, choice => choice.Name == "Consolas");
    }

    [Fact]
    public void GoingBackToTheSavedValueClearsTheUnsavedHint()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.Size = 16;
        viewModel.Size = TypographyOptions.DefaultSize;

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Empty(viewModel.Status);
    }

    [Fact]
    public async Task FontListsAreEnumeratedOnlyOnceAndSearchNarrowsThem()
    {
        TypographyViewModel viewModel = NewViewModel();

        await viewModel.RefreshCommand.ExecuteAsync(null);

        IReadOnlyList<FontChoice> first = viewModel.VisibleFamilies;

        Assert.NotEmpty(first);
        Assert.Equal(TypographyOptions.SystemFamily, first[0].Value);
        Assert.NotEmpty(viewModel.VisibleMonoFamilies);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.Same(first, viewModel.VisibleFamilies);

        viewModel.Search = "宋";

        Assert.True(viewModel.VisibleFamilies.Count < first.Count, "搜索没有把列表变短");
        Assert.Contains(viewModel.VisibleFamilies, choice => choice.Value == viewModel.Family);
        Assert.DoesNotContain(
            viewModel.VisibleFamilies.Where(choice => choice.Value != viewModel.Family),
            choice => !choice.Name.Contains('宋'));

        viewModel.Search = string.Empty;

        Assert.Equal(first.Count, viewModel.VisibleFamilies.Count);
    }

    [Fact]
    public async Task MonoWeightAndScaleAreSavedAndLandInTheResources()
    {
        TypographyViewModel viewModel = NewViewModel();

        viewModel.MonoFamily = "Consolas";
        viewModel.Weight = TypographyWeight.SemiBold;
        viewModel.Scale = 1.25;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        TypographyOptions reloaded = NewStore().Current;

        Assert.Equal("Consolas", reloaded.MonoFamily);
        Assert.Equal(TypographyWeight.SemiBold, reloaded.Weight);
        Assert.Equal(1.25, reloaded.Scale, 3);

        ResourceDictionary resources = TypographyScale.CreateResources(reloaded);

        Assert.Equal("Consolas", ((FontFamily)resources[TypographyScale.MonoFamilyKey]).Source);
        Assert.Equal(FontWeights.SemiBold, resources[TypographyScale.WeightKey]);
        Assert.Equal(1.25, (double)resources[TypographyScale.ScaleKey], 3);
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        RecordingStorageShell shell = new();
        TypographyViewModel viewModel = new(
            new TypographyService(NewStore(), NullLogger<TypographyService>.Instance),
            NewStore(),
            shell,
            _notifier,
            NullLogger<TypographyViewModel>.Instance);

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(NewStore().DirectoryPath, Assert.Single(shell.Opened));
    }
}
