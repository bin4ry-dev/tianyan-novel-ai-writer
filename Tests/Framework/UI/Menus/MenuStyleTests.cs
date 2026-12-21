using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using global::TY.Framework.Appearance.Themes;
using Xunit;

namespace TY.Tests.Framework.UI.Menus;

public class MenuStyleTests
{
    [Fact]
    public void TheThreeMenuPartsAllGetAStyleSoNothingFallsBackToWindowsChrome()
    {
        string xaml = Xaml();

        Assert.Contains("TargetType=\"{x:Type ContextMenu}\"", xaml);
        Assert.Contains("TargetType=\"{x:Type MenuItem}\"", xaml);
        Assert.Contains("TargetType=\"{x:Type Separator}\"", xaml);
    }

    [Fact]
    public void ColorsComeFromThePaletteAndFontsFromTheScale()
    {
        string xaml = Xaml();

        Assert.Contains("{DynamicResource ShellPopupBrush}", xaml);
        Assert.Contains("{DynamicResource ShellForegroundBrush}", xaml);
        Assert.Contains("{DynamicResource ShellGlassBorderBrush}", xaml);
        Assert.Contains("{DynamicResource ShellSelectionHoverBrush}", xaml);
        Assert.Contains("{DynamicResource ShellSelectionBrush}", xaml);
        Assert.Contains("{DynamicResource ShellMutedBrush}", xaml);
        Assert.Contains("{DynamicResource ShellChromeBorderBrush}", xaml);
        Assert.Contains("{DynamicResource AppFontFamily}", xaml);
        Assert.Contains("{DynamicResource AppFontSize}", xaml);

        Assert.DoesNotContain("#", xaml);
        Assert.DoesNotContain("\"White\"", xaml);
        Assert.DoesNotContain("\"Black\"", xaml);
    }

    [Fact]
    public void TheMenuScalesItselfBecauseAPopupSitsOutsideTheShellTransform()
    {
        Assert.Contains("{DynamicResource AppScale}", Xaml());
    }

    [Fact]
    public void TheDropShadowStaysOnBecauseItIsWhatMakesThePopupTransparentEnoughForRoundCorners()
    {
        Assert.Contains("Property=\"HasDropShadow\" Value=\"True\"", Xaml());
    }

    [Fact]
    public void EveryColorAndFontSetterIsADynamicLookupSoASwapRepaintsTheOpenMenu()
    {
        Style menu = Style(typeof(System.Windows.Controls.ContextMenu));

        Assert.Equal("ShellPopupBrush", Key(menu, System.Windows.Controls.Control.BackgroundProperty));
        Assert.Equal("ShellForegroundBrush", Key(menu, System.Windows.Controls.Control.ForegroundProperty));
        Assert.Equal("ShellGlassBorderBrush", Key(menu, System.Windows.Controls.Control.BorderBrushProperty));
        Assert.Equal("AppFontFamily", Key(menu, System.Windows.Controls.Control.FontFamilyProperty));
        Assert.Equal("AppFontSize", Key(menu, System.Windows.Controls.Control.FontSizeProperty));
        Assert.Equal("AppFontWeight", Key(menu, System.Windows.Controls.Control.FontWeightProperty));
    }

    [Fact]
    public void TheItemAndTheSeparatorAlsoTakeTheirColorsFromThePalette()
    {
        Assert.Equal(
            "ShellForegroundBrush",
            Key(Style(typeof(System.Windows.Controls.MenuItem)), System.Windows.Controls.Control.ForegroundProperty));

        Assert.Equal(
            "ShellChromeBorderBrush",
            Key(Style(typeof(System.Windows.Controls.Separator)), System.Windows.Controls.Control.BackgroundProperty));
    }

    [Fact]
    public void TheThreeStylesAreImplicitSoTheTrayMenuGetsThemWithoutAskingForThem()
    {
        ResourceDictionary parsed = Parsed();

        Assert.Contains(typeof(System.Windows.Controls.ContextMenu), parsed.Keys.Cast<object>());
        Assert.Contains(typeof(System.Windows.Controls.MenuItem), parsed.Keys.Cast<object>());
        Assert.Contains(typeof(System.Windows.Controls.Separator), parsed.Keys.Cast<object>());
    }

    private static Style Style(Type target)
    {
        return (Style)Parsed()[target];
    }

    private static string Key(Style style, DependencyProperty property)
    {
        Setter setter = style.Setters
            .OfType<Setter>()
            .Single(candidate => candidate.Property == property);

        return (string)((DynamicResourceExtension)setter.Value).ResourceKey;
    }

    private static ResourceDictionary Parsed()
    {
        return (ResourceDictionary)System.Windows.Markup.XamlReader.Parse(Xaml());
    }

    [Fact]
    public void EveryBrushTheMenuAsksForExistsInAllFivePalettes()
    {
        string[] keys =
        [
            .. Regex.Matches(Xaml(), @"\{DynamicResource (\w+Brush)\}")
                .Select(match => match.Groups[1].Value)
                .Distinct()
                .OrderBy(key => key, StringComparer.Ordinal)
        ];

        Assert.NotEmpty(keys);

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            ResourceDictionary resources = palette.CreateResources();

            Assert.All(keys, key => Assert.IsAssignableFrom<Brush>(resources[key]));
        }
    }

    [Fact]
    public void TheMenuIsMergedIntoTheApplicationSoEveryContextMenuGetsItIncludingTheTray()
    {
        string app = File.ReadAllText(Find(Path.Combine("Core", "App", "App.xaml")));

        Assert.Contains("Framework/UI/Controls/Styles/Menus.xaml", app);
    }

    [Fact]
    public void TheRoundedCornerComesFromTheBorderSoWindows10GetsItToo()
    {
        string xaml = Xaml();

        Assert.Contains("CornerRadius=\"8\"", xaml);
        Assert.Contains("CornerRadius=\"6\"", xaml);
    }

    private static string Xaml()
    {
        return File.ReadAllText(Find(Path.Combine("Framework", "UI", "Controls", "Styles", "Menus.xaml")));
    }

    private static string Find(string relative)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, relative);

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException(relative);
    }
}
