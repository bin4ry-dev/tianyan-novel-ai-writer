using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.Common.Helpers.Storage;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.Appearance.Themes;

public class ThemePaletteTests
{
    [Fact]
    public void EveryPaletteDefinesTheSameKeys()
    {
        string[] expected = ThemePalettes.BuiltIn[0].Colors.Keys.OrderBy(key => key).ToArray();

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            Assert.Equal(expected, palette.Colors.Keys.OrderBy(key => key).ToArray());
        }
    }

    [Fact]
    public void FivePalettesAreShipped()
    {
        string[] names = ThemePalettes.BuiltIn.Select(palette => palette.Name).ToArray();

        Assert.Equal(5, names.Length);
        Assert.Contains(ThemesText.PaletteLight, names);
        Assert.Contains(ThemesText.PaletteDark, names);
        Assert.Contains(ThemesText.PaletteSepia, names);
        Assert.Contains(ThemesText.PaletteViolet, names);
        Assert.Contains(ThemesText.PaletteWarmOrange, names);
        Assert.DoesNotContain("极简浅色", names);
    }

    [Fact]
    public void LightPaletteIsTheDefaultTarget()
    {
        Assert.Equal(ThemePalettes.LightId, ThemePalettes.BuiltIn[0].Id);
        Assert.Equal(ThemePalettes.LightId, ThemeOptions.DefaultThemeId);
    }

    [Fact]
    public void OnlyDarkPaletteIsMarkedDark()
    {
        Assert.True(ThemePalettes.Find(ThemePalettes.DarkId).IsDark);

        foreach (ThemePalette palette in ThemePalettes.BuiltIn.Where(item => item.Id != ThemePalettes.DarkId))
        {
            Assert.False(palette.IsDark);
        }
    }

    [Fact]
    public void EveryPaletteColorParsesIntoFrozenBrush()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            foreach (string key in palette.Colors.Keys)
            {
                SolidColorBrush brush = Assert.IsType<SolidColorBrush>(resources[key]);
                Assert.True(brush.IsFrozen);
            }
        }
    }

    [Fact]
    public void ResourcesIncludeTheDerivedBackgroundGradient()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();
            LinearGradientBrush gradient = Assert.IsType<LinearGradientBrush>(resources[ThemeGradients.BackgroundKey]);

            Assert.Equal(3, gradient.GradientStops.Count);
            Assert.True(gradient.IsFrozen);
            Assert.NotEqual(gradient.GradientStops[0].Color, gradient.GradientStops[2].Color);
        }
    }

    [Fact]
    public void MiddleStopKeepsVisibleAccentTint()
    {
        const double MinimumCenterTint = 0.15;

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            LinearGradientBrush gradient = (LinearGradientBrush)palette.CreateResources()[ThemeGradients.BackgroundKey];

            Color chrome = (Color)ColorConverter.ConvertFromString(palette.Source.Chrome)!;
            Color accent = (Color)ColorConverter.ConvertFromString(palette.Source.Accent)!;

            double Distance(Color color) =>
                Math.Abs(color.R - chrome.R) + Math.Abs(color.G - chrome.G) + Math.Abs(color.B - chrome.B);

            double reference = Math.Abs(accent.R - chrome.R) + Math.Abs(accent.G - chrome.G) + Math.Abs(accent.B - chrome.B);

            Assert.True(Distance(gradient.GradientStops[1].Color) >= reference * MinimumCenterTint);
        }
    }

    [Fact]
    public void ResourcesIncludeTranslucentGlassLayers()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            SolidColorBrush content = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.ContentGlassKey]);
            SolidColorBrush panel = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.PanelGlassKey]);
            SolidColorBrush border = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.GlassBorderKey]);

            Assert.True(content.Color.A is > 0 and < 255);
            Assert.True(content.Color.A < 128);
            Assert.True(content.Color.A < panel.Color.A);
            Assert.True(border.Color.A is > 0 and < 255);
            Assert.True(content.IsFrozen && panel.IsFrozen && border.IsFrozen);
        }
    }

    [Fact]
    public void FluentInputBrushesFollowThePalette()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            SolidColorBrush input = Assert.IsType<SolidColorBrush>(resources[ThemeFluentBrushes.InputBackgroundKey]);
            SolidColorBrush popup = Assert.IsType<SolidColorBrush>(resources[ThemeFluentBrushes.DropDownBackgroundKey]);

            Assert.Same(resources[ThemeGradients.FieldKey], input);
            Assert.Same(resources[ThemeGradients.PopupKey], popup);
            Assert.Equal(255, popup.Color.A);
            Assert.True(input.IsFrozen && popup.IsFrozen);
        }
    }

    [Fact]
    public void PopupSurfaceIsOpaqueAndCarriesTheThemeTint()
    {
        const double MinimumTint = 12;

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            SolidColorBrush popup = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.PopupKey]);
            SolidColorBrush dropDown = Assert.IsType<SolidColorBrush>(resources[ThemeFluentBrushes.DropDownBackgroundKey]);
            SolidColorBrush field = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.FieldKey]);
            Color content = (Color)ColorConverter.ConvertFromString(palette.Source.Content)!;
            Color accent = (Color)ColorConverter.ConvertFromString(palette.Source.Accent)!;

            Assert.Equal(255, popup.Color.A);
            Assert.True(popup.IsFrozen);
            Assert.Same(popup, dropDown);
            Assert.True(Distance(popup.Color, content) >= MinimumTint);
            Assert.True(Distance(popup.Color, field.Color) < Distance(popup.Color, accent));
        }
    }

    private static double Distance(Color from, Color to)
    {
        return Math.Abs(from.R - to.R) + Math.Abs(from.G - to.G) + Math.Abs(from.B - to.B);
    }

    [Fact]
    public void FieldSurfacesStayThinEnoughToShowTheGradient()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            SolidColorBrush region = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.ContentGlassKey]);
            SolidColorBrush field = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.FieldKey]);
            SolidColorBrush hover = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.FieldHoverKey]);
            SolidColorBrush pressed = Assert.IsType<SolidColorBrush>(resources[ThemeGradients.FieldPressedKey]);

            Color content = (Color)ColorConverter.ConvertFromString(palette.Source.Content)!;
            Color accent = (Color)ColorConverter.ConvertFromString(palette.Source.Accent)!;

            Assert.Equal(region.Color, field.Color);

            foreach (SolidColorBrush brush in new[] { field, hover, pressed })
            {
                Assert.True(brush.IsFrozen);
                Assert.True(brush.Color.A is > 0 and < 128);
            }

            Assert.True(field.Color.A < hover.Color.A);
            Assert.True(hover.Color.A < pressed.Color.A);
            Assert.True(Distance(field.Color, content) < Distance(field.Color, accent));
            Assert.True(Distance(hover.Color, accent) < Distance(field.Color, accent));
            Assert.True(Distance(pressed.Color, accent) < Distance(hover.Color, accent));
        }
    }

    [Fact]
    public void SwatchesCoverEveryPreviewKey()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            Assert.Equal(ThemePalettes.PreviewKeys.Count, palette.CreateSwatches().Count);
        }
    }

    [Fact]
    public void UnknownIdFallsBackToTheFirstPalette()
    {
        Assert.Equal(ThemePalettes.BuiltIn[0], ThemePalettes.Find("没有这个色系"));
    }
}

