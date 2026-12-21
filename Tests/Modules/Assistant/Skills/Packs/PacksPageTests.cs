using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.UI.Controls;
using global::TY.Modules.Assistant.Skills;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Assistant.Skills;

public class PacksPageTests
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    [Fact]
    public Task EveryRowCentersTheSwitchAndKeepsEightPixelSidePadding()
    {
        return Shown((page, viewModel, window) =>
        {
            ListBox list = Descendants<ListBox>(page).First();

            Aligned(list);

            viewModel.Packs.View.ToggleLayoutCommand.Execute(null);

            window.UpdateLayout();

            Aligned(list);
        });
    }

    [Fact]
    public Task TwoColumnsSplitTheRowEvenlyAndOneColumnFillsIt()
    {
        return Shown((page, viewModel, window) =>
        {
            ListBox list = Descendants<ListBox>(page).First();

            Assert.True(viewModel.Packs.View.IsTwoColumns);

            foreach (ListBoxItem row in Realized(list))
            {
                Assert.Equal((Host(list).ActualWidth / 2) - 4, row.ActualWidth, 1d);
            }

            viewModel.Packs.View.ToggleLayoutCommand.Execute(null);

            window.UpdateLayout();

            Assert.Equal(Host(list).ActualWidth - 4, Realized(list).First().ActualWidth, 1d);
        });
    }

    [Fact]
    public Task TheListAndThePreviewSplitThePageHeightEvenly()
    {
        return Shown((page, viewModel, window) =>
        {
            FormSection[] sections = [.. Descendants<FormSection>(page)];

            Assert.Equal(2, sections.Length);
            Assert.Equal(sections[0].ActualHeight, sections[1].ActualHeight, 1d);
            Assert.True(sections[0].ActualHeight > 200d, $"区块高度只有 {sections[0].ActualHeight:F1}");
        });
    }

    private static void Aligned(ListBox list)
    {
        ListBoxItem[] rows = [.. Realized(list)];

        Assert.NotEmpty(rows);

        foreach (ListBoxItem row in rows)
        {
            CheckBox toggle = Descendants<CheckBox>(row).Single();
            TextBlock label = Descendants<TextBlock>(toggle).Single();
            Border box = Descendants<Border>(toggle).First();

            double middle = row.ActualHeight / 2d;

            double[] offsets =
            [
                Middle(toggle, row) - middle,
                Middle(label, row) - middle,
                Middle(box, row) - middle
            ];

            Assert.True(
                offsets.All(offset => Math.Abs(offset) <= 0.5d),
                $"启用没有在当前条目垂直居中：勾选框 {offsets[0]:F2}，文字 {offsets[1]:F2}，方框 {offsets[2]:F2}");

            Assert.Equal(
                8d,
                row.ActualWidth - Right(toggle, row),
                1d);
        }
    }

    private static async Task Shown(Action<PacksPage, PacksViewModel, Window> probe)
    {
        await UIThread.RunAsync(async () =>
        {
            using SkillsFixture fixture = new();

            await fixture.Library.CreateAsync("我的润色包", global::TY.Modules.Assistant.Prompts.PromptScopes.Generate);
            await fixture.Library.CreateAsync("我的生成包", global::TY.Modules.Assistant.Prompts.PromptScopes.Generate);

            PacksViewModel viewModel = fixture.Packs();
            PacksPage page = new(viewModel);

            await viewModel.LoadCommand.ExecuteAsync(null);

            viewModel.SwitchCommand.Execute(null);

            Window window = new()
            {
                Width = 1000,
                Height = 800,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = page
            };

            foreach (string source in Dictionaries)
            {
                window.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(source) });
            }

            window.Resources.MergedDictionaries.Add(
                global::TY.Framework.Appearance.Typography.TypographyScale.CreateResources(
                    new global::TY.Framework.Appearance.Typography.TypographyOptions()));

            window.SetResourceReference(Control.FontFamilyProperty, "AppFontFamily");
            window.SetResourceReference(Control.FontSizeProperty, "AppFontSize");
            window.SetResourceReference(Control.FontWeightProperty, "AppFontWeight");

            try
            {
                window.Show();
                window.UpdateLayout();

                probe(page, viewModel, window);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Panel Host(ListBox list)
    {
        DependencyObject container = list.ItemContainerGenerator.ContainerFromIndex(0);

        return Assert.IsAssignableFrom<Panel>(VisualTreeHelper.GetParent(container));
    }

    private static IEnumerable<ListBoxItem> Realized(ListBox list)
    {
        for (int index = 0; index < list.Items.Count; index++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(index) is ListBoxItem row)
            {
                yield return row;
            }
        }
    }

    private static double Middle(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).Y + (element.ActualHeight / 2);
    }

    private static double Right(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).X + element.ActualWidth;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                yield return match;
            }

            foreach (T nested in Descendants<T>(child))
            {
                yield return nested;
            }
        }
    }
}
