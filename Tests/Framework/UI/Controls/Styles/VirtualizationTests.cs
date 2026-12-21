using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Xml.Linq;
using Xunit;

namespace TY.Tests.Framework.UI.Styles;

public class VirtualizationTests
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    [Fact]
    public void NoStyleTurnsOffVirtualizationOrItemScrolling()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            List<string> offenders = [];

            foreach (string source in Dictionaries)
            {
                ResourceDictionary dictionary = new() { Source = new Uri(source) };

                foreach (object key in dictionary.Keys)
                {
                    if (dictionary[key] is not Style style)
                    {
                        continue;
                    }

                    foreach (Setter setter in style.Setters.OfType<Setter>())
                    {
                        if (IsDisabled(setter, VirtualizingPanel.IsVirtualizingProperty)
                            || IsDisabled(setter, ScrollViewer.CanContentScrollProperty))
                        {
                            offenders.Add($"{source} :: {key} :: {setter.Property.Name}");
                        }
                    }
                }
            }

            Assert.Empty(offenders);
        });
    }

    [Fact]
    public void ListStylesKeepTheirVirtualizingPanel()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml")
            };

            string[] listStyles = ["SidePanelListStyle", "LeftBarListStyle"];

            foreach (string key in listStyles)
            {
                Style style = Assert.IsType<Style>(shell[key]);

                Assert.DoesNotContain(
                    style.Setters.OfType<Setter>(),
                    setter => setter.Property == ItemsControl.ItemsPanelProperty);
            }
        });
    }

    [Fact]
    public void MessageListVirtualizesWithRecycling()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml")
            };

            Style style = Assert.IsType<Style>(shell["MessageListStyle"]);

            Assert.Equal(true, Value(style, VirtualizingPanel.IsVirtualizingProperty));
            Assert.Equal(VirtualizationMode.Recycling, Value(style, VirtualizingPanel.VirtualizationModeProperty));
            Assert.Equal(ScrollUnit.Pixel, Value(style, VirtualizingPanel.ScrollUnitProperty));
        });
    }

    [Fact]
    public void FormListStyleIsHeightBoundedAndVirtualizing()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml")
            };

            Style style = Assert.IsType<Style>(shell["FormListStyle"]);

            double maxHeight = Assert.IsType<double>(Value(style, FrameworkElement.MaxHeightProperty));

            Assert.True(double.IsFinite(maxHeight) && maxHeight > 0);
            Assert.Equal(true, Value(style, VirtualizingPanel.IsVirtualizingProperty));
            Assert.Equal(VirtualizationMode.Recycling, Value(style, VirtualizingPanel.VirtualizationModeProperty));
        });
    }

    [Fact]
    public void ComposerModelPickersVirtualizeTheirGrowingCandidateLists()
    {
        string root = SourceRoot();
        XDocument document = XDocument.Load(
            Path.Combine(root, "Framework", "UI", "Chat", "Composer", "ComposerBar.xaml"));

        XElement[] pickers =
        [
            .. document.Descendants()
                .Where(element =>
                    element.Name.LocalName == "ComboBox"
                    && (element.Attribute("ItemsSource")?.Value ?? string.Empty).Contains(
                        "Candidates",
                        StringComparison.Ordinal))
        ];

        Assert.Equal(6, pickers.Length);

        foreach (XElement picker in pickers)
        {
            Assert.Equal("320", picker.Attribute("MaxDropDownHeight")?.Value);

            XElement panel = Assert.Single(
                picker.Descendants(),
                element => element.Name.LocalName == "VirtualizingStackPanel");

            Assert.Equal("Recycling", panel.Attribute("VirtualizationMode")?.Value);
        }
    }

    [Fact]
    public void EveryItemsControlDeclaresAFixedPanelLayout()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = ShellStyles();
            List<string> offenders = [];

            foreach (string file in MarkupFiles())
            {
                foreach (XElement element in Elements(file, "ItemsControl"))
                {
                    bool inline = element.Elements()
                        .Any(child => child.Name.LocalName == "ItemsControl.ItemsPanel");

                    bool styled = Value(StyleOf(element, shell), ItemsControl.ItemsPanelProperty)
                        is ItemsPanelTemplate;

                    if (!inline && !styled)
                    {
                        offenders.Add($"{Path.GetFileName(file)} :: ItemsControl 没有声明 ItemsPanel");
                    }
                }
            }

            Assert.Empty(offenders);
        });
    }

    [Fact]
    public void EveryTreeViewOptsIntoVirtualization()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = ShellStyles();
            List<string> offenders = [];

            foreach (string file in MarkupFiles())
            {
                foreach (XElement element in Elements(file, "TreeView"))
                {
                    bool inline = Attribute(element, "VirtualizingPanel.IsVirtualizing") == "True";
                    bool styled = Value(StyleOf(element, shell), VirtualizingPanel.IsVirtualizingProperty) is true;

                    if (!inline && !styled)
                    {
                        offenders.Add($"{Path.GetFileName(file)} :: TreeView 没有开启虚拟化");
                    }
                }
            }

            Assert.Empty(offenders);
        });
    }

    [Fact]
    public void CollectionControlsInsideScrollRegionsAreHeightBounded()
    {
        TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary shell = ShellStyles();
            List<string> offenders = [];

            foreach (string file in MarkupFiles())
            {
                foreach (XElement element in Descendants(file))
                {
                    if (!CollectionControls.Contains(element.Name.LocalName))
                    {
                        continue;
                    }

                    bool scrolled = element.Ancestors().Any(IsScrollRegion);

                    if (scrolled && !IsHeightBounded(element, shell))
                    {
                        offenders.Add($"{Path.GetFileName(file)} :: {element.Name.LocalName} 在滚动区里没有高度上限");
                    }
                }
            }

            Assert.Empty(offenders);
        });
    }

    private static readonly string[] CollectionControls = ["ListBox", "ListView", "TreeView", "DataGrid"];

    private static readonly string[] ScrollRegions = ["ScrollViewer", "PageBody"];

    private static bool IsScrollRegion(XElement element)
    {
        if (!ScrollRegions.Contains(element.Name.LocalName))
        {
            return false;
        }

        return Attribute(element, "Fill") != "True";
    }

    private static bool IsHeightBounded(XElement element, ResourceDictionary styles)
    {
        if (IsPositiveNumber(Attribute(element, "MaxHeight")) || IsPositiveNumber(Attribute(element, "Height")))
        {
            return true;
        }

        Style? style = StyleOf(element, styles);

        return IsPositiveDouble(Value(style, FrameworkElement.MaxHeightProperty))
            || IsPositiveDouble(Value(style, FrameworkElement.HeightProperty));
    }

    private static bool IsPositiveNumber(string? text)
    {
        return double.TryParse(text, out double value) && value > 0;
    }

    private static bool IsPositiveDouble(object? candidate)
    {
        return candidate is double value && double.IsFinite(value) && value > 0;
    }

    private static Style? StyleOf(XElement element, ResourceDictionary styles)
    {
        string reference = Attribute(element, "Style") ?? string.Empty;

        if (!reference.StartsWith('{') || !reference.EndsWith('}'))
        {
            return null;
        }

        string key = reference.Trim('{', '}').Split(' ').Last();

        return styles.Contains(key) ? styles[key] as Style : null;
    }

    private static string? Attribute(XElement element, string name)
    {
        return element.Attributes()
            .FirstOrDefault(attribute => attribute.Name.LocalName == name)?
            .Value;
    }

    private static IEnumerable<XElement> Elements(string file, string localName)
    {
        return Descendants(file).Where(element => element.Name.LocalName == localName);
    }

    private static IEnumerable<XElement> Descendants(string file)
    {
        return XDocument.Load(file).Descendants();
    }

    private static ResourceDictionary ShellStyles()
    {
        return new ResourceDictionary { Source = new Uri(Dictionaries[0]) };
    }

    private static IReadOnlyList<string> MarkupFiles()
    {
        string root = SourceRoot();

        string[] files =
        [
            .. Directory.GetFiles(Path.Combine(root, "Core"), "*.xaml", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Framework"), "*.xaml", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Modules"), "*.xaml", SearchOption.AllDirectories)
        ];

        Assert.NotEmpty(files);

        return files;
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

    private static object? Value(Style? style, DependencyProperty property)
    {
        return style?.Setters.OfType<Setter>().FirstOrDefault(setter => setter.Property == property)?.Value;
    }

    private static bool IsDisabled(Setter setter, DependencyProperty property)
    {
        return setter.Property == property && setter.Value is false;
    }
}

public sealed record TreeSample(string Name, List<TreeSample> Children);