public class ThemeColorTests
{
    [Theory]
    [InlineData("#FF3B82F6", true)]
    [InlineData("#3B82F6", true)]
    [InlineData("", false)]
    [InlineData("蓝色", false)]
    [InlineData("#12345", false)]
    public void ValidationAcceptsHexOnly(string color, bool expected)
    {
        Assert.Equal(expected, ThemeColor.IsValid(color));
    }

    [Fact]
    public void NormalizeAddsOpaqueAlpha()
    {
        Assert.Equal("#FF3B82F6", ThemeColor.Normalize("#3B82F6"));
    }

    [Fact]
    public void LightenMovesTowardWhite()
    {
        Assert.Equal("#FFFFFFFF", ThemeGradients.Lighten("#FF000000", 1));
        Assert.Equal("#FF000000", ThemeGradients.Lighten("#FF000000", 0));
    }
}

public class ThemeCustomPaletteTests : IDisposable
{
    private readonly string _root;

    private readonly ThemeOptionsStore _store;

    public ThemeCustomPaletteTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new ThemeOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private ThemeOptionsStore NewStore()
    {
        return new ThemeOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private ThemeService NewService()
    {
        return new ThemeService(_store, NullLogger<ThemeService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public void CustomPaletteInheritsBaseAndOverridesAccent()
    {
        CustomPalette custom = CustomPalette.Create("我的蓝", ThemePalettes.DarkId, "#FF00A0FF");
        ThemePalette palette = custom.ToPalette();
        ThemePalette basePalette = ThemePalettes.Find(ThemePalettes.DarkId);

        Assert.True(palette.IsDark);
        Assert.Equal("#FF00A0FF", palette.Colors["ShellAccentBrush"]);
        Assert.Equal(basePalette.Colors["ShellContentBrush"], palette.Colors["ShellContentBrush"]);
        Assert.Equal(basePalette.Colors.Keys.OrderBy(key => key), palette.Colors.Keys.OrderBy(key => key));
    }

    [Fact]
    public async Task AddedPaletteBecomesSelectableAndPersists()
    {
        ThemeService service = NewService();

        CustomPalette created = await service.AddCustomAsync("我的紫", "Violet", "#FF9333EA");

        Assert.Equal(ThemePalettes.BuiltIn.Count + 1, service.Available.Count);
        Assert.Equal(created.Id, service.Resolve(created.Id).Id);
        Assert.Equal("我的紫", Assert.Single(NewStore().Current.Custom).Name);
    }

    [Fact]
    public async Task ServiceKeepsCustomPalettesInMemoryAfterChanges()
    {
        ThemeService service = NewService();

        Assert.Empty(service.Custom);

        CustomPalette created = await service.AddCustomAsync("我的青", ThemePalettes.LightId, "#FF14B8A6");

        Assert.Equal("我的青", Assert.Single(service.Custom).Name);

        await service.RemoveCustomAsync(created.Id);

        Assert.Empty(service.Custom);
    }

    [Fact]
    public async Task SavingSelectionKeepsCustomPalettes()
    {
        ThemeService service = NewService();
        CustomPalette created = await service.AddCustomAsync("我的橙", "WarmOrange", "#FFFF7A00");

        await service.SaveAsync(created.Id);

        ThemeOptions reloaded = NewStore().Current;

        Assert.Equal(created.Id, reloaded.ThemeId);
        Assert.Single(reloaded.Custom);
    }

    [Fact]
    public async Task RemovingSelectedPaletteFallsBackToDefault()
    {
        ThemeService service = NewService();
        CustomPalette created = await service.AddCustomAsync("临时", ThemePalettes.LightId, "#FF112233");

        service.Apply(created.Id);

        await service.SaveAsync(created.Id);
        await service.RemoveCustomAsync(created.Id);

        ThemeOptions reloaded = NewStore().Current;

        Assert.Empty(reloaded.Custom);
        Assert.Equal(ThemeOptions.DefaultThemeId, reloaded.ThemeId);
        Assert.Equal(ThemeOptions.DefaultThemeId, service.Selected);
    }
}

public class ThemeOptionsTests : IDisposable
{
    private readonly string _root;

    private readonly ThemeOptionsStore _store;

    private readonly RecordingNotifier _notifier = new();

    public ThemeOptionsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _store = new ThemeOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private ThemeOptionsStore NewStore()
    {
        return new ThemeOptionsStore(new StoragePathHelper(_root, true), new JsonStore());
    }

    private ThemeService NewService()
    {
        return new ThemeService(_store, NullLogger<ThemeService>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task SavingTheThemeAlsoNotifies()
    {
        ThemesViewModel viewModel = new(NewService(), _store, new RecordingStorageShell(), _notifier);

        viewModel.Selected = ThemePalettes.DarkId;

        await viewModel.SaveCommand.ExecuteAsync(null);

        NotificationEntry shown = Assert.Single(_notifier.Shown);

        Assert.Equal(NotificationLevel.Success, shown.Level);
        Assert.Equal(ThemesText.NotifySavedTitle, shown.Title);
        Assert.Contains(ThemesText.PaletteDark, shown.Message);
    }

    [Fact]
    public async Task AddingAndRemovingACustomPaletteNotifiesWithMatchingLevels()
    {
        ThemesViewModel viewModel = new(NewService(), _store, new RecordingStorageShell(), _notifier);

        viewModel.NewName = "夜航";
        viewModel.NewAccent = "#FF00A0FF";

        await viewModel.AddCustomCommand.ExecuteAsync(null);
        await viewModel.RemoveCustomCommand.ExecuteAsync(viewModel.CustomPalettes[0]);

        Assert.Equal(
            [NotificationLevel.Success, NotificationLevel.Warning],
            _notifier.Shown.Select(entry => entry.Level));

        Assert.Contains("夜航", _notifier.Shown[0].Message);
        Assert.Equal(ThemesText.NotifyRemovedMessage("夜航"), _notifier.Shown[1].Message);
    }

    [Fact]
    public void MissingFileFallsBackToLight()
    {
        Assert.Equal(ThemePalettes.LightId, _store.Current.ThemeId);
    }

    [Fact]
    public void FreshInstallSelectsAndAppliesLight()
    {
        ThemeService service = NewService();

        service.ApplyStored();

        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier);

        Assert.Equal(ThemePalettes.LightId, service.Effective.Id);
        Assert.Equal(ThemePalettes.LightId, viewModel.Selected);
    }

    [Fact]
    public void OptionsFileLandsInMirroredSettingsZone()
    {
        string expected = Path.Combine(_root, "Framework", "Appearance", "Themes", "Settings", ThemeOptionsStore.FileName);

        Assert.Equal(expected, _store.FilePath);
    }

    [Fact]
    public async Task CorruptedFileFallsBackToDefault()
    {
        ThemeService service = NewService();

        await service.SaveAsync(ThemePalettes.DarkId);

        File.WriteAllText(_store.FilePath, "坏了");
        File.WriteAllText(_store.FilePath + JsonStore.BackupSuffix, "也坏了");

        Assert.Equal(ThemeOptions.DefaultThemeId, NewStore().Current.ThemeId);
    }

    [Fact]
    public void FollowSystemResolvesToBuiltInLightOrDark()
    {
        ThemePalette palette = NewService().Resolve(ThemePalettes.FollowSystemId);

        Assert.True(palette.Id == ThemePalettes.LightId || palette.Id == ThemePalettes.DarkId);
    }

    [Fact]
    public void SelectingDarkTakesEffectImmediately()
    {
        ThemeService service = NewService();
        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier);

        viewModel.Selected = ThemePalettes.DarkId;

        Assert.Equal(ThemePalettes.DarkId, service.Effective.Id);
        Assert.Contains(ThemesText.PaletteDark, viewModel.Effective);
        Assert.Equal(FormText.StatusUnsaved, viewModel.Status);
    }

    [Fact]
    public async Task SaveIsDisabledUntilSelectionChanges()
    {
        ThemeService service = NewService();
        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier);

        Assert.False(viewModel.SaveCommand.CanExecute(null));

        viewModel.Selected = ThemePalettes.DarkId;

        Assert.True(viewModel.SaveCommand.CanExecute(null));

        await viewModel.SaveCommand.ExecuteAsync(null);

        Assert.False(viewModel.SaveCommand.CanExecute(null));
        Assert.Equal(ThemePalettes.DarkId, NewStore().Current.ThemeId);
    }

    [Fact]
    public void SwatchesRefreshWhenSelectionChanges()
    {
        ThemeService service = NewService();
        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier);

        viewModel.Selected = ThemePalettes.LightId;
        string lightAccent = viewModel.Swatches[0].Color;

        viewModel.Selected = "Violet";

        Assert.NotEqual(lightAccent, viewModel.Swatches[0].Color);
    }

    [Fact]
    public void ChoiceListOffersFollowSystemThenEveryPalette()
    {
        ThemesViewModel viewModel = new(NewService(), _store, new RecordingStorageShell(), _notifier);

        Assert.Equal(ThemePalettes.FollowSystemId, viewModel.AvailableThemes[0].Value);
        Assert.Equal(ThemePalettes.BuiltIn.Count + 1, viewModel.AvailableThemes.Count);
    }

    [Fact]
    public async Task AddingCustomPaletteExtendsChoiceListAndSelectsIt()
    {
        ThemeService service = NewService();
        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier)
        {
            NewName = "我的绿",
            NewAccent = "#FF1FA971"
        };

        Assert.Null(viewModel.NewPaletteValidation);
        Assert.True(viewModel.AddCustomCommand.CanExecute(null));

        await viewModel.AddCustomCommand.ExecuteAsync(null);

        Assert.Equal(ThemePalettes.BuiltIn.Count + 2, viewModel.AvailableThemes.Count);
        Assert.Equal("我的绿", Assert.Single(viewModel.CustomPalettes).Name);
        Assert.Contains("我的绿", viewModel.Status);
    }

