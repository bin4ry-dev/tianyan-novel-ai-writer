using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatThinkingVirtualizationTests
{
    [Fact]
    public void IncrementalProseNormalizationMatchesTheExistingWhitespaceRulesAtEveryChunkBoundary()
    {
        string[] samples =
        [
            "\r\n  先想一下。\n\n\n\n再想一下。\r\n",
            "中文 English 123\t制表\n  保留单个换行后的缩进",
            "甲\r\n\r\n\t  \r\n乙",
            "  \t\u3000甲  \v\n\n\f乙\u3000 ",
            "没有换行的一整段，带有 😀 和 **符号**。",
            new string(' ', 5000) + "第一句\n\n第二句"
        ];

        foreach (string sample in samples)
        {
            string expected = Regex.Replace(sample.Replace("\r\n", "\n").Replace("\r", "\n").Trim(), @"[ \t]*\n(?:[ \t]*\n)+", "\n");

            foreach (int size in new[] { 1, 2, 3, 7, 64, 4096 })
            {
                ChatProseText prose = new();
                string actual = string.Empty;

                for (int offset = 0; offset < sample.Length; offset += size)
                {
                    actual += prose.Append(sample.AsSpan(offset, Math.Min(size, sample.Length - offset)));
                }

                Assert.Equal(expected, actual);
            }
        }

        Random random = new(1103);
        const string letters = "甲乙 \t\r\n\v\f\u3000";

        for (int sample = 0; sample < 200; sample++)
        {
            string text = new(Enumerable.Range(0, 200).Select(_ => letters[random.Next(letters.Length)]).ToArray());
            string expected = Regex.Replace(text.Replace("\r\n", "\n").Replace("\r", "\n").Trim(), @"[ \t]*\n(?:[ \t]*\n)+", "\n");
            ChatProseText prose = new();
            string actual = string.Concat(text.Select(letter => prose.Append(new[] { letter })));
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void AnOpenStepPublishesDeltasWithoutMaterializingTheWholeBodyOnEveryUpdate()
    {
        FixedClock clock = new();
        ChatStep step = new(ChatStepKind.Note, clock: clock) { IsExpanded = true };
        string delta = new('想', 1000);
        long before = GC.GetAllocatedBytesForCurrentThread();

        for (int index = 0; index < 1000; index++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(60));
            step.Append(delta);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1_000_000, step.Buffer.Length);
        Assert.True(allocated < 20_000_000, $"百万字流式缓存分配了 {allocated} 字节，仍在重复物化全文");
        Assert.Equal(1_000_000, step.Body.Length);
        Assert.Equal(step.Body, step.Text);
        Assert.Same(step.Body, step.Body);
    }

    [Fact]
    public void SealingAThoughtReleasesItsAppendBufferAndStillAllowsAResume()
    {
        FixedClock clock = new();
        ChatStep step = new(ChatStepKind.Note, clock: clock) { IsExpanded = true };
        step.Append("最初的思考");
        step.Done();
        string first = step.Body;
        step.Append("，随后继续");
        step.Done();
        Assert.Equal("最初的思考，随后继续", step.Body);
        Assert.Equal("最初的思考", first);
        Assert.Equal(step.Body.Length, step.Buffer.Length);
        Assert.Equal(step.Body, step.Buffer.Text);
    }

    [Fact]
    public void ExtremelyLongSummariesStayBoundedWithoutDroppingTheOriginalThought()
    {
        FixedClock clock = new();
        ChatStep step = new(ChatStepKind.Note, clock: clock);
        string body = new string(' ', 2000) + new string('想', 100_000) + "\n";

        step.Append(body);
        Assert.InRange(step.Summary.Length, 1, ChatStepText.PreviewCharacters);
        step.Done();
        Assert.Equal(body, step.Body);
        Assert.InRange(step.Summary.Length, 1, ChatStepText.PreviewCharacters);

        ChatStep restored = new(ChatStepKind.Note, body: body);
        Assert.Equal(body, restored.Body);
        Assert.InRange(restored.Summary.Length, 1, ChatStepText.PreviewCharacters);
    }

    [Fact]
    public void AppendingToARestoredThoughtReconstructsItsPreviewWithoutLosingTheOldText()
    {
        FixedClock clock = new();
        ChatStep step = new(ChatStepKind.Note, body: "第一段\n\n最近一段\n", clock: clock);
        Assert.Equal("第一段", step.Summary);
        step.Append("\n续上的第一行\n");
        step.Done();
        Assert.Equal("第一段\n\n最近一段\n\n续上的第一行\n", step.Body);
        Assert.Equal("第一段", step.Summary);
    }

    [Fact]
    public void AThousandMergedCallsKeepOneStablePartsCollectionAndRefreshOnlyTheChangedPart()
    {
        ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock());
        ChatStepSlot first = panel.Call("读取", "一", true, asked: "第一个");
        ChatStepSlot second = panel.Call("读取", "二", true, asked: "第二个");
        ChatStep step = Assert.Single(panel.Steps);
        IReadOnlyList<ChatStepPart> parts = step.Parts;
        List<NotifyCollectionChangedAction> changes = [];
        ((INotifyCollectionChanged)parts).CollectionChanged += (_, args) => changes.Add(args.Action);

        for (int index = 0; index < 1000; index++)
        {
            panel.Call("读取", "结果 " + index, false, asked: "条目 " + index);
        }

        first.Settle("第一份结果");
        second.Settle("第二份结果");
        Assert.Same(parts, step.Parts);
        Assert.Equal(1002, parts.Count);
        Assert.Equal("第一份结果", parts[0].Body);
        Assert.Equal("第二份结果", parts[1].Body);
        Assert.Equal(1000, changes.Count(action => action == NotifyCollectionChangedAction.Add));
        Assert.Equal(2, changes.Count(action => action == NotifyCollectionChangedAction.Replace));
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, changes);
        Assert.False(step.IsBusy);
        Assert.Contains("第一份结果", step.Body);
        Assert.Contains("结果 999", step.Body);
    }

    [Fact]
    public void AClosedThinkingPanelCreatesNoRowsAndOpeningAThousandStepsRealizesOnlyTheViewport()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning);

            for (int index = 0; index < 1000; index++)
            {
                panel.Steps.Add(new ChatStep(ChatStepKind.Note, header: "思考 " + index, body: "步骤 " + index));
            }

            using Stage stage = new(panel);
            ListBox steps = ChatMessageLayoutTests.All<ListBox>(stage.Messages).Single(list => list.MaxHeight == 240);
            Assert.Empty(steps.Items);
            Assert.Empty(ChatMessageLayoutTests.All<ChatThinkingText>(stage.Messages));
            panel.IsExpanded = true;
            stage.Layout();
            Assert.Equal(1000, steps.Items.Count);
            VirtualizingStackPanel host = Assert.Single(ChatMessageLayoutTests.All<VirtualizingStackPanel>(steps));
            Assert.InRange(host.Children.Count, 1, 50);
            Assert.Empty(ChatMessageLayoutTests.All<ChatThinkingText>(steps));

            steps.ScrollIntoView(panel.Steps[^1]);
            stage.Layout();
            Assert.NotNull(steps.ItemContainerGenerator.ContainerFromIndex(999));
            panel.Steps[^1].IsExpanded = true;
            stage.Layout();
            ChatThinkingText text = Assert.Single(ChatMessageLayoutTests.All<ChatThinkingText>(steps));
            Assert.Equal("步骤 999", text.PlainText);
            panel.IsExpanded = false;
            stage.Layout();
            Assert.Empty(steps.Items);
            Assert.Empty(ChatMessageLayoutTests.All<ChatThinkingText>(steps));
        });
    }

    [Fact]
    public void ALongThoughtKeepsTheEntireTextWhileRenderingOnlyItsVisibleLines()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatStep step = new(ChatStepKind.Note, body: string.Concat(Enumerable.Repeat("一行中文 English。\n", 50_000)));
            using TextStage stage = new(step.Buffer);
            Assert.Equal(ChatProseText.Normalize(step.Body), stage.View.PlainText);
            Assert.True(stage.View.Document.LineCount > 40_000);
            Assert.InRange(stage.View.TextArea.TextView.VisualLines.Count, 1, 30);
            Assert.True(stage.View.ActualHeight <= 200);
            stage.View.ScrollToEnd();
            stage.Layout();
            Assert.True(stage.View.VerticalOffset > 0);
            Assert.InRange(stage.View.TextArea.TextView.VisualLines.Count, 1, 30);
            Assert.False(stage.View.Document.UndoStack.CanUndo);
        });
    }

    [Fact]
    public void ArtificialLongLineBreaksNeverAppearInCopiedTextAndDoNotSplitSurrogatePairs()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            string raw = new string('想', 2047) + "😀" + new string('想', 5000) + "\n原来的换行";
            ChatStepBuffer buffer = new(raw);
            using TextStage stage = new(buffer);
            List<string> copied = [];
            ChatMessageBody.SetCopySelectionCommand(stage.View, new RelayCommand<string?>(text => copied.Add(text!)));
            Assert.True(stage.View.Document.LineCount > 2);
            Assert.Equal(raw, stage.View.PlainText);
            Assert.DoesNotContain("\ud83d\n\ude00", stage.View.Text);
            stage.View.Focus();
            stage.View.SelectAll();
            ApplicationCommands.Copy.Execute(null, stage.View.TextArea);
            Assert.Equal([raw], copied);
            stage.Blank.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            });
            Assert.Equal(0, stage.View.SelectionLength);
        });
    }

    [Fact]
    public void AppendingAPublishedDeltaKeepsTheDocumentAndSelectionAndOnlyReadsTheNewSuffix()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatStepBuffer buffer = new("开头\n\n选中的文字");
            using TextStage stage = new(buffer);
            var document = stage.View.Document;
            stage.View.Focus();
            stage.View.Select(stage.View.Text.IndexOf("选中", StringComparison.Ordinal), 2);

            for (int index = 0; index < 100; index++)
            {
                buffer.Append("\n追加 " + index);
                buffer.Publish();
                stage.Layout();
                Assert.Same(document, stage.View.Document);
                Assert.Equal("选中", stage.View.SelectedText);
                Assert.Equal(buffer.Length, stage.View.AppliedCharacters);
            }

            Assert.Equal(ChatProseText.Normalize(buffer.Text), stage.View.PlainText);
            Assert.False(stage.View.Document.UndoStack.CanUndo);
        });
    }

    [Fact]
    public void HiddenAndReboundViewsUnsubscribeAndCatchUpWithoutKeepingOldText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatStepBuffer first = new("第一份");
            ChatStepBuffer second = new("第二份");
            using TextStage stage = new(first);
            stage.View.Visibility = Visibility.Collapsed;
            stage.Layout();
            int consumed = stage.View.AppliedCharacters;
            first.Append("隐藏时追加");
            first.Publish();
            Assert.Equal(consumed, stage.View.AppliedCharacters);
            stage.View.Visibility = Visibility.Visible;
            stage.Layout();
            Assert.Equal("第一份隐藏时追加", stage.View.PlainText);
            stage.View.Source = second;
            stage.Layout();
            first.Append("旧对象不应再刷新界面");
            first.Publish();
            Assert.Equal("第二份", stage.View.PlainText);
            second.Append("新内容");
            second.Publish();
            stage.Layout();
            Assert.Equal("第二份新内容", stage.View.PlainText);
        });
    }

    [Fact]
    public void ThemeFontsAndReadOnlyBehaviourStayConsistentInTheThinkingViewport()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using TextStage stage = new(new ChatStepBuffer("思考内容"));
            stage.View.SetResourceReference(Control.ForegroundProperty, "ShellMutedBrush");
            stage.Window.Resources["ShellMutedBrush"] = Brushes.Crimson;
            stage.View.FontSize = 18;
            stage.View.FontFamily = new FontFamily("Microsoft YaHei UI");
            stage.Layout();
            Assert.Equal(Brushes.Crimson, stage.View.Foreground);
            Assert.Equal(18, stage.View.FontSize);
            Assert.Equal("Microsoft YaHei UI", stage.View.FontFamily.Source);
            Assert.True(stage.View.IsReadOnly);
            Assert.False(stage.View.ShowLineNumbers);
            Assert.True(stage.View.WordWrap);
            Assert.Equal(ScrollBarVisibility.Disabled, stage.View.HorizontalScrollBarVisibility);
            Assert.Equal("思考内容", stage.View.PlainText);
        });
    }

    [Fact]
    public void ClosingTheWindowReleasesAViewEvenWhileItsBufferIsRetained()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatStepBuffer buffer = new("需要保留的数据");
            WeakReference reference = ClosedView(buffer);

            for (int index = 0; index < 5 && reference.IsAlive; index++)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.False(reference.IsAlive, "关闭后缓存仍持有控件，事件未正确退订");
            GC.KeepAlive(buffer);
        });
    }

    [Fact]
    public void ThinkingCopyUsesTheInheritedConversationCommandAndOutsideClicksDismissIt()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning) { IsExpanded = true };
            panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: "选择这段思考内容") { IsExpanded = true });
            using Stage stage = new(panel);
            List<string> copied = [];
            stage.Messages.DataContext = new CopyHost(new RelayCommand<string?>(text => copied.Add(text!)));
            stage.Layout();
            ChatThinkingText view = Assert.Single(ChatMessageLayoutTests.All<ChatThinkingText>(stage.Messages));
            view.Focus();
            view.Select(2, 2);
            Assert.True(ApplicationCommands.Copy.CanExecute(null, view.TextArea));
            ApplicationCommands.Copy.Execute(null, view.TextArea);
            Assert.Equal(["这段"], copied);
            stage.Messages.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            });
            Assert.Equal(0, view.SelectionLength);
        });
    }

    [Fact]
    public void WheelScrollsTheThinkingTextFirstAndHandsOffToMessagesAtItsBoundary()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning) { IsExpanded = true };
            panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: string.Concat(Enumerable.Repeat("很长的思考正文。\n", 1000))) { IsExpanded = true });
            using Stage stage = new(panel);
            stage.Messages.ItemsSource = new[] { panel }.Concat(Enumerable.Range(0, 50)
                .Select(index => new ChatBubble(ChatBubbleKind.User, clock, body: "后面的消息 " + index))).ToArray();
            stage.Layout();
            MessageScroller scroller = new();

            try
            {
                Assert.True(scroller.Attach(stage.Messages));
                scroller.Flush();
                stage.Layout();
                scroller.Viewer!.ScrollToTop();
                stage.Layout();
                ChatThinkingText[] views = [.. ChatMessageLayoutTests.All<ChatThinkingText>(stage.Messages)];
                Assert.True(views.Length > 0, $"正文未实化：偏移 {scroller.Viewer.VerticalOffset}，跟随 {scroller.IsFollowing}，首行 {stage.Messages.ItemContainerGenerator.ContainerFromIndex(0) is not null}，面板展开 {panel.IsExpanded}，步骤展开 {panel.Steps[0].IsExpanded}");
                ChatThinkingText view = Assert.Single(views);
                view.ScrollToHome();
                stage.Layout();
                Wheel(view.TextArea.TextView, -120);
                stage.Layout();
                Assert.True(view.VerticalOffset > 0);
                Assert.Equal(0, scroller.Viewer.VerticalOffset, 1);

                view.ScrollToEnd();
                stage.Layout();
                Wheel(view.TextArea.TextView, -120);
                stage.Layout();
                Assert.True(scroller.Viewer.VerticalOffset > 0, "思考正文滚到底后，滚轮没有继续滚动外层消息");
            }
            finally
            {
                scroller.Detach();
            }
        });
    }

    [Fact]
    public void InnerThinkingScrollEventsDoNotChangeTheOuterMessageFollowingState()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning) { IsExpanded = true };
            panel.Steps.Add(new ChatStep(ChatStepKind.Note, body: string.Concat(Enumerable.Repeat("一行思考内容。\n", 1000))) { IsExpanded = true });
            using Stage stage = new(panel);
            MessageScroller scroller = new();

            try
            {
                Assert.True(scroller.Attach(stage.Messages));
                ChatThinkingText view = Assert.Single(ChatMessageLayoutTests.All<ChatThinkingText>(stage.Messages));
                view.ScrollToEnd();
                stage.Layout();
                Assert.True(scroller.IsFollowing);
                view.ScrollToHome();
                stage.Layout();
                Assert.True(scroller.IsFollowing);

                view.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent
                });
                Assert.False(scroller.IsFollowing);
            }
            finally
            {
                Mouse.Capture(null);
                scroller.Detach();
            }
        });
    }

    [Fact]
    public void TheThinkingViewportFollowsAtTheBottomButDoesNotPullAReaderAwayFromOlderText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatStepBuffer buffer = new(string.Concat(Enumerable.Repeat("一行思考内容。\n", 1000)));
            using TextStage stage = new(buffer);
            stage.View.ScrollToEnd();
            stage.Layout();
            buffer.Append("最后一段新增内容。\n");
            buffer.Publish();
            stage.Layout();
            Assert.InRange(stage.View.ExtentHeight - stage.View.VerticalOffset - stage.View.ViewportHeight, 0, 1);

            stage.View.ScrollToHome();
            stage.Layout();
            double parked = stage.View.VerticalOffset;
            buffer.Append("继续生成也不能抢走阅读位置。\n");
            buffer.Publish();
            stage.Layout();
            Assert.Equal(parked, stage.View.VerticalOffset, 1);

            stage.View.ScrollToEnd();
            stage.Layout();
            buffer.Append("手动回到末尾后恢复跟随。\n");
            buffer.Publish();
            stage.Layout();
            Assert.InRange(stage.View.ExtentHeight - stage.View.VerticalOffset - stage.View.ViewportHeight, 0, 1);
        });
    }

    [Fact]
    public void RepeatedlyCollapsingAndReopeningThePanelReleasesRowsWithoutLosingSteps()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning);

            for (int index = 0; index < 300; index++)
            {
                panel.Steps.Add(new ChatStep(ChatStepKind.Note, header: "思考 " + index, body: "正文 " + index));
            }

            using Stage stage = new(panel);
            ListBox steps = ChatMessageLayoutTests.All<ListBox>(stage.Messages).Single(list => list.MaxHeight == 240);

            for (int round = 0; round < 30; round++)
            {
                panel.IsExpanded = true;
                panel.Steps[0].IsExpanded = true;
                stage.Layout();
                Assert.Equal(300, steps.Items.Count);
                Assert.InRange(ChatMessageLayoutTests.All<ToggleButton>(steps).Count(), 1, 50);
                Assert.Contains(ChatMessageLayoutTests.All<ChatThinkingText>(steps), view => view.PlainText == "正文 0");
                panel.IsExpanded = false;
                stage.Layout();
                Assert.Empty(steps.Items);
                Assert.Empty(ChatMessageLayoutTests.All<ChatThinkingText>(steps));
            }

            Assert.Equal(300, panel.Steps.Count);
            Assert.Equal("正文 299", panel.Steps[^1].Body);
        });
    }

    [Fact]
    public void MergedToolResultsVirtualizeTheirPartsWithoutDroppingCaptionsOrLateResults()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble panel = new(ChatBubbleKind.Reasoning, new FixedClock(), ChatText.Reasoning) { IsExpanded = true };
            List<ChatStepSlot> calls = [];

            for (int index = 0; index < 1000; index++)
            {
                calls.Add(panel.Call("读取", "正文 " + index, true, asked: "条目 " + index));
            }

            ChatStep step = Assert.Single(panel.Steps);
            step.IsExpanded = true;
            using Stage stage = new(panel);
            ListBox parts = ChatMessageLayoutTests.All<ListBox>(stage.Messages).Single(list => list.MaxHeight == 200);
            Assert.Equal(1000, parts.Items.Count);
            VirtualizingStackPanel host = Assert.Single(ChatMessageLayoutTests.All<VirtualizingStackPanel>(parts));
            Assert.InRange(host.Children.Count, 1, 30);
            parts.ScrollIntoView(step.Parts[^1]);
            stage.Layout();
            calls[^1].Settle("最后一条更新后的完整结果");
            stage.Layout();
            Assert.Contains(ChatMessageLayoutTests.All<TextBlock>(parts), text => text.Text == "条目 999");
            Assert.Contains(ChatMessageLayoutTests.All<ChatThinkingText>(parts), view => view.PlainText == "最后一条更新后的完整结果");
            Assert.Equal(1000, step.Calls);
        });
    }

    [Fact]
    public void ShortThinkingTextKeepsThePreviousTextBlocksNaturalHeightAndFontMetrics()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            const string text = "先确认书名，再看目录。\nEnglish 和中文保持原来的行距。";
            using TextStage stage = new(new ChatStepBuffer(text));
            TextBlock previous = new()
            {
                Text = text,
                FontFamily = stage.View.FontFamily,
                FontSize = stage.View.FontSize,
                FontWeight = stage.View.FontWeight,
                TextWrapping = TextWrapping.Wrap
            };
            previous.Measure(new Size(stage.View.ActualWidth, 200));
            Assert.InRange(Math.Abs(stage.View.ActualHeight - previous.DesiredSize.Height), 0, 1);
        });
    }

    private static void Wheel(UIElement source, int delta)
    {
        source.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, delta)
        {
            RoutedEvent = UIElement.PreviewMouseWheelEvent
        });
    }

    private sealed record CopyHost(ICommand CopySelectionCommand);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ClosedView(ChatStepBuffer buffer)
    {
        using TextStage stage = new(buffer);
        stage.View.Focus();
        stage.View.SelectAll();

        return new WeakReference(stage.View);
    }

    private sealed class Stage : IDisposable
    {
        public ListBox Messages { get; }

        public Window Window { get; }

        public Stage(ChatBubble panel)
        {
            Messages = ChatMessageLayoutTests.CreateList([panel]);
            Window = ChatMessageLayoutTests.Offscreen(Messages, 520);
            Window.Show();
            Layout();
        }

        public void Layout()
        {
            Window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Window.Close();
        }
    }

    private sealed class TextStage : IDisposable
    {
        public ChatThinkingText View { get; }

        public Border Blank { get; } = new() { Height = 50 };

        public Window Window { get; }

        public TextStage(ChatStepBuffer buffer)
        {
            View = new ChatThinkingText { Source = buffer, Width = 450, FontSize = 12 };
            StackPanel root = new();
            root.Children.Add(View);
            root.Children.Add(Blank);
            Window = ChatMessageLayoutTests.Offscreen(root, 520);
            Window.Resources["ShellMutedBrush"] = Brushes.Gray;
            Window.Show();
            Layout();
        }

        public void Layout()
        {
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Mouse.Capture(null);
            Window.Close();
        }
    }
}
