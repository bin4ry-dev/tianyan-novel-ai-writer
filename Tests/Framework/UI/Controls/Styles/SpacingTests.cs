using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Xml;
using System.Xml.Linq;
using global::TY.Framework.UI.Controls;
using Xunit;

namespace TY.Tests.Framework.UI.Styles;

public class SpacingTests
{
    private static XNamespace Presentation => "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void PageEdgesMeasureTheSameOnAllFourSides()
    {
        Thickness page = Thickness(Setter(Control(nameof(PageBody)), "Padding"));
        Thickness section = Thickness(Setter(Control(nameof(FormSection)), "Margin"));

        Assert.Equal(page.Left, page.Right);
        Assert.Equal(page.Left, page.Top);
        Assert.Equal(page.Left, page.Bottom + section.Bottom);
        Assert.Equal(0, section.Left + section.Top + section.Right);
    }

    [Fact]
    public void FormSectionPadsEnoughOnTopToKeepItsFloatingHeaderOffTheFirstRow()
    {
        XElement style = Control(nameof(FormSection));

        Thickness padding = Thickness(Setter(style, "Padding"));

        double lifted = -Thickness(style
            .Descendants(Presentation + "Border")
            .Select(border => border.Attribute("Margin")?.Value)
            .Single(margin => margin is not null && margin.Contains('-', StringComparison.Ordinal))!).Top;

        Assert.Equal(padding.Left, padding.Right);
        Assert.Equal(padding.Left, padding.Bottom);
        Assert.Equal(padding.Left + lifted, padding.Top);
    }

