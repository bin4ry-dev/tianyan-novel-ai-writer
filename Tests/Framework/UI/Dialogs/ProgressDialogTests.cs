using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Extensions.Logging.Abstractions;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.UI.Dialogs;
using global::TY.Framework.UI.Text;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Dialogs;

public class ProgressDialogTests
{
    private static ProgressRequest Request => new("安装新版本 9.9.9", "正在下载安装包…");

    [Fact]
    public void RequestTextLandsOnTheDialog()
    {
        UIThread.Run(() =>
        {
            ProgressDialog dialog = new(Request, () => { });

            try
            {
                dialog.Show();

                Assert.Equal("安装新版本 9.9.9", Text(dialog, "TitleText"));
                Assert.Equal("正在下载安装包…", Text(dialog, "MessageText"));
                Assert.Equal(FormText.Cancel, (string)Button(dialog, "CancelButton").Content);
            }
            finally
            {
                dialog.Settle();
            }
        });
    }

    [Fact]
    public void TheBarWaitsIndeterminatelyUntilTheFirstShareArrivesThenShowsWholePercents()
    {
        UIThread.Run(() =>
        {
            ProgressDialog dialog = new(Request, () => { });

            try
            {
                dialog.Show();

                Assert.True(Meter(dialog).IsIndeterminate);
                Assert.Equal(string.Empty, Text(dialog, "PercentText"));

                dialog.Report(0.426);

                Assert.False(Meter(dialog).IsIndeterminate);
                Assert.Equal(42d, Meter(dialog).Value);
                Assert.Equal("42%", Text(dialog, "PercentText"));

                dialog.Report(1.5);

                Assert.Equal(100d, Meter(dialog).Value);
                Assert.Equal("100%", Text(dialog, "PercentText"));
            }
            finally
            {
                dialog.Settle();
            }
        });
    }

    [Fact]
    public void ClosingTheWindowWhileTheWorkRunsIsRefusedUntilItSettles()
    {
        UIThread.Run(() =>
        {
            int canceled = 0;
            ProgressDialog dialog = new(Request, () => canceled++);

            try
            {
                dialog.Show();
                dialog.Close();

                Assert.True(dialog.IsVisible);
                Assert.Equal(0, canceled);
            }
            finally
            {
                dialog.Settle();
            }

            Assert.False(dialog.IsVisible);
        });
    }

    [Fact]
    public void CancelAsksTheWorkToStopOnceAndKeepsTheDialogUntilItSettles()
    {
        UIThread.Run(() =>
        {
            int canceled = 0;
            ProgressDialog dialog = new(Request, () => canceled++);

            try
            {
                dialog.Show();

                Button cancel = Button(dialog, "CancelButton");

                cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                cancel.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Assert.Equal(1, canceled);
                Assert.False(cancel.IsEnabled);
                Assert.True(dialog.IsVisible);
            }
            finally
            {
                dialog.Settle();
            }

            Assert.False(dialog.IsVisible);
        });
    }

    [Fact]
    public void CancelAfterTheWorkSettledNeverReachesTheWork()
    {
        UIThread.Run(() =>
        {
            int canceled = 0;
            ProgressDialog dialog = new(Request, () => canceled++);

            dialog.Show();
            dialog.Settle();

            Button(dialog, "CancelButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            Assert.Equal(0, canceled);
        });
    }

    [Fact]
    public void SettlingADialogThatNeverOpenedLeavesNothingBehind()
    {
        UIThread.Run(() =>
        {
            ProgressDialog dialog = new(Request, () => { });

            dialog.Settle();

            Assert.False(dialog.IsVisible);
        });
    }

    [Fact]
    public void EscapeCancelsAndEnterDoesNothing()
    {
        UIThread.Run(() =>
        {
            ProgressDialog dialog = new(Request, () => { });

            Assert.True(Button(dialog, "CancelButton").IsCancel);
            Assert.False(Button(dialog, "CancelButton").IsDefault);
        });
    }

    [Fact]
    public void DialogStaysOutOfTheTaskbarAndCannotBeResized()
    {
        UIThread.Run(() =>
        {
            ProgressDialog dialog = new(Request, () => { });

            Assert.False(dialog.ShowInTaskbar);
            Assert.Equal(ResizeMode.NoResize, dialog.ResizeMode);
            Assert.Equal(WindowStyle.None, dialog.WindowStyle);
        });
    }

    [Fact]
    public async Task WorkThatFinishesAtOnceHandsItsResultBackWithoutADialog()
    {
        DialogProgress progress = new(NullLogger<DialogProgress>.Instance);

        int answer = await progress.RunAsync(
            Request,
            (reporter, stop) => Task.FromResult(42),
            TestContext.Current.CancellationToken);

        Assert.Equal(42, answer);
    }

    [Fact]
    public async Task AFailureInsideTheWorkReachesTheCaller()
    {
        DialogProgress progress = new(NullLogger<DialogProgress>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => progress.RunAsync(
            Request,
            (reporter, stop) => Task.FromException<int>(new InvalidOperationException("测试用失败")),
            TestContext.Current.CancellationToken));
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
            ProgressDialog dialog = new(Request, () => { });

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
                "ProgressDialog.xaml");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 ProgressDialog.xaml");
    }

    private static string Text(ProgressDialog dialog, string name)
    {
        return ((TextBlock)dialog.FindName(name)).Text;
    }

    private static Button Button(ProgressDialog dialog, string name)
    {
        return (Button)dialog.FindName(name);
    }

    private static ProgressBar Meter(ProgressDialog dialog)
    {
        return (ProgressBar)dialog.FindName("ProgressMeter");
    }
}
