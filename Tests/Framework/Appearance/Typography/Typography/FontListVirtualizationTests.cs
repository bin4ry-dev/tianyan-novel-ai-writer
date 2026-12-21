using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using global::TY.Framework.Appearance.Typography;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.Appearance.Typography;

public class FontListVirtualizationTests
{
    private const int Items = 400;

    [Fact]
    public void ADeclaredVirtualizingPanelKeepsAFourHundredItemDropDownCheap()
    {
        UIThread.Run(() =>
        {
            ComboBox box = NewFontBox(virtualizing: true);
            Window window = OffscreenWindow(box);

            try
            {
                Open(window, box);

                Assert.InRange(Realized(box), 1, Items / 4);
                Assert.IsType<VirtualizingStackPanel>(ItemsHost(box));
            }
            finally
            {
                box.IsDropDownOpen = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void WithoutADeclaredPanelTheDropDownRealizesEverything()
    {
        UIThread.Run(() =>
        {
            ComboBox box = NewFontBox(virtualizing: false);
            Window window = OffscreenWindow(box);

            try
            {
                Open(window, box);

                Assert.Equal(Items, Realized(box));
                Assert.IsNotType<VirtualizingStackPanel>(ItemsHost(box));
            }
            finally
            {
                box.IsDropDownOpen = false;
                window.Close();
            }
        });
    }

    [Fact]
    public void BothFontPickersOnThePageDeclareThatPanel()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        XElement page = XElement.Load(Path.Combine(
            SourceRoot(),
            "Framework",
            "Appearance",
            "Typography",
            "Pages",
            "Typography",
            "TypographyPage.xaml"));

        List<XElement> pickers =
        [
            .. page.Descendants(presentation + "ComboBox")
                .Where(box => (box.Attribute("ItemsSource")?.Value ?? string.Empty).Contains("Visible", StringComparison.Ordinal))
        ];

        Assert.Equal(2, pickers.Count);

        foreach (XElement picker in pickers)
        {
            Assert.Single(picker.Descendants(presentation + "VirtualizingStackPanel"));
        }
    }

    private static ComboBox NewFontBox(bool virtualizing)
    {
        List<FontChoice> choices =
        [
            .. Enumerable.Range(0, Items).Select(index =>
                new FontChoice($"字体 {index}", $"Family {index}", SystemFonts.MessageFontFamily))
        ];

        ComboBox box = new()
        {
            ItemsSource = choices,
            DisplayMemberPath = nameof(FontChoice.Name),
            SelectedValuePath = nameof(FontChoice.Value),
            MaxDropDownHeight = 320,
            Width = 260
        };

        if (virtualizing)
        {
            box.ItemsPanel = VirtualizingPanelTemplate();
        }

        return box;
    }

    private static ItemsPanelTemplate VirtualizingPanelTemplate()
    {
        FrameworkElementFactory panel = new(typeof(VirtualizingStackPanel));

        panel.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);

        return new ItemsPanelTemplate(panel);
    }

    private static void Open(Window window, ComboBox box)
    {
        window.Show();
        window.UpdateLayout();

        box.IsDropDownOpen = true;
        window.UpdateLayout();
        box.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private static int Realized(ComboBox box)
    {
        return Enumerable
            .Range(0, Items)
            .Count(index => box.ItemContainerGenerator.ContainerFromIndex(index) is not null);
    }

    private static Panel? ItemsHost(ComboBox box)
    {
        DependencyObject? first = box.ItemContainerGenerator.ContainerFromIndex(0);

        return first is null ? null : VisualTreeHelper.GetParent(first) as Panel;
    }

    private static Window OffscreenWindow(object content)
    {
        return new Window
        {
            Width = 400,
            Height = 500,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = content
        };
    }

    private static string SourceRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Core", "App", "天衍.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("未找到源码根目录，页面结构扫描无法进行");
    }
}