    [Fact]
    public void InvalidCustomPaletteBlocksAdding()
    {
        ThemesViewModel viewModel = new(NewService(), _store, new RecordingStorageShell(), _notifier)
        {
            NewName = string.Empty,
            NewAccent = "#FF1FA971"
        };

        Assert.Equal(ThemesText.ValidationNameEmpty, viewModel.NewPaletteValidation);
        Assert.False(viewModel.AddCustomCommand.CanExecute(null));

        viewModel.NewName = "有名字";
        viewModel.NewAccent = "不是颜色";

        Assert.NotNull(viewModel.NewPaletteValidation);
        Assert.False(viewModel.AddCustomCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenConfigDirectoryTargetsSettingsFolder()
    {
        RecordingStorageShell shell = new();
        ThemesViewModel viewModel = new(NewService(), _store, shell, _notifier);

        await viewModel.OpenConfigDirectoryCommand.ExecuteAsync(null);

        Assert.Equal(_store.DirectoryPath, Assert.Single(shell.Opened));
    }

    [Fact]
    public void RepeatedMergesNeverGrowTheDictionaryChain()
    {
        NewService();

        UIThread.Run(() =>
        {
            ThemeService service = NewService();
            Collection<ResourceDictionary> merged = [];

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            Assert.Equal(2, merged.Count);

            ResourceDictionary lightBase = merged[0];

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));
            service.Merge(merged, ThemePalettes.Find("Sepia"));
            service.Merge(merged, ThemePalettes.Find("Violet"));

            Assert.Equal(2, merged.Count);
            Assert.Same(lightBase, merged[0]);

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.DarkId));

            Assert.Equal(2, merged.Count);
            Assert.NotSame(lightBase, merged[0]);

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            Assert.Equal(2, merged.Count);
            Assert.Same(lightBase, merged[0]);
        });
    }

    [Fact]
    public void SwitchingToDarkStillLandsWhenWpfSwappedTheBaseDictionaryForItsOwnCopy()
    {
        UIThread.Run(() =>
        {
            ThemeService service = NewService();
            Collection<ResourceDictionary> merged = [];

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            Assert.Equal(2, merged.Count);

            Uri source = merged[0].Source!;

            merged[0] = new ResourceDictionary { Source = source };

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.DarkId));

            Assert.Equal(2, merged.Count);
            Assert.EndsWith("Fluent.Dark.xaml", merged[0].Source!.ToString(), StringComparison.Ordinal);

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            Assert.Equal(2, merged.Count);
            Assert.EndsWith("Fluent.Light.xaml", merged[0].Source!.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void ThePaletteSeatSurvivesABaseSwapSoColoursKeepLandingOnTopOfFluent()
    {
        UIThread.Run(() =>
        {
            ThemeService service = NewService();
            Collection<ResourceDictionary> merged = [];

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            Uri source = merged[0].Source!;
            merged[0] = new ResourceDictionary { Source = source };

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.DarkId));

            Assert.Null(merged[1].Source);
            Assert.Equal(
                ThemePalettes.Find(ThemePalettes.DarkId).Colors["ShellContentBrush"],
                ((SolidColorBrush)merged[1]["ShellContentBrush"]).Color.ToString());
        });
    }

    [Fact]
    public void EveryFluentOverrideTargetsAnExistingVisibleKey()
    {
        UIThread.Run(() =>
        {
            ResourceDictionary fluent = new()
            {
                Source = new Uri("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml")
            };

            ThemeService service = NewService();
            Collection<ResourceDictionary> merged = [];

            service.Merge(merged, ThemePalettes.Find(ThemePalettes.LightId));

            ResourceDictionary ours = merged[1];

            List<string> missing = [];
            List<string> invisible = [];
            int bridged = 0;

            foreach (string key in ours.Keys.OfType<string>())
            {
                if (key.StartsWith("Shell", StringComparison.Ordinal)
                    || key.StartsWith("Icon", StringComparison.Ordinal)
                    || key.StartsWith("WindowClose", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!fluent.Contains(key))
                {
                    missing.Add(key);
                    continue;
                }

                bridged++;

                if (fluent[key] is SolidColorBrush original && original.Color.A == 0)
                {
                    invisible.Add(key);
                }
            }

            Assert.Empty(missing);
            Assert.Empty(invisible);
            Assert.True(bridged > 200, $"桥接的键太少，只有 {bridged} 个");
        });
    }

    [Fact]
    public void TreeAndToggleControlsAreBridged()
    {
        ResourceDictionary resources = ThemePalettes.Find(ThemePalettes.LightId).CreateResources();

        string[] required =
        [
            "TreeViewItemForeground",
            "TreeViewItemBackgroundSelected",
            "TreeViewItemBackgroundPointerOver",
            "TreeViewItemSelectionIndicatorForeground",
            "CheckBoxCheckBackgroundFillChecked",
            "RadioButtonOuterEllipseCheckedFill",
            "ToggleSwitchFillOn",
            "SliderTrackFill",
            "ProgressBarForeground",
            "ExpanderHeaderForeground",
            "DataGridColumnHeaderBackground",
            "HyperlinkForeground",
            "TextFillColorPrimaryBrush",
            "ControlFillColorDefaultBrush",
            "SolidBackgroundFillColorBaseBrush"
        ];

        foreach (string key in required)
        {
            Assert.True(resources.Contains(key), $"缺少桥接：{key}");
        }
    }

    [Fact]
    public void EveryPaletteBrushIsFrozenSoItCanBeSharedWithoutCopying()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();
            List<string> thawed = [];

            foreach (string key in resources.Keys.OfType<string>())
            {
                if (resources[key] is Freezable value && !value.IsFrozen)
                {
                    thawed.Add($"{palette.Name}::{key}");
                }
            }

            Assert.Empty(thawed);
        }
    }

    [Fact]
    public async Task StoredSelectionIsReadOnceAndKeptInMemory()
    {
        CountingJsonStore json = new();
        ThemeOptionsStore store = new(new StoragePathHelper(_root, true), json);
        ThemeService service = new(store, NullLogger<ThemeService>.Instance);

        Assert.Equal(ThemeOptions.DefaultThemeId, service.Stored);

        await service.SaveAsync(ThemePalettes.DarkId);
        await service.AddCustomAsync("我的蓝", ThemePalettes.LightId, "#FF2266FF");

        service.ApplyStored();

        Assert.Equal(ThemePalettes.DarkId, service.Stored);
        Assert.Equal(ThemePalettes.DarkId, service.Selected);
        Assert.Single(json.Reads);
    }

    [Fact]
    public void OptionsAreWrittenWhileTheCallingThreadStaysBlocked()
    {
        CountingJsonStore json = new();
        ThemeOptionsStore store = new(new StoragePathHelper(_root, true), json);
        ThemeService service = new(store, NullLogger<ThemeService>.Instance);

        int callingThread = Environment.CurrentManagedThreadId;

        Blocking.Wait(service.SaveAsync(ThemePalettes.DarkId));

        Assert.NotEqual(callingThread, Assert.Single(json.WriteThreads));
    }

    [Fact]
    public async Task FailedWriteLeavesMemoryStateUntouched()
    {
        CountingJsonStore json = new() { FailWrites = true };
        ThemeOptionsStore store = new(new StoragePathHelper(_root, true), json);
        ThemeService service = new(store, NullLogger<ThemeService>.Instance);

        await Assert.ThrowsAsync<IOException>(() => service.SaveAsync(ThemePalettes.DarkId));

        Assert.Equal(ThemeOptions.DefaultThemeId, service.Stored);

        await Assert.ThrowsAsync<IOException>(
            () => service.AddCustomAsync("不该留下", ThemePalettes.LightId, "#FF000000"));

        Assert.Empty(service.Custom);
        Assert.Equal(ThemePalettes.BuiltIn.Count, service.Available.Count);
    }

    [Fact]
    public async Task ApplyStoredUsesPersistedSelection()
    {
        ThemeService service = NewService();

        await service.SaveAsync(ThemePalettes.DarkId);

        service.ApplyStored();

        Assert.Equal(ThemePalettes.DarkId, service.Selected);
        Assert.Equal(ThemePalettes.DarkId, service.Effective.Id);
    }

    [Fact]
    public void RemovedPaletteIdFallsBackToASelectableChoice()
    {
        ThemeService service = NewService();
        ThemesViewModel viewModel = new(service, _store, new RecordingStorageShell(), _notifier);

        service.Apply("极简浅色");

        Assert.Equal(ThemeOptions.DefaultThemeId, service.Selected);
        Assert.Contains(service.Selected, viewModel.AvailableThemes.Select(choice => choice.Value));
    }
}
