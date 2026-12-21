using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using global::TY.Framework.UI.Collections;
using global::TY.Tests.Framework.UI;
using Xunit;

namespace TY.Tests.Framework.UI.Collections;

public class PagerTests
{
    [Fact]
    public void ThePagerOwnsTheListAndThePaginationBar()
    {
        UIThread.Run(() =>
        {
            PagedView<string> view = Rows();
            Pager pager = new() { View = view };
            (ListBox list, _) = Parts(pager);

            Assert.Same(view, pager.View);
            Assert.Equal(10, list.Items.Count);
            Assert.Equal(360d, list.Height);
            Assert.Equal(2, Assert.IsType<UniformGrid>(Panel(list)).Columns);
        });
    }

    [Fact]
    public void ThePagerChangesItsPanelAndPageSizeTogether()
    {
        UIThread.Run(() =>
        {
            PagedView<string> view = Rows();
            Pager pager = new() { View = view };
            (ListBox list, _) = Parts(pager);

            view.ToggleLayoutCommand.Execute(null);
            pager.UpdateLayout();

            UniformGrid panel = Assert.IsType<UniformGrid>(Panel(list));

            Assert.Equal(1, panel.Columns);
            Assert.Equal(5, panel.Rows);
            Assert.Equal(5, view.PageSize);
            Assert.Equal(5, list.Items.Count);
        });
    }

    [Fact]
    public void ThePagerKeepsFiveRowsWhenTheSourceIsEmpty()
    {
        UIThread.Run(() =>
        {
            PagedView<string> view = new(value => value);
            view.Reset([]);

            Pager pager = new() { View = view };
            (ListBox list, _) = Parts(pager);

            Assert.Empty(list.Items);
            Assert.Equal(360d, list.Height);
            Assert.Equal(5, Assert.IsType<UniformGrid>(Panel(list)).Rows);
        });
    }

    [Fact]
    public void EveryPagedRowKeepsALightSurfaceAndDarkensOnHover()
    {
        System.Xml.Linq.XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        System.Xml.Linq.XDocument document = System.Xml.Linq.XDocument.Load(PagerXaml());
        System.Xml.Linq.XElement style = document
            .Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(x + "Key") == "PagerItemStyle");
        System.Xml.Linq.XElement surface = style
            .Descendants(presentation + "Border")
            .Single(element => (string?)element.Attribute(x + "Name") == "Surface");
        System.Xml.Linq.XElement hover = style
            .Descendants(presentation + "Trigger")
            .Single(element =>
                (string?)element.Attribute("Property") == "IsMouseOver"
                && (string?)element.Attribute("Value") == "True");
        System.Xml.Linq.XElement hoverBackground = hover
            .Elements(presentation + "Setter")
            .Single(element => (string?)element.Attribute("Property") == "Background");

        Assert.Equal(
            "{DynamicResource ShellSelectionHoverBrush}",
            (string?)surface.Attribute("Background"));
        Assert.Equal(
            "{DynamicResource ShellSelectionBrush}",
            (string?)hoverBackground.Attribute("Value"));
    }

    [Fact]
    public void PagedRowsUseEightPixelHorizontalPadding()
    {
        System.Xml.Linq.XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        System.Xml.Linq.XElement style = System.Xml.Linq.XDocument
            .Load(PagerXaml())
            .Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(x + "Key") == "PagerItemStyle");

        Assert.Equal(
            "8,3,8,3",
            (string?)style
                .Elements(presentation + "Setter")
                .Single(element => (string?)element.Attribute("Property") == "Padding")
                .Attribute("Value"));
    }

    [Fact]
    public void PagedRowsUseTheSameFourPixelGapVerticallyAndBetweenColumns()
    {
        System.Xml.Linq.XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        System.Xml.Linq.XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        System.Xml.Linq.XElement style = System.Xml.Linq.XDocument
            .Load(PagerXaml())
            .Descendants(presentation + "Style")
            .Single(element => (string?)element.Attribute(x + "Key") == "PagerItemStyle");

        Assert.Equal(
            "2",
            (string?)style
                .Elements(presentation + "Setter")
                .Single(element => (string?)element.Attribute("Property") == "Margin")
                .Attribute("Value"));
    }

    [Fact]
    public void ThePagerForwardsWheelInputAtItsBoundary()
    {
        string xaml = System.IO.File.ReadAllText(PagerXaml());

        Assert.Contains("PreviewMouseWheel=\"OnRowsPreviewMouseWheel\"", xaml);
        Assert.NotNull(typeof(Pager).GetMethod(
            "OnRowsPreviewMouseWheel",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic));
    }

    private static string PagerXaml()
    {
        System.IO.DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            string candidate = System.IO.Path.Combine(
                directory.FullName,
                "Framework",
                "UI",
                "Collections",
                "Pager.xaml");

            if (System.IO.File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new System.IO.FileNotFoundException("Framework\\UI\\Collections\\Pager.xaml");
    }

    private static (ListBox List, StackPanel Strip) Parts(Pager pager)
    {
        Grid grid = Assert.IsType<Grid>(pager.Content);
        return (Assert.IsType<ListBox>(grid.Children[0]), Assert.IsType<StackPanel>(grid.Children[1]));
    }

    private static PagedView<string> Rows()
    {
        PagedView<string> view = new(value => value);

        view.Reset(Enumerable.Range(1, 25).Select(index => "行 " + index));

        return view;
    }

    private static Panel? Panel(ListBox list)
    {
        return list.ItemsPanel?.LoadContent() as Panel;
    }
}
