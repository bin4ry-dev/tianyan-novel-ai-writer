using System;
using System.Collections.Generic;
using System.Diagnostics;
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

public class ChatMessagePerformanceTests(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public void RenderingTheSameTranscriptsReportsTimeAllocationsAndGeometry()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            foreach (string scenario in new[] { "User", "Assistant", "Mixed", "Streaming" })
            {
                List<double> elapsed = [];
                List<long> allocated = [];
                object? geometry = null;

                for (int sample = 0; sample < 11; sample++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    long before = GC.GetAllocatedBytesForCurrentThread();
                    Stopwatch timer = Stopwatch.StartNew();
                    geometry = Run(scenario);
                    timer.Stop();

                    if (sample >= 2)
                    {
                        elapsed.Add(timer.Elapsed.TotalMilliseconds);
                        allocated.Add(GC.GetAllocatedBytesForCurrentThread() - before);
                    }
                }

                elapsed.Sort();
                allocated.Sort();

                long allocationBudget = scenario switch
                {
                    "User" => 10_585_304,
                    "Assistant" => 12_743_824,
                    "Mixed" => 19_357_472,
                    _ => 16_162_576
                };

                output.WriteLine(JsonSerializer.Serialize(new
                {
                    Scenario = scenario,
                    MedianMilliseconds = elapsed[elapsed.Count / 2],
                    MedianBytes = allocated[allocated.Count / 2],
                    Geometry = geometry
                }));

                Assert.True(allocated[allocated.Count / 2] <= allocationBudget,
                    $"{scenario} 的分配 {allocated[allocated.Count / 2]} 超过改造前基线 {allocationBudget}");
            }
        });
    }

    [Fact(Explicit = true)]
    public void TheFirstSelectionHasABoundedCostAndNeverChangesTheBubbleGeometry()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Assistant, new FixedClock(), body: string.Concat(Enumerable.Repeat("一段可以选择的正文。\n\n", 100)));
            bubble.Finish();
            ListBox messages = ChatMessageLayoutTests.CreateList([bubble]);
            Window window = ChatMessageLayoutTests.Offscreen(messages);

            try
            {
                window.Show();
                window.UpdateLayout();
                ChatMessageBody body = Assert.Single(ChatMessageLayoutTests.All<ChatMessageBody>(messages));
                double width = body.ActualWidth;
                double height = body.ActualHeight;
                long before = GC.GetAllocatedBytesForCurrentThread();
                Stopwatch timer = Stopwatch.StartNew();
                body.Focus();
                body.Selection.Select(body.Document.ContentStart, body.Document.ContentStart.GetPositionAtOffset(12)!);
                window.UpdateLayout();
                timer.Stop();

                Assert.False(body.Selection.IsEmpty);
                Assert.Equal(width, body.ActualWidth, 3);
                Assert.Equal(height, body.ActualHeight, 3);
                Assert.True(timer.Elapsed.TotalMilliseconds < 100, $"第一次选择耗时 {timer.Elapsed.TotalMilliseconds:F1} 毫秒");
                output.WriteLine(JsonSerializer.Serialize(new { Scenario = "FirstSelection", Milliseconds = timer.Elapsed.TotalMilliseconds, Bytes = GC.GetAllocatedBytesForCurrentThread() - before }));
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static object Run(string scenario)
    {
        FixedClock clock = new();
        ChatBubble[] transcript = Enumerable.Range(0, 1000).Select(index =>
        {
            bool user = scenario == "User" || scenario == "Mixed" && index % 2 == 0;
            string body = index % 3 == 0
                ? "1+2+3"
                : user
                    ? "请修改 @林东 的性格，保留原来的故事背景。\n接下来补全人物动机。"
                    : "目前整个项目还是空的，所以你从哪一步开始都可以。\n\n**有想拿落笔的书** → 从拆书开始。\n\n- 先整理世界观\n- 再设计角色与剧情";

            ChatBubble bubble = new(user ? ChatBubbleKind.User : ChatBubbleKind.Assistant, clock, body: body)
            {
                CanCopy = true,
                CanDelete = true,
                Mentions = user ? ["林东"] : []
            };

            if (!user)
            {
                bubble.Finish();
            }

            return bubble;
        }).ToArray();

        ListBox list = new()
        {
            ItemTemplateSelector = new MessageTemplateSelector(),
            ItemsSource = transcript
        };

        string assembly = typeof(ChatBubble).Assembly.GetName().Name!;
        list.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Framework/UI/Controls/Styles/ShellControls.xaml")
        });
        list.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());
        list.Resources.MergedDictionaries.Add(TypographyScale.CreateResources(new TypographyOptions()));
        list.Resources["ShellForegroundBrush"] = Brushes.Black;
        list.Resources["ShellMutedBrush"] = Brushes.Gray;
        list.Resources["ShellAccentBrush"] = Brushes.RoyalBlue;
        list.Style = (Style)list.Resources["MessageListStyle"];
        list.SetResourceReference(Control.FontFamilyProperty, TypographyScale.FamilyKey);

        Window window = new()
        {
            Width = 480,
            Height = 720,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = list
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            ScrollViewer viewer = Find<ScrollViewer>(list)!;

            for (int step = 0; step < 8; step++)
            {
                viewer.ScrollToVerticalOffset(step * 600);
                window.UpdateLayout();
            }

            viewer.ScrollToTop();
            window.Width = 320;
            window.UpdateLayout();
            window.Width = 800;
            window.UpdateLayout();
            window.Width = 480;
            window.UpdateLayout();

            if (scenario == "Streaming")
            {
                ChatBubble first = transcript[0];

                for (int chunk = 0; chunk < 60; chunk++)
                {
                    clock.Advance(TimeSpan.FromMilliseconds(60));
                    first.Append(chunk % 8 == 7 ? "一段写完。\n\n" : "接着写一小段文字，");
                    window.UpdateLayout();
                }

                first.Finish();
                window.UpdateLayout();
            }

            ListBoxItem item = (ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(0)!;
            Border bubble = Borders(item).First(border => border.CornerRadius.TopLeft == 8);
            Point point = bubble.TranslatePoint(new Point(), list);

            return new { X = point.X, Y = point.Y, Width = bubble.ActualWidth, Height = bubble.ActualHeight, ActionTemplates = Bars(list).Count(bar => bar.Template is not null) };
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<ChatActionBar> Bars(DependencyObject node)
    {
        if (node is ChatActionBar bar)
        {
            yield return bar;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            foreach (ChatActionBar child in Bars(VisualTreeHelper.GetChild(node, index)))
            {
                yield return child;
            }
        }
    }

    private static IEnumerable<Border> Borders(DependencyObject node)
    {
        if (node is Border border)
        {
            yield return border;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            foreach (Border child in Borders(VisualTreeHelper.GetChild(node, index)))
            {
                yield return child;
            }
        }
    }

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T found)
        {
            return found;
        }

        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(node, index)) is { } child)
            {
                return child;
            }
        }

        return null;
    }
}
