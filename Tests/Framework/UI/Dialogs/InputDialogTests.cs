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

public class InputDialogTests
{
    [Fact]
    public void RequestTextLandsOnTheDialog()
    {
        UIThread.Run(() =>
        {
            InputDialog dialog = Create();

            try
            {
                dialog.Show();

                Assert.Equal("重命名", Text(dialog, "TitleText"));
                Assert.Equal("名称", Text(dialog, "LabelText"));
                Assert.Equal("旧名字", Box(dialog).Text);
                Assert.Equal("确定", (string)Button(dialog, "ConfirmButton").Content);
                Assert.Equal(FormText.Cancel, (string)Button(dialog, "CancelButton").Content);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void TheTrimmedTextIsWhatComesOut()
    {
        UIThread.Run(() =>
        {
            InputDialog dialog = Create();

            try
            {
                dialog.Show();

                Box(dialog).Text = "  神秘  ";

                Assert.Equal("神秘", dialog.Value);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void ConfirmTurnsOffWhenThereIsNothingToSubmit()
    {
        UIThread.Run(() =>
        {
            InputDialog dialog = Create();

            try
            {
                dialog.Show();

                Box(dialog).Text = "   ";

                Assert.False(Button(dialog, "ConfirmButton").IsEnabled);

                Box(dialog).Text = "神秘";

                Assert.True(Button(dialog, "ConfirmButton").IsEnabled);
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
            InputDialog dialog = Create();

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
    public void DialogStaysOutOfTheTaskbarAndCannotBeResized()
    {
        UIThread.Run(() =>
        {
            InputDialog dialog = Create();

            Assert.False(dialog.ShowInTaskbar);
            Assert.Equal(ResizeMode.NoResize, dialog.ResizeMode);
            Assert.Equal(WindowStyle.None, dialog.WindowStyle);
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
    public void TheShellIsTheSameThreeZonesAsTheConfirmDialog()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("AllowsTransparency=\"True\"", xaml);
        Assert.Contains("CornerRadius=\"8\"", xaml);
        Assert.Contains("CornerRadius=\"7\"", xaml);
        Assert.Contains("CornerRadius=\"0,0,7,7\"", xaml);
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
            InputDialog dialog = Create();

            Border surface = (Border)dialog.Content;
            Border body = (Border)dialog.FindName("BodyArea");

            ResourceDictionary light = ThemePalettes.Find(ThemePalettes.LightId).CreateResources();
            ResourceDictionary dark = ThemePalettes.Find(ThemePalettes.DarkId).CreateResources();

            dialog.Resources.MergedDictionaries.Add(light);

            Color lightSurface = Tint(surface);
            Color lightBody = Tint(body);

            dialog.Resources.MergedDictionaries[0] = dark;

            Assert.Equal(Tint(light, "ShellPopupBrush"), lightSurface);
            Assert.Equal(Tint(light, "ShellContentGlassBrush"), lightBody);
            Assert.Equal(Tint(dark, "ShellPopupBrush"), Tint(surface));
            Assert.Equal(Tint(dark, "ShellContentGlassBrush"), Tint(body));

            Assert.NotEqual(lightSurface, Tint(surface));
            Assert.NotEqual(lightBody, Tint(body));
        });
    }

    private static InputDialog Create()
    {
        return new InputDialog(new InputRequest("重命名", "名称", "旧名字", "确定"));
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
                "InputDialog.xaml");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 InputDialog.xaml");
    }

    private static string Text(InputDialog dialog, string name)
    {
        return ((TextBlock)dialog.FindName(name)).Text;
    }

    private static TextBox Box(InputDialog dialog)
    {
        return (TextBox)dialog.FindName("ValueBox");
    }

    private static Button Button(InputDialog dialog, string name)
    {
        return (Button)dialog.FindName(name);
    }
}
