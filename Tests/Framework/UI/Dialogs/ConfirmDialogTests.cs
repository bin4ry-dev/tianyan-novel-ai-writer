using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Dialogs;

public class ConfirmDialogTests
{
    [Fact]
    public void RequestTextLandsOnTheDialog()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "退出"));

            try
            {
                dialog.Show();

                Assert.Equal("标题", Text(dialog, "TitleText"));
                Assert.Equal("正文", Text(dialog, "MessageText"));
                Assert.Equal("退出", (string)Button(dialog, "ConfirmButton").Content);
                Assert.Equal(FormText.Cancel, (string)Button(dialog, "CancelButton").Content);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void AResultDialogCanShowOnlyOneDismissButton()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "确定")
            {
                ShowsCancelButton = false
            });

            try
            {
                dialog.Show();

                Assert.Equal(Visibility.Collapsed, Button(dialog, "CancelButton").Visibility);
                Assert.Equal("确定", (string)Button(dialog, "ConfirmButton").Content);
                Assert.True(Button(dialog, "ConfirmButton").IsDefault);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void EnterConfirmsAndEscapeCancels()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "退出"));

            try
            {
                dialog.Show();

                Assert.True(Button(dialog, "ConfirmButton").IsDefault);
                Assert.True(Button(dialog, "CancelButton").IsCancel);
                Assert.False(Button(dialog, "ConfirmButton").IsCancel);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void AQuestionThatPopsUpByItselfDoesNotConfirmOnEnter()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "更新")
            {
                ConfirmsOnEnter = false
            });

            try
            {
                dialog.Show();

                Assert.False(Button(dialog, "ConfirmButton").IsDefault);
                Assert.False(Button(dialog, "CancelButton").IsDefault);
                Assert.True(Button(dialog, "CancelButton").IsCancel);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void DialogStaysOutOfTheTaskbarAndCannotBeResized()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "退出"));

            Assert.False(dialog.ShowInTaskbar);
            Assert.Equal(System.Windows.ResizeMode.NoResize, dialog.ResizeMode);
            Assert.Equal(System.Windows.WindowStyle.None, dialog.WindowStyle);
        });
    }

    [Fact]
    public void SurfaceAndBorderComeFromThePaletteNotFromLiteralColors()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("{DynamicResource ShellPopupBrush}", xaml);
        Assert.Contains("{DynamicResource ShellBackgroundGradientBrush}", xaml);
        Assert.Contains("{DynamicResource ShellContentGlassBrush}", xaml);
        Assert.Contains("{DynamicResource ShellGlassBorderBrush}", xaml);
        Assert.Contains("{DynamicResource ShellChromeBorderBrush}", xaml);
        Assert.Contains("{DynamicResource ShellForegroundBrush}", xaml);
        Assert.Contains("{DynamicResource AppFontFamily}", xaml);
        Assert.Contains("{DynamicResource AppScale}", xaml);

        Assert.DoesNotContain("#", xaml);
        Assert.DoesNotContain("White", xaml);
        Assert.DoesNotContain("Black", xaml);
    }

    [Fact]
    public void CornersAreRoundedByTheBorderSoWindows10GetsThemToo()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("AllowsTransparency=\"True\"", xaml);
        Assert.Contains("CornerRadius=\"8\"", xaml);
        Assert.Contains("CornerRadius=\"7\"", xaml);
        Assert.Contains("CornerRadius=\"0,0,7,7\"", xaml);
        Assert.Contains("Background=\"Transparent\"", xaml);
    }

    [Fact]
    public void TheWholeDialogWearsTheShellGradientWithTheBodyOnContentGlass()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("RowDefinitions=\"Auto,*\"", xaml);
        Assert.Contains("x:Name=\"GradientArea\"", xaml);
        Assert.Contains("x:Name=\"TitleArea\"", xaml);
        Assert.Contains("x:Name=\"BodyArea\"", xaml);
        Assert.Contains("Style=\"{DynamicResource PrimaryButtonStyle}\"", xaml);
    }

    [Fact]
    public void EveryBrushTheDialogAsksForExistsInAllFivePalettes()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        string[] keys =
        [
            .. Regex.Matches(xaml, @"\{DynamicResource (\w+Brush)\}")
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
    public void SwappingThePaletteRepaintsTheSameDialogInstance()
    {
        UIThread.Run(() =>
        {
            ConfirmDialog dialog = new(new ConfirmRequest("标题", "正文", "退出"));

            Border surface = (Border)dialog.Content;
            Border gradient = (Border)dialog.FindName("GradientArea");
            Border body = (Border)dialog.FindName("BodyArea");

            ResourceDictionary light = ThemePalettes.Find(ThemePalettes.LightId).CreateResources();
            ResourceDictionary dark = ThemePalettes.Find(ThemePalettes.DarkId).CreateResources();

            dialog.Resources.MergedDictionaries.Add(light);

            Color lightSurface = Tint(surface);
            Color lightBody = Tint(body);

            Assert.Same(light["ShellBackgroundGradientBrush"], gradient.Background);

            dialog.Resources.MergedDictionaries[0] = dark;

            Color darkSurface = Tint(surface);
            Color darkBody = Tint(body);

            Assert.Same(dark["ShellBackgroundGradientBrush"], gradient.Background);

            Assert.Equal(Tint(light, "ShellPopupBrush"), lightSurface);
            Assert.Equal(Tint(light, "ShellContentGlassBrush"), lightBody);
            Assert.Equal(Tint(dark, "ShellPopupBrush"), darkSurface);
            Assert.Equal(Tint(dark, "ShellContentGlassBrush"), darkBody);

            Assert.NotEqual(lightSurface, darkSurface);
            Assert.NotEqual(lightBody, darkBody);
        });
    }

    private static Color Tint(Border border)
    {
        return ((SolidColorBrush)border.Background).Color;
    }

    private static Color Tint(ResourceDictionary palette, string key)
    {
        return ((SolidColorBrush)palette[key]).Color;
    }

    private static string DialogXamlPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(
                directory.FullName,
                "Framework",
                "UI",
                "Dialogs",
                "ConfirmDialog.xaml");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 ConfirmDialog.xaml");
    }

    private static string Text(ConfirmDialog dialog, string name)
    {
        return ((TextBlock)dialog.FindName(name)).Text;
    }

    private static Button Button(ConfirmDialog dialog, string name)
    {
        return (Button)dialog.FindName(name);
    }
}
