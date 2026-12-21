using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatMessageLayoutTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(320, 14)]
    [InlineData(480, 14)]
    [InlineData(800, 20)]
    public void BothSidesKeepTheirAlignmentWrappingAndReservedActionSpace(double width, double size)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            foreach (ChatBubbleKind kind in new[] { ChatBubbleKind.User, ChatBubbleKind.Assistant })
            {
                foreach (string body in new[] { "1+2+3", string.Concat(Enumerable.Repeat("请修改 @林东 的性格，保留原来的故事背景。\n", 5)) })
                {
                    ChatBubble bubble = new(kind, new FixedClock(), body: body)
                    {
                        Mentions = ["林东"],
                        CanCopy = true,
                        CanDelete = true
                    };

                    if (kind == ChatBubbleKind.Assistant)
                    {
                        bubble.Finish();
                    }

                    ListBox messages = CreateList([bubble], size);
                    Window window = Offscreen(messages, width);

                    try
                    {
                        window.Show();
                        window.UpdateLayout();

                        Border surface = All<Border>(messages).First(border => border.CornerRadius.TopLeft == 8);
                        ChatActionBar bar = Assert.Single(All<ChatActionBar>(messages));
                        Point point = surface.TranslatePoint(new Point(), messages);

                        Assert.Equal(kind == ChatBubbleKind.User ? HorizontalAlignment.Right : HorizontalAlignment.Left, surface.HorizontalAlignment);
                        Assert.True(surface.ActualWidth > 0 && surface.ActualWidth < width);
                        Assert.True(point.X >= 0 && point.X + surface.ActualWidth <= width);

                        if (kind == ChatBubbleKind.User && body.Length < 10)
                        {
                            Assert.True(surface.ActualWidth < width / 2, "短用户消息又占满了整行");
                        }

                        if (body.Length > 10)
                        {
                            Assert.True(surface.ActualHeight > size * 2, "长消息没有自动换行");
                        }

                        (double expectedX, double expectedWidth, double expectedHeight) = Baseline(width, kind, body.Length > 10);
                        Assert.InRange(Math.Abs(point.X - expectedX), 0, 0.5);
                        Assert.InRange(Math.Abs(surface.ActualWidth - expectedWidth), 0, 0.5);
                        Assert.InRange(Math.Abs(surface.ActualHeight - expectedHeight), 0, 0.5);

                        double top = point.Y;
                        double height = surface.ActualHeight;
                        double surfaceWidth = surface.ActualWidth;

                        ((ListBoxItem)messages.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected = true;
                        window.UpdateLayout();

                        Assert.Equal(Visibility.Visible, bar.Visibility);
                        Assert.Equal(top, surface.TranslatePoint(new Point(), messages).Y, 3);
                        Assert.Equal(height, surface.ActualHeight, 3);
                        Assert.Equal(surfaceWidth, surface.ActualWidth, 3);

                        output.WriteLine(JsonSerializer.Serialize(new { Viewport = width, FontSize = size, kind, length = body.Length, X = point.X, Y = point.Y, Width = surface.ActualWidth, Height = surface.ActualHeight }));
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
        });
    }

    [Theory]
    [InlineData(0.8, false)]
    [InlineData(1.0, true)]
    [InlineData(1.5, true)]
    public void SelectionAndActionVisibilityKeepTheSameLayoutUnderScalingAndFontWeights(double scale, bool bold)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.User, new FixedClock(), body: "中文和 emoji 😀，\t保留空白\n@林东")
            {
                Mentions = ["林东"],
                CanCopy = true,
                CanDelete = true
            };
            ListBox messages = CreateList([bubble]);
            messages.LayoutTransform = new ScaleTransform(scale, scale);
            messages.FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal;
            Window window = Offscreen(messages);

            try
            {
                window.Show();
                window.UpdateLayout();
                Border surface = All<Border>(messages).First(border => border.CornerRadius.TopLeft == 8);
                ChatMessageBody body = Assert.Single(All<ChatMessageBody>(messages));
                double before = surface.ActualWidth;
                double height = surface.ActualHeight;
                Point point = surface.TranslatePoint(new Point(), messages);

                body.Focus();
                body.Selection.Select(body.Document.ContentStart, body.Document.ContentEnd);
                ((ListBoxItem)messages.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected = true;
                window.UpdateLayout();

                Assert.Equal(before, surface.ActualWidth, 3);
                Assert.Equal(height, surface.ActualHeight, 3);
                Assert.Equal(point, surface.TranslatePoint(new Point(), messages));
                Assert.Contains("😀", body.SelectedText);

                ChatActionBar bar = Assert.Single(All<ChatActionBar>(messages));
                ControlTemplate template = bar.Template;
                ((ListBoxItem)messages.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected = false;
                window.UpdateLayout();
                ((ListBoxItem)messages.ItemContainerGenerator.ContainerFromIndex(0)).IsSelected = true;
                window.UpdateLayout();

                Assert.Same(template, bar.Template);
                Assert.Equal(before, surface.ActualWidth, 3);
                Assert.Equal(height, surface.ActualHeight, 3);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static (double X, double Width, double Height) Baseline(double viewport, ChatBubbleKind kind, bool longBody)
    {
        return (viewport, kind, longBody) switch
        {
            (320, ChatBubbleKind.User, false) => (232.8033333333333, 63.39666666666667, 31.78),
            (320, ChatBubbleKind.User, true) => (31.47666666666663, 264.72333333333336, 209.58),
            (320, ChatBubbleKind.Assistant, false) => (11, 285.2, 31.78),
            (320, ChatBubbleKind.Assistant, true) => (11, 285.2, 120.68),
            (480, ChatBubbleKind.User, false) => (392.8033333333333, 63.39666666666667, 31.78),
            (480, ChatBubbleKind.User, true) => (149.47666666666663, 306.72333333333336, 120.68),
            (480, ChatBubbleKind.Assistant, false) => (11, 445.2, 31.78),
            (480, ChatBubbleKind.Assistant, true) => (11, 445.2, 85.12),
            (800, ChatBubbleKind.User, false) => (693.3433333333335, 82.85666666666667, 39.4),
            (800, ChatBubbleKind.User, true) => (345.74, 430.46, 166.4),
            (800, ChatBubbleKind.Assistant, false) => (11, 765.2, 39.4),
            (800, ChatBubbleKind.Assistant, true) => (11, 765.2, 90.2),
            _ => throw new ArgumentOutOfRangeException(nameof(viewport))
        };
    }

    internal static ListBox CreateList(IEnumerable<ChatBubble> bubbles, double size = 14)
    {
        ListBox messages = new()
        {
            ItemTemplateSelector = new MessageTemplateSelector(),
            ItemsSource = bubbles
        };

        string assembly = typeof(ChatBubble).Assembly.GetName().Name!;
        messages.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Framework/UI/Controls/Styles/ShellControls.xaml")
        });
        messages.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());
        messages.Resources.MergedDictionaries.Add(TypographyScale.CreateResources(new TypographyOptions()));
        messages.Resources["AppFontSize"] = size;
        messages.Resources["ShellForegroundBrush"] = Brushes.Black;
        messages.Resources["ShellMutedBrush"] = Brushes.Gray;
        messages.Resources["ShellAccentBrush"] = Brushes.RoyalBlue;
        messages.Resources["ShellFieldBrush"] = Brushes.White;
        messages.Style = (Style)messages.Resources["MessageListStyle"];
        messages.SetResourceReference(Control.FontFamilyProperty, TypographyScale.FamilyKey);

        return messages;
    }

    internal static Window Offscreen(object content, double width = 480)
    {
        return new Window
        {
            Width = width,
            Height = 700,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = content
        };
    }

    internal static IEnumerable<T> All<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T match)
        {
            yield return match;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            foreach (T child in All<T>(VisualTreeHelper.GetChild(node, index)))
            {
                yield return child;
            }
        }
    }
}