    [Fact]
    public void HintAndStatusTextLeaveTheirSpacingToTheStyle()
    {
        List<string> offenders = [];

        foreach (string file in Pages())
        {
            foreach (XElement text in Elements(file, "TextBlock"))
            {
                string styled = Attribute(text, "Style") ?? string.Empty;

                if (!styled.Contains("PageHintTextStyle", StringComparison.Ordinal)
                    && !styled.Contains("PageStatusTextStyle", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (string owned in new[] { "TextWrapping" })
                {
                    if (Attribute(text, owned) is { } value)
                    {
                        offenders.Add($"{Path.GetFileName(file)} :: 提示文字自己写了 {owned}=\"{value}\"");
                    }
                }

                if (Attribute(text, "Margin") is { } margin && IsVertical(Thickness(margin)))
                {
                    offenders.Add($"{Path.GetFileName(file)} :: 提示文字自己写了纵向间距 Margin=\"{margin}\"");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void SectionLevelItemListsUseTheSharedRowStyle()
    {
        List<string> offenders = [];

        foreach (string file in Pages())
        {
            foreach (XElement section in Elements(file, "FormSection"))
            {
                if (Content(section) is not { } content || content.Name.LocalName != "ItemsControl")
                {
                    continue;
                }

                bool sharedRowStyle = (Attribute(content, "Style") ?? string.Empty)
                    .Contains("FormRowsStyle", StringComparison.Ordinal);

                bool flowPanel = content
                    .Descendants()
                    .Any(element => element.Name.LocalName == nameof(FormFlowPanel));

                if (!sharedRowStyle && !flowPanel)
                {
                    offenders.Add($"{Path.GetFileName(file)} :: 分区里的行列表既没挂 FormRowsStyle 也没用 FormFlowPanel");
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void TheFieldStackTakesBackExactlyWhatTheFirstFieldAdds()
    {
        Thickness field = Thickness(Setter(Control(nameof(FormField)), "Margin"));
        Thickness stack = Thickness(Setter(Keyed("FormFieldsStyle"), "Margin"));

        Assert.Equal(-field.Top, stack.Top);
        Assert.Equal(0, stack.Left + stack.Right + stack.Bottom);
        Assert.Equal(0, field.Left + field.Right + field.Bottom);
    }

    [Fact]
    public void ASectionThatStartsWithAFieldTakesBackThatFieldsTopMargin()
    {
        List<string> offenders = [];

        foreach (string file in Pages())
        {
            foreach (XElement section in Elements(file, "FormSection"))
            {
                if (Content(section) is not { } content)
                {
                    continue;
                }

                if (content.Name.LocalName == nameof(FormField))
                {
                    if (Attribute(content, "Margin") != "0")
                    {
                        offenders.Add($"{Path.GetFileName(file)} :: 分区上的头一个字段没写 Margin=\"0\"，"
                            + "它自带的上边距会叠在卡片内边距上");
                    }

                    continue;
                }

                if (content.Name.LocalName is not ("StackPanel" or "Grid"))
                {
                    continue;
                }

                bool offsets = (Attribute(content, "Style") ?? string.Empty)
                    .Contains("FormFieldsStyle", StringComparison.Ordinal);

                if (Bearer(section) is { } bearer)
                {
                    if (!offsets)
                    {
                        offenders.Add($"{Path.GetFileName(file)}({Line(content)}) :: "
                            + $"「{bearer.Name.LocalName}」带着上边距，装它的那一摊却没挂 FormFieldsStyle，顶部会多出一截");
                    }
                }
                else if (offsets)
                {
                    offenders.Add($"{Path.GetFileName(file)}({Line(content)}) :: "
                        + "这一摊挂了 FormFieldsStyle，而头一件本身不带上边距，顶部会被吃掉");
                }
            }
        }

        Assert.True(offenders.Count == 0, string.Join("\n", offenders));
    }

    private static XElement? Bearer(XElement host)
    {
        if (Content(host) is not { } first)
        {
            return null;
        }

        if (BringsTopMargin(first))
        {
            return first;
        }

        return first.Name.LocalName is "Grid" or "StackPanel" or "Border" or "WrapPanel" or "DockPanel"
            ? Bearer(first)
            : null;
    }

    private static bool BringsTopMargin(XElement element)
    {
        if (element.Name.LocalName == nameof(FormField))
        {
            return Attribute(element, "Margin") != "0";
        }

        string styled = Attribute(element, "Style") ?? string.Empty;

        if (styled.Contains("PageHintTextStyle", StringComparison.Ordinal)
            || styled.Contains("PageStatusTextStyle", StringComparison.Ordinal))
        {
            return true;
        }

        return Attribute(element, "Margin") is { } margin && Thickness(margin).Top > 0;
    }

    private static XElement? Content(XElement host)
    {
        return host.Elements()
            .FirstOrDefault(child => !child.Name.LocalName.Contains('.', StringComparison.Ordinal));
    }

    private static XElement Keyed(string key)
    {
        return XElement
            .Load(Path.Combine(SourceRoot(), "Framework", "UI", "Controls", "Controls.xaml"))
            .Elements(Presentation + "Style")
            .Single(style => style.Attributes()
                .Any(attribute => attribute.Name.LocalName == "Key" && attribute.Value == key));
    }

    private static bool IsVertical(Thickness margin)
    {
        return margin.Left == 0 && margin.Right == 0 && (margin.Top != 0 || margin.Bottom != 0);
    }

    private static XElement Control(string controlName)
    {
        return XElement
            .Load(Path.Combine(SourceRoot(), "Framework", "UI", "Controls", "Controls.xaml"))
            .Elements(Presentation + "Style")
            .Single(style => (style.Attribute("TargetType")?.Value ?? string.Empty)
                .Contains(controlName, StringComparison.Ordinal));
    }

    private static string Setter(XElement style, string property)
    {
        return style
            .Elements(Presentation + "Setter")
            .Single(setter => setter.Attribute("Property")?.Value == property)
            .Attribute("Value")!
            .Value;
    }

    private static Thickness Thickness(string value)
    {
        return (Thickness)new ThicknessConverter().ConvertFromInvariantString(value)!;
    }

    private static string? Attribute(XElement element, string name)
    {
        return element.Attributes()
            .FirstOrDefault(attribute => attribute.Name.LocalName == name)?
            .Value;
    }

    private static IEnumerable<XElement> Elements(string file, string localName)
    {
        return XElement
            .Load(file, LoadOptions.SetLineInfo)
            .DescendantsAndSelf()
            .Where(element => element.Name.LocalName == localName);
    }

    private static int Line(XElement element)
    {
        return ((IXmlLineInfo)element).LineNumber;
    }

    private static IReadOnlyList<string> Pages()
    {
        string root = SourceRoot();

        string[] files =
        [
            .. Directory.GetFiles(Path.Combine(root, "Framework"), "*Page.xaml", SearchOption.AllDirectories),
            .. Directory.GetFiles(Path.Combine(root, "Modules"), "*Page.xaml", SearchOption.AllDirectories)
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

        throw new DirectoryNotFoundException("未找到源码根目录，边距扫描无法进行");
    }
}
