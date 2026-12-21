using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.UI.Controls;
using Xunit;

namespace TY.Tests.Framework.UI;

internal static class PageSpacing
{
    private static readonly string[] Dictionaries =
    [
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/ShellControls.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Styles/Inputs.xaml",
        "pack://application:,,,/天衍;component/Framework/UI/Controls/Controls.xaml"
    ];

    public static async Task CheckAsync(FrameworkElement page, IAsyncRelayCommand load)
    {
        Window window = Offscreen(page);

        try
        {
            window.Show();

            if (load.ExecutionTask is { } running)
            {
                await running;
            }
            else
            {
                await load.ExecuteAsync(null);
            }

            window.UpdateLayout();

            Check(page, window);
        }
        finally
        {
            window.Close();
        }
    }

    private static void Check(FrameworkElement page, Window window)
    {
        int measured = 0;

        foreach (FormSection section in Descendants<FormSection>(page))
        {
            if (Descendants<ItemsControl>(section).FirstOrDefault() is not { HasItems: true } rows)
            {
                continue;
            }

            Border card = Framed(section, 1);
            FrameworkElement[] listed = [.. Rows(rows)];

            if (listed.Length == 0)
            {
                continue;
            }

            double inner = Left(card, window) + card.BorderThickness.Left + card.Padding.Left;

            foreach (FrameworkElement row in listed)
            {
                if (row is ButtonBase || Descendants<ButtonBase>(row).Any())
                {
                    continue;
                }

                if (Descendants<ListMarker>(row).FirstOrDefault() is
                    { Kind: ListMarkerKind.Extent, IsVisible: true } extent)
                {
                    Assert.True(
                        Math.Abs(inner - Left(extent, window)) <= 1d,
                        $"「{section.Header}」的取景条没有对齐卡片内缘：内缘 {inner:F1}"
                            + $"（卡片 {Left(card, window):F1} + 边框 {card.BorderThickness.Left} + 内边距 {card.Padding.Left}）"
                            + $"，取景条在 {Left(extent, window):F1}");

                    continue;
                }

                if (Descendants<TextBlock>(row).FirstOrDefault() is { } text)
                {
                    Assert.True(
                        Math.Abs(inner - Left(text, window)) <= 1d,
                        $"「{section.Header}」的行没有对齐卡片内缘：内缘 {inner:F1}"
                            + $"（卡片 {Left(card, window):F1} + 边框 {card.BorderThickness.Left} + 内边距 {card.Padding.Left}）"
                            + $"，文字在 {Left(text, window):F1}");
                }
            }

            if (listed.Length == rows.Items.Count
                && ReferenceEquals(
                    VisualTreeHelper.GetParent(rows),
                    Descendants<ContentPresenter>(card).FirstOrDefault()))
            {
                Border caption = Framed(section, 0);

                double lifted = Bottom(caption, window) - Top(card, window);
                double above = Top(listed[0], window) - Bottom(caption, window);
                double below = Bottom(card, window) - Bottom(listed[^1], window);

                Assert.True(
                    Math.Abs(above - (card.BorderThickness.Top + card.Padding.Top - lifted)) <= 1d,
                    $"「{section.Header}」头一行的上留白是 {above:F1}，"
                        + $"而卡片声明的是上内边距 {card.Padding.Top} 减去标题压入的 {lifted:F1}");

                Assert.True(
                    Math.Abs(below - (card.BorderThickness.Bottom + card.Padding.Bottom)) <= 1d,
                    $"「{section.Header}」末一行的下留白是 {below:F1}，"
                        + $"而卡片声明的下内边距是 {card.Padding.Bottom}");
            }

            measured++;
        }

        Assert.True(measured > 0, "这一页没有可量的行列表，边距检查等于没做");
    }

    private static Border Framed(FormSection section, int row)
    {
        return Descendants<Border>(section).First(border =>
            Grid.GetRow(border) == row
            && VisualTreeHelper.GetParent(border) is Grid grid
            && ReferenceEquals(VisualTreeHelper.GetParent(grid), section));
    }

    private static IEnumerable<FrameworkElement> Rows(ItemsControl rows)
    {
        for (int index = 0; index < rows.Items.Count; index++)
        {
            if (rows.ItemContainerGenerator.ContainerFromIndex(index) is not DependencyObject container)
            {
                continue;
            }

            ContentPresenter? presenter = container as ContentPresenter
                ?? Descendants<ContentPresenter>(container).FirstOrDefault();

            if (presenter is not null
                && VisualTreeHelper.GetChildrenCount(presenter) > 0
                && VisualTreeHelper.GetChild(presenter, 0) is FrameworkElement content)
            {
                yield return content;
            }
        }
    }

    private static double Left(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).X;
    }

    private static double Top(FrameworkElement element, Visual root)
    {
        return element.TransformToAncestor(root).Transform(default).Y;
    }

    private static double Bottom(FrameworkElement element, Visual root)
    {
        return Top(element, root) + element.ActualHeight;
    }

    private static Window Offscreen(FrameworkElement page)
    {
        Window window = new()
        {
            Width = 1000,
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

        return window;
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
