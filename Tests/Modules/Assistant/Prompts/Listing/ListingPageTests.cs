using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.UI.Controls;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Assistant.Prompts;

public class ListingPageTests
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    [Fact]
    public Task TheCategoryDropdownAndSearchBoxShareOneHeight()
    {
        return Shown((page, viewModel, window) =>
        {
            ComboBox combo = Descendants<ComboBox>(page).First();
            TextBox search = Descendants<TextBox>(page).First();

            Assert.Equal(combo.ActualHeight, search.ActualHeight, 0.5d);
        });
    }

    [Fact]
    public Task EveryRowCentersTheSwitchAndKeepsEightPixelSidePadding()
    {
        return Shown((page, viewModel, window) =>
        {
            ListBox list = Descendants<ListBox>(page).First();

            Aligned(list);

            viewModel.Prompts.View.ToggleLayoutCommand.Execute(null);

            window.UpdateLayout();

            Aligned(list);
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

    [Fact]
    public Task TwoColumnsSplitTheRowEvenlyAndOneColumnFillsIt()
    {
        return Shown((page, viewModel, window) =>
        {
            ListBox list = Descendants<ListBox>(page).First();

            Assert.True(viewModel.Prompts.View.IsTwoColumns);

            foreach (ListBoxItem row in Realized(list))
            {
                Assert.Equal((Host(list).ActualWidth / 2) - 4, row.ActualWidth, 1d);
            }

            viewModel.Prompts.View.ToggleLayoutCommand.Execute(null);

            window.UpdateLayout();

            Assert.Equal(Host(list).ActualWidth - 4, Realized(list).First().ActualWidth, 1d);
        });
    }

    [Fact]
    public Task TheGapBetweenColumnsMatchesTheGapBetweenRows()
    {
        return Shown((page, viewModel, window) =>
        {
            ListBox list = Descendants<ListBox>(page).First();
            ListBoxItem[] rows = [.. Realized(list)];
            Panel host = Host(list);

            Assert.True(rows.Length >= 4);

            double horizontal = Left(rows[1], host) - Right(rows[0], host);
            double vertical = Top(rows[2], host) - Bottom(rows[0], host);

            Assert.Equal(4d, horizontal, 0.5d);
            Assert.Equal(4d, vertical, 0.5d);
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

    [Fact]
    public Task TheEnableToggleIsLiveOnUserRowsJustLikeBuiltIns()
    {
        return Shown(
            1000d,
            viewModel => viewModel.Session.CreateAsync("我的角色手法", "Character", "自己的角色写法"),
            (page, viewModel, window) =>
            {
                viewModel.SwitchCommand.Execute(null);

                window.UpdateLayout();

                ListBox list = Descendants<ListBox>(page).First();
                ListBoxItem row = Realized(list).Single();
                CheckBox toggle = Descendants<CheckBox>(row).Single();

                Assert.False(viewModel.Prompts.View.Page.Single().IsBuiltIn);
                Assert.True(toggle.IsEnabled);
            });
    }

    private static async Task Shown(Action<ListingPage, ListingViewModel, Window> probe)
    {
        await Shown(1000d, probe);
        await Shown(760d, probe);
    }

    private static Task Shown(double width, Action<ListingPage, ListingViewModel, Window> probe)
    {
        return Shown(width, null, probe);
    }

    private static async Task Shown(
        double width,
        Func<ListingViewModel, Task>? prepare,
        Action<ListingPage, ListingViewModel, Window> probe)
    {
        await UIThread.RunAsync(async () =>
        {
            using PromptsFixture fixture = new();

            ListingViewModel viewModel = fixture.Listing();
            ListingPage page = new(viewModel);

            if (prepare is not null)
            {
                await prepare(viewModel);
            }

            await viewModel.LoadCommand.ExecuteAsync(null);

            Window window = new()
            {
                Width = width,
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

    private static double Left(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).X;
    }

    private static double Top(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).Y;
    }

    private static double Right(FrameworkElement element, Visual root)
    {
        return Left(element, root) + element.ActualWidth;
    }

    private static double Bottom(FrameworkElement element, Visual root)
    {
        return Top(element, root) + element.ActualHeight;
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
