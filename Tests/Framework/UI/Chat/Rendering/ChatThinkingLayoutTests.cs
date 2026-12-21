using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Controls;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatThinkingLayoutTests
{
    [Fact]
    public void WordsStillBeingWrittenShowInFullUnderTheFoldedHeaderAndLeaveWhenSettled()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.StatusThinking, busy: true);

            panel.Speak("第一段已经写完。\n\n");
            clock.Advance(TimeSpan.FromSeconds(1));
            panel.Speak("第二段还在写");

            ListBox messages = new()
            {
                ItemTemplateSelector = new MessageTemplateSelector(),
                ItemsSource = new[] { panel }
            };

            messages.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

            Window window = new()
            {
                Width = 520,
                Height = 400,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = messages
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.False(panel.IsExpanded, "生成中的面板应保持折叠");

                ListBox steps = All<ListBox>(messages).Single(viewer => viewer.MaxHeight == 240);

                Assert.Equal(Visibility.Collapsed, steps.Visibility);

                ToggleButton header = All<ToggleButton>(messages).First(toggle => ReferenceEquals(toggle.DataContext, panel));
                ChatMessageBody body = All<ChatMessageBody>(messages).Single(view => ReferenceEquals(view.DataContext, panel));

                double headerBottom = header.TransformToAncestor(window).Transform(new Point(0, header.ActualHeight)).Y;
                double bodyTop = body.TransformToAncestor(window).Transform(new Point(0, 0)).Y;
                string visible = new System.Windows.Documents.TextRange(body.Document.ContentStart, body.Document.ContentEnd).Text;

                Assert.True(body.IsVisible, "折叠状态下生成中的正文仍应可见");
                Assert.True(body.ActualHeight > 0, "生成中的正文没有占到高度");
                Assert.Contains("第一段已经写完。", visible);
                Assert.Contains("第二段还在写", visible);
                Assert.True(bodyTop >= headerBottom, $"正文应在面板头下方：头底 {headerBottom}，正文顶 {bodyTop}");

                panel.Hush();
                window.UpdateLayout();

                Assert.False(body.IsVisible, "收口之后生成中的那一块应消失");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void EachStepRowShowsItsIconTitleDotAndSummaryOnOneLine()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.StatusThinking);

            ChatStepSlot called = panel.Call("定位书籍", "定位书籍：恐怖复苏", busy: false, "BooksIcon", "恐怖复苏");
            ChatStep note = new(ChatStepKind.Note, header: ChatText.Thought, body: "先确认书名\n再看目录", iconKey: "ThinkIcon")
            {
                Suffix = ChatText.SummarySeconds(4)
            };
            ChatStep plain = new(ChatStepKind.Note, body: "模型说的一句话") { Plain = true };

            panel.Steps.Add(note);
            panel.Steps.Add(plain);
            panel.IsExpanded = true;

            ListBox messages = new()
            {
                ItemTemplateSelector = new MessageTemplateSelector(),
                ItemsSource = new[] { panel }
            };

            messages.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

            Window window = new()
            {
                Width = 520,
                Height = 480,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = messages
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                AppIcon[] icons = [.. All<AppIcon>(messages)];

                Assert.Contains(icons, icon => ReferenceEquals(icon.DataContext, called.Step) && icon.IconKey == "BooksIcon");
                Assert.Contains(icons, icon => ReferenceEquals(icon.DataContext, note) && icon.IconKey == "ThinkIcon");

                TextBlock toolSummary = Summary(messages, called.Step);
                TextBlock noteSummary = Summary(messages, note);

                Assert.Equal("恐怖复苏", toolSummary.Text);
                Assert.True(toolSummary.IsVisible);
                Assert.Equal(TextTrimming.CharacterEllipsis, toolSummary.TextTrimming);
                Assert.Equal("先确认书名", noteSummary.Text);
                Assert.True(noteSummary.IsVisible);
                Assert.True(Dot(messages, called.Step).IsVisible);
                Assert.True(Dot(messages, note).IsVisible);

                Assert.Contains(
                    All<TextBlock>(messages),
                    text => ReferenceEquals(text.DataContext, note) && text.Text == ChatText.SummarySeconds(4) && text.IsVisible);

                Assert.DoesNotContain(
                    All<ToggleButton>(messages),
                    toggle => ReferenceEquals(toggle.DataContext, plain) && toggle.IsVisible);

                note.IsExpanded = true;
                window.UpdateLayout();

                Assert.False(Summary(messages, note).IsVisible, "展开后正文已在下面，摘要不该再重复一遍");
                Assert.False(Dot(messages, note).IsVisible);
                Assert.True(Summary(messages, called.Step).IsVisible, "工具行展开后摘要是请求，结果在下面，两者不重复");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ASingleRoundOfThinkingOpensToAHeaderRowAndNeedsThatRowsOwnClickForTheText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            FixedClock clock = new();
            ChatBubble panel = new(ChatBubbleKind.Reasoning, clock, ChatText.Reasoning);

            panel.MarkThinking();

            ChatStep note = new(
                ChatStepKind.Note,
                header: ChatText.Thought,
                body: "只想了这一轮\n没有调用工具",
                clock: clock,
                iconKey: "ThinkIcon")
            {
                Seconds = 6
            };

            panel.Steps.Add(note);
            panel.Reasoned();

            ListBox messages = new()
            {
                ItemTemplateSelector = new MessageTemplateSelector(),
                ItemsSource = new[] { panel }
            };

            messages.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

            Window window = new()
            {
                Width = 520,
                Height = 400,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = messages
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                ListBox steps = All<ListBox>(messages).Single(viewer => viewer.MaxHeight == 240);

                Assert.Equal(Visibility.Collapsed, steps.Visibility);

                panel.IsExpanded = true;
                window.UpdateLayout();

                TextBlock header = All<TextBlock>(messages).Single(text =>
                    ReferenceEquals(text.DataContext, note) && text.Text == ChatText.Thought);

                Assert.True(header.IsVisible, "面板展开后该出「思考」表头行");

                FrameworkElement body = Prose(messages, note);

                Assert.False(body.IsVisible, "表头还没点就把正文摊开了，和多轮不同形");

                note.IsExpanded = true;
                window.UpdateLayout();

                Assert.True(Prose(messages, note).IsVisible, "点了表头行却没出正文");
                Assert.True(header.IsVisible, "正文展开后表头行要留在上面");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static ContentControl Prose(DependencyObject root, ChatStep step)
    {
        return All<ContentControl>(root).Single(control =>
            ReferenceEquals(control.DataContext, step) && control.Name == "ThinkingProse");
    }

    private static TextBlock Summary(DependencyObject root, ChatStep step)
    {
        return All<TextBlock>(root).Single(text =>
            ReferenceEquals(text.DataContext, step) && text.TextTrimming == TextTrimming.CharacterEllipsis);
    }

    private static Border Dot(DependencyObject root, ChatStep step)
    {
        return All<Border>(root).Single(border =>
            ReferenceEquals(border.DataContext, step) && border.Width == 2 && border.Height == 2);
    }

    private static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        List<T> found = [];

        Walk(root, found);

        return found;
    }

    private static void Walk<T>(DependencyObject node, List<T> found) where T : DependencyObject
    {
        if (node is T match)
        {
            found.Add(match);
        }

        int count = VisualTreeHelper.GetChildrenCount(node);

        for (int index = 0; index < count; index++)
        {
            Walk(VisualTreeHelper.GetChild(node, index), found);
        }
    }
}
