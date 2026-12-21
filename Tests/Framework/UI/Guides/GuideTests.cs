using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.UI.Guides;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Guides;

public class GuideTests
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    [Fact]
    public void TheTopicTitleAndEveryNoteLandOnTheDialog()
    {
        UIThread.Run(() =>
        {
            GuideDialog dialog = new(Topic());

            try
            {
                dialog.Show();

                Assert.Equal("模型配置", Text(dialog, "TitleText"));
                Assert.Equal(GuidesText.Title, Text(dialog, "CaptionText"));
                Assert.Equal(GuidesText.Hint, Text(dialog, "HintText"));
                Assert.Equal(GuidesText.Close, (string)Button(dialog, "CloseButton").Content);

                ItemsControl notes = (ItemsControl)dialog.FindName("NoteList");

                Assert.Equal(2, notes.Items.Count);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void EscapeAndEnterBothCloseItBecauseThereIsNothingToConfirm()
    {
        UIThread.Run(() =>
        {
            GuideDialog dialog = new(Topic());

            Button close = Button(dialog, "CloseButton");

            Assert.True(close.IsCancel);
            Assert.True(close.IsDefault);
            Assert.False(dialog.ShowInTaskbar);
            Assert.Equal(ResizeMode.NoResize, dialog.ResizeMode);
            Assert.Equal(WindowStyle.None, dialog.WindowStyle);
        });
    }

    [Fact]
    public void EveryNoteReallyInflatesIntoAReadingBlockWithItsBodyShowing()
    {
        UIThread.Run(() =>
        {
            GuideDialog dialog = new(Topic());

            foreach (string source in Dictionaries)
            {
                dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(source) });
            }

            dialog.Resources.MergedDictionaries.Add(
                global::TY.Framework.Appearance.Typography.TypographyScale.CreateResources(
                    new global::TY.Framework.Appearance.Typography.TypographyOptions()));

            try
            {
                dialog.Show();
                dialog.UpdateLayout();

                ItemsControl notes = (ItemsControl)dialog.FindName("NoteList");
                global::TY.Framework.UI.Controls.FormField[] fields =
                    [.. Descendants<global::TY.Framework.UI.Controls.FormField>(notes)];

                Assert.Equal(2, fields.Length);
                Assert.All(fields, field => Assert.True(field.IsArticle, "功能介绍的小节没有走阅览式的那一档"));

                string[] bodies =
                [
                    .. fields
                        .SelectMany(Descendants<TextBlock>)
                        .Select(text => text.Text)
                        .Where(text => text.Length > 0)
                ];

                Assert.Contains("端点类型", bodies);
                Assert.Contains("地址从哪来，不是哪家厂商", bodies);
                Assert.Contains("按当前账户加密后存盘", bodies);
            }
            finally
            {
                dialog.Close();
            }
        });
    }

    [Fact]
    public void ALongGuideScrollsInsteadOfGrowingPastTheScreen()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("ScrollViewer", xaml, StringComparison.Ordinal);
        Assert.Contains("VerticalScrollBarVisibility=\"Auto\"", xaml, StringComparison.Ordinal);
        Assert.Contains("MaxHeight=", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void ItWearsThePaletteExactlyLikeTheOtherTwoDialogs()
    {
        string xaml = File.ReadAllText(DialogXamlPath());

        Assert.Contains("{DynamicResource ShellPopupBrush}", xaml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource ShellBackgroundGradientBrush}", xaml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource ShellContentGlassBrush}", xaml, StringComparison.Ordinal);
        Assert.Contains("{DynamicResource AppScale}", xaml, StringComparison.Ordinal);

        Assert.DoesNotContain("#", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("White", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Black", xaml, StringComparison.Ordinal);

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
    public void AnEmptyTopicIsRefusedBeforeAnyWindowGetsBuilt()
    {
        RecordingLogger<DialogGuide> log = new();
        DialogGuide guide = new(log);

        guide.Show(new GuideTopic("空的", []));

        Assert.NotEmpty(log.Messages);
    }

    [Fact]
    public void ATopicKnowsWhetherItHasAnythingToSay()
    {
        Assert.True(new GuideTopic("空的", []).IsEmpty);
        Assert.False(Topic().IsEmpty);
    }

    private static GuideTopic Topic()
    {
        return new GuideTopic(
            "模型配置",
            [
                new GuideNote("端点类型", "地址从哪来，不是哪家厂商"),
                new GuideNote("密钥", "按当前账户加密后存盘")
            ]);
    }

    private static System.Collections.Generic.IEnumerable<TFound> Descendants<TFound>(DependencyObject root)
        where TFound : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is TFound match)
            {
                yield return match;
            }

            foreach (TFound nested in Descendants<TFound>(child))
            {
                yield return nested;
            }
        }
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
                "Guides",
                "GuideDialog.xaml");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 GuideDialog.xaml");
    }

    private static string Text(GuideDialog dialog, string name)
    {
        return ((TextBlock)dialog.FindName(name)).Text;
    }

    private static Button Button(GuideDialog dialog, string name)
    {
        return (Button)dialog.FindName(name);
    }
}
