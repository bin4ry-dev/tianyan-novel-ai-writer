using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Modules.Assistant.Models;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Modules.Assistant.Models;

public class EndpointsPageTests
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    [Fact]
    public void ThePageInflatesWithEveryResourceAndStaticTextResolved()
    {
        UIThread.Run(() =>
        {
            using ModelsFixture fixture = new();

            EndpointsPage page = Page(fixture);

            page.Measure(new Size(900, 1600));
            page.Arrange(new Rect(0, 0, 900, 1600));
            page.UpdateLayout();

            Assert.NotNull(page.Content);
        });
    }

    [Fact]
    public async Task EveryModelRowCarriesItsOwnTestAndDeleteButtons()
    {
        await UIThread.RunAsync(async () =>
        {
            using ModelsFixture fixture = new();

            await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

            EndpointsPage page = Page(fixture);
            EndpointsViewModel viewModel = (EndpointsViewModel)page.DataContext;

            await viewModel.LoadCommand.ExecuteAsync(null);

            page.Measure(new Size(900, 1600));
            page.Arrange(new Rect(0, 0, 900, 1600));
            page.UpdateLayout();

            ModelItem row = Assert.Single(viewModel.Listing.Catalog.Page);

            Assert.True(viewModel.RemoveModelCommand.CanExecute(row));
            Assert.True(viewModel.TestModelCommand.CanExecute(row));
        });
    }

    [Fact]
    public async Task EveryModelSwitchKeepsEightPixelSidePadding()
    {
        await Shown(1000);
        await Shown(760);
    }

    private static async Task Shown(double width)
    {
        await UIThread.RunAsync(async () =>
        {
            using ModelsFixture fixture = new();

            await fixture.EnableProviderAsync("deepseek", "deepseek-v4-pro");

            ModelsOptions options = fixture.Options.Current;
            options.Models.Add(new ModelRow
            {
                ProviderKey = "deepseek",
                Id = "deepseek-v4-flash",
                IsEnabled = true
            });
            await fixture.Options.SaveAsync(options);

            EndpointsPage page = Page(fixture);
            EndpointsViewModel viewModel = (EndpointsViewModel)page.DataContext;

            await viewModel.LoadCommand.ExecuteAsync(null);

            Window window = new()
            {
                Width = width,
                Height = 1600,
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

                ListBox list = Descendants<ListBox>(page).Single();

                Aligned(list);

                viewModel.Listing.Catalog.ToggleLayoutCommand.Execute(null);
                window.UpdateLayout();

                Aligned(list);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ModelSwitchesAndPurposeSelectionsSaveImmediatelyWithoutASectionButton()
    {
        string xaml = File.ReadAllText(PageXamlPath());

        Assert.Contains("Command=\"{Binding DataContext.ToggleModelCommand", xaml);
        Assert.Contains("SelectionCommand.Command", xaml);
        Assert.Contains("ApplyAssignmentCommand", xaml);
        Assert.DoesNotContain("Command=\"{Binding SaveCommand}\"", xaml);
    }

    private static string PageXamlPath()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = Path.Combine(
                directory.FullName,
                "Modules",
                "Assistant",
                "Models",
                "Pages",
                "Endpoints",
                "EndpointsPage.xaml");

            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("未找到 EndpointsPage.xaml");
    }

    private static void Aligned(ListBox list)
    {
        ListBoxItem[] rows = [.. Realized(list)];

        Assert.NotEmpty(rows);

        foreach (ListBoxItem row in rows)
        {
            CheckBox toggle = Descendants<CheckBox>(row).Single();
            double gap = row.ActualWidth - Right(toggle, row);

            Assert.Equal(8d, gap, 1d);
        }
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

    private static EndpointsPage Page(ModelsFixture fixture)
    {
        return new EndpointsPage(new EndpointsViewModel(
            fixture.Session(),
            fixture.Input,
            fixture.Confirm,
            new RecordingLogger<EndpointsViewModel>()));
    }
}
