using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using global::TY.Framework.Appearance.Themes;
using Xunit;

namespace TY.Tests.Framework.Appearance.Themes;

public class ThemePaletteTableTests
{
    [Fact]
    public void StatusColoursNeverCollideSoBorderCodingStaysReadable()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            string[] status =
            [
                palette.Source.Accent,
                palette.Source.Warn,
                palette.Source.Ok,
                palette.Source.Danger
            ];

            Assert.Equal(status.Length, status.Distinct().Count());
        }
    }

    [Fact]
    public void EveryPaletteExposesTheBrushKeysTheChatCardsReference()
    {
        string[] keys =
        [
            "ShellForegroundBrush",
            "ShellMutedBrush",
            "ShellAccentBrush",
            "IconOkBrush",
            "IconWarnBrush",
            "ShellDangerBrush"
        ];

        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            foreach (string key in keys)
            {
                Assert.True(palette.Colors.ContainsKey(key), $"{palette.Name} 缺 {key}");
            }
        }
    }

    [Fact]
    public void StatusTextStaysLegibleOnTheStatusBarCorner()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            foreach (ThemePalette palette in ThemePalettes.BuiltIn)
            {
                ResourceDictionary resources = palette.CreateResources();
                LinearGradientBrush background = (LinearGradientBrush)ThemeGradients.CreateBackground(palette.Source);
                Color corner = background.GradientStops[background.GradientStops.Count - 1].Color;

                foreach (string key in new[] { ThemeGradients.WarnTextKey, ThemeGradients.DangerTextKey })
                {
                    double ratio = Contrast(((SolidColorBrush)resources[key]).Color, corner);

                    Assert.True(ratio >= 4.5, $"{palette.Name} 的 {key} 在底栏角上只有 {ratio:0.00}");
                }

                Color foreground = ((SolidColorBrush)resources["ShellForegroundBrush"]).Color;
                double secondary = Contrast(Over(foreground, corner, 0.9), corner);

                Assert.True(secondary >= 4.5, $"{palette.Name} 的次要文字在底栏角上只有 {secondary:0.00}");
            }
        });
    }

    private static double Contrast(Color first, Color second)
    {
        double one = Luminance(first);
        double two = Luminance(second);

        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    private static double Luminance(Color color)
    {
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;

        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static Color Over(Color color, Color background, double opacity)
    {
        return Color.FromRgb(
            (byte)Math.Round(color.R * opacity + background.R * (1 - opacity)),
            (byte)Math.Round(color.G * opacity + background.G * (1 - opacity)),
            (byte)Math.Round(color.B * opacity + background.B * (1 - opacity)));
    }

    [Fact]
    public void EveryBuiltColourIsAValidHex()
    {
        foreach (ThemePalette palette in ThemePalettes.BuiltIn)
        {
            foreach (string color in palette.Colors.Values)
            {
                Assert.True(ThemeColor.IsValid(color), $"{palette.Name} 的 {color} 不是合法颜色");
            }
        }
    }
}
