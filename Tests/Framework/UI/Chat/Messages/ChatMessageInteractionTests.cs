using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatMessageInteractionTests
{
    [Theory]
    [InlineData(ChatBubbleKind.User)]
    [InlineData(ChatBubbleKind.Assistant)]
    public void BothTemplatesUseExactlyOneSelectableBodyAndRouteOnlyItsSelection(ChatBubbleKind kind)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            List<string> copied = [];
            ChatBubble bubble = new(kind, new FixedClock(), body: "叶重霄一剑破云")
            {
                CanCopy = true,
                CanDelete = true
            };

            if (kind == ChatBubbleKind.Assistant)
            {
                bubble.Finish();
            }

            ListBox messages = ChatMessageLayoutTests.CreateList([bubble]);
            messages.DataContext = new CopyHost(new RelayCommand<string?>(text => copied.Add(text!)));
            Window window = ChatMessageLayoutTests.Offscreen(messages);

            try
            {
                window.Show();
                window.UpdateLayout();

                ChatMessageBody body = Assert.Single(ChatMessageLayoutTests.All<ChatMessageBody>(messages));
                body.Focus();
                Select(body, "一剑");

                Assert.True(ApplicationCommands.Copy.CanExecute(null, body));
                ApplicationCommands.Copy.Execute(null, body);

                Assert.Equal(["一剑"], copied);
                Assert.Equal("叶重霄一剑破云", bubble.Body);

                body.Selection.Select(body.Document.ContentStart, body.Document.ContentStart);

                Assert.False(ApplicationCommands.Copy.CanExecute(null, body));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void UserTextKeepsMarkdownSymbolsAndMentionColoursWithoutBecomingMarkdown()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new()
            {
                Text = "# 标题\n**改 @林东**\n\n`原样保留`",
                Mentions = ["林东"]
            };
            Window window = Open(body);

            try
            {
                Assert.Equal(body.Text, Words(body).TrimEnd('\r', '\n'));
                Assert.Equal(0, body.RenderPasses);

                Run mention = Runs(body.Document).Single(run => run.Text == "@林东");

                Assert.NotEqual(DependencyProperty.UnsetValue, mention.ReadLocalValue(TextElement.ForegroundProperty));
                Select(body, "林东");
                Assert.Equal("林东", body.SelectedText);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void PlainTextTailUpdatesKeepTheDocumentParagraphAndSelectedWords()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Tail = "前面一段文字" };
            Window window = Open(body);

            try
            {
                Select(body, "一段文字");
                FlowDocument document = body.Document;
                Block paragraph = document.Blocks.FirstBlock;

                for (int index = 0; index < 50; index++)
                {
                    body.Tail += "追加";
                    window.UpdateLayout();

                    Assert.Equal("一段文字", body.SelectedText);
                    Assert.Same(document, body.Document);
                    Assert.Same(paragraph, body.Document.Blocks.FirstBlock);
                }

                Assert.Equal(0, body.RenderPasses);
                Assert.Contains(body.Tail, Words(body));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void SelectingAcrossTheRenderedAndUnfinishedPartsUsesOneContinuousSelection()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Markdown = "第一段\n\n", Tail = "第二段" };
            Window window = Open(body);

            try
            {
                Run first = Runs(body.Document).First();
                Run last = Runs(body.Document).Last();
                body.Selection.Select(first.ContentStart.GetPositionAtOffset(1)!, last.ContentEnd);

                Assert.Equal("一段\r\n第二段", body.SelectedText);

                body.Markdown = "第一段\n\n第二段\n\n";
                body.Tail = "第三段";
                window.UpdateLayout();

                Assert.Equal("一段\r\n第二段", body.SelectedText);
                Assert.Equal(2, body.RenderPasses);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TurningAnUnfinishedParagraphIntoMarkdownKeepsTheSelectedWordsAfterSyntaxDisappears()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Tail = "**开头**，保留这几个字" };
            Window window = Open(body);

            try
            {
                Select(body, "这几个字");

                body.Markdown = body.Tail;
                body.Tail = string.Empty;
                window.UpdateLayout();

                Assert.Equal("这几个字", body.SelectedText);
                Assert.Equal("开头，保留这几个字\r\n", Words(body));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TailOnlyChangesNeverReparseTheCompletedMarkdown()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Markdown = "# 标题\n\n", Tail = "正文" };
            Window window = Open(body);

            try
            {
                FlowDocument document = body.Document;
                Block heading = document.Blocks.FirstBlock;

                for (int index = 0; index < 100; index++)
                {
                    body.Tail += "字";
                    window.UpdateLayout();
                }

                Assert.Same(document, body.Document);
                Assert.Same(heading, body.Document.Blocks.FirstBlock);
                Assert.Equal(1, body.RenderPasses);
                Assert.Equal(2, body.Document.Blocks.Count);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ReusingAContainerForAnotherMessageClearsTheOldSelectionAndTheOldMentionColours()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new()
            {
                DataContext = new ChatBubble(ChatBubbleKind.User, new FixedClock()),
                Text = "第一条 @林东",
                Mentions = ["林东"]
            };
            Window window = Open(body);

            try
            {
                Select(body, "第一条");
                body.DataContext = new ChatBubble(ChatBubbleKind.User, new FixedClock());
                body.Text = "第二条 普通文字";
                body.Mentions = [];
                window.UpdateLayout();

                Assert.True(body.Selection.IsEmpty);
                Assert.Equal("第二条 普通文字\r\n", Words(body));
                Assert.All(Runs(body.Document), run => Assert.Equal(DependencyProperty.UnsetValue, run.ReadLocalValue(TextElement.ForegroundProperty)));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void FontAndThemeChangesReachTheExistingDocumentWithoutReparsingIt()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Text = "普通文字 @林东", Mentions = ["林东"] };
            Window window = Open(body);

            try
            {
                FlowDocument document = body.Document;
                body.FontSize = 22;
                body.FontFamily = new FontFamily("Consolas");
                body.FontWeight = FontWeights.SemiBold;
                body.FontStyle = FontStyles.Italic;
                body.FlowDirection = FlowDirection.RightToLeft;
                body.Resources["ShellAccentBrush"] = Brushes.Crimson;
                window.UpdateLayout();

                Assert.Same(document, body.Document);
                Assert.Equal(22, document.FontSize);
                Assert.Equal("Consolas", document.FontFamily.Source);
                Assert.Equal(FontWeights.SemiBold, document.FontWeight);
                Assert.Equal(FontStyles.Italic, document.FontStyle);
                Assert.Equal(FlowDirection.RightToLeft, document.FlowDirection);
                Assert.Equal(Brushes.Crimson, Runs(document).Single(run => run.Text == "@林东").Foreground);
                Assert.Equal(0, body.RenderPasses);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ComplexMarkdownKeepsTheSameBlockTypesAndContentAsTheExistingRenderer()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            const string source = "# 标题\n\n**强调**和[链接](https://example.com)\n\n- 第一项\n- 第二项\n\n> 引用\n\n| 甲 | 乙 |\n| --- | --- |\n| 一 | 二 |\n\n```csharp\nint value = 1;\n```";
            FlowDocument expected = ChatDocuments.Render(source)!;
            ChatMessageBody body = new() { Markdown = source };
            Window window = Open(body);

            try
            {
                Assert.Equal(expected.Blocks.Select(block => block.GetType()), body.Document.Blocks.Select(block => block.GetType()));
                Assert.Equal(new TextRange(expected.ContentStart, expected.ContentEnd).Text, Words(body));
                Assert.Contains("强调", Words(body));
                UIElement embedded = body.Document.Blocks.OfType<BlockUIContainer>().Single().Child;
                Assert.Equal(expected.Blocks.OfType<BlockUIContainer>().Single().Child.GetType(), embedded.GetType());
                Assert.Contains(ChatMessageLayoutTests.All<ICSharpCode.AvalonEdit.TextEditor>(embedded), editor => editor.Text.Contains("int value = 1;", StringComparison.Ordinal));
                Assert.Equal(1, body.RenderPasses);
                Assert.True(body.ActualHeight > 0);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void CodeBlockSelectionUsesTheSameClipboardCommandInsteadOfWritingDirectlyToTheSystem()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            List<string> copied = [];
            ChatMessageBody body = new()
            {
                Markdown = "```csharp\nint value = 1;\n```",
                CopySelectionCommand = new RelayCommand<string?>(text => copied.Add(text!))
            };
            Window window = Open(body);

            try
            {
                ICSharpCode.AvalonEdit.TextEditor editor = Assert.Single(ChatMessageLayoutTests.All<ICSharpCode.AvalonEdit.TextEditor>(body));
                Assert.Contains("int value = 1;", editor.Text);
                Assert.True(editor.IsReadOnly);
                editor.Select(editor.Text.IndexOf("value", StringComparison.Ordinal), 5);

                Assert.True(ApplicationCommands.Copy.CanExecute(null, editor.TextArea));
                ApplicationCommands.Copy.Execute(null, editor.TextArea);

                Assert.Equal(["value"], copied);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void StartingASelectionStopsAutomaticFollowingUntilTheReaderReturnsToTheBottom()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Assistant, new FixedClock(), body: string.Concat(Enumerable.Repeat("一整段正文。\n\n", 100)));
            bubble.Finish();
            ListBox messages = ChatMessageLayoutTests.CreateList([bubble]);
            Window window = ChatMessageLayoutTests.Offscreen(messages);
            MessageScroller scroller = new();

            try
            {
                window.Show();
                window.UpdateLayout();
                Assert.True(scroller.Attach(messages));
                scroller.Flush();
                window.UpdateLayout();

                ChatMessageBody body = Assert.Single(ChatMessageLayoutTests.All<ChatMessageBody>(messages));
                body.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent
                });

                Assert.False(scroller.IsFollowing);
                double parked = scroller.Viewer!.VerticalOffset;
                bubble.Markdown += "继续追加一段。\n\n";
                window.UpdateLayout();
                scroller.Flush();
                window.UpdateLayout();
                Assert.Equal(parked, scroller.Viewer.VerticalOffset, 1);

                scroller.Viewer.ScrollToTop();
                window.UpdateLayout();
                scroller.Viewer.ScrollToEnd();
                window.UpdateLayout();

                Assert.True(scroller.IsFollowing);
            }
            finally
            {
                Mouse.Capture(null);
                scroller.Detach();
                window.Close();
            }
        });
    }

    [Fact]
    public void HeadingsAndParagraphsKeepTheExistingRendererFormatting()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Markdown = "# 标题\n\n普通正文", FontSize = 14 };
            Window window = Open(body);

            try
            {
                FlowDocument expected = ChatDocuments.Render(body.Markdown)!;
                expected.FontSize = body.FontSize;
                ChatDocuments.Accent(expected, body.FontSize);
                Paragraph expectedHeading = (Paragraph)expected.Blocks.FirstBlock;
                Paragraph heading = (Paragraph)body.Document.Blocks.FirstBlock;
                Paragraph paragraph = (Paragraph)body.Document.Blocks.LastBlock;

                Assert.Equal(expectedHeading.ReadLocalValue(TextElement.ForegroundProperty), heading.ReadLocalValue(TextElement.ForegroundProperty));
                Assert.Equal(expectedHeading.FontSize, heading.FontSize);
                Assert.Equal(expectedHeading.Inlines.FirstInline.FontSize, heading.Inlines.FirstInline.FontSize);
                Assert.Equal(expectedHeading.Inlines.FirstInline.FontWeight, heading.Inlines.FirstInline.FontWeight);
                Assert.Equal(body.FontSize, paragraph.FontSize);
                Assert.Equal(DependencyProperty.UnsetValue, paragraph.ReadLocalValue(TextElement.ForegroundProperty));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void MarkdownThatFallsBackToPlainTextStillSupportsSelectionAndCopy()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Markdown = "   " };
            Window window = Open(body);

            try
            {
                Assert.Equal(0, body.RenderPasses);
                Assert.Equal(Visibility.Visible, body.Visibility);
                Select(body, "  ");
                Assert.Equal("  ", body.SelectedText);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ClickingWithoutSelectingKeepsTheExistingAutomaticFollowing()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Assistant, new FixedClock(), body: "正文");
            bubble.Finish();
            ListBox messages = ChatMessageLayoutTests.CreateList([bubble]);
            Window window = ChatMessageLayoutTests.Offscreen(messages);
            MessageScroller scroller = new();

            try
            {
                window.Show();
                window.UpdateLayout();
                Assert.True(scroller.Attach(messages));
                ChatMessageBody body = Assert.Single(ChatMessageLayoutTests.All<ChatMessageBody>(messages));
                body.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.PreviewMouseDownEvent
                });
                body.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Mouse.MouseUpEvent
                });

                Assert.True(scroller.IsFollowing);
            }
            finally
            {
                Mouse.Capture(null);
                scroller.Detach();
                window.Close();
            }
        });
    }

    [Fact]
    public void TheUnifiedViewerRetainsTheNativeFindCommand()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody body = new() { Text = "查找一段文字" };
            Window window = Open(body);

            try
            {
                Assert.True(ApplicationCommands.Find.CanExecute(null, body));
                ApplicationCommands.Find.Execute(null, body);
                window.UpdateLayout();

                Decorator findHost = Assert.IsAssignableFrom<Decorator>(body.Template.FindName("PART_FindToolBarHost", body));
                Assert.NotNull(findHost.Child);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private sealed record CopyHost(ICommand CopySelectionCommand);

    private static Window Open(ChatMessageBody body)
    {
        Window window = ChatMessageLayoutTests.Offscreen(body);
        window.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());
        window.Resources["ShellAccentBrush"] = Brushes.RoyalBlue;
        window.Show();
        window.UpdateLayout();
        body.Focus();

        return window;
    }

    private static string Words(ChatMessageBody body)
    {
        return new TextRange(body.Document.ContentStart, body.Document.ContentEnd).Text;
    }

    private static void Select(ChatMessageBody body, string text)
    {
        Run run = Runs(body.Document).First(candidate => candidate.Text.Contains(text, StringComparison.Ordinal));
        int index = run.Text.IndexOf(text, StringComparison.Ordinal);
        body.Selection.Select(run.ContentStart.GetPositionAtOffset(index)!, run.ContentStart.GetPositionAtOffset(index + text.Length)!);
    }

    private static IEnumerable<Run> Runs(FlowDocument document)
    {
        TextPointer? position = document.ContentStart;
        HashSet<Run> seen = [];

        while (position is not null && position.CompareTo(document.ContentEnd) < 0)
        {
            if (position.Parent is Run run && seen.Add(run))
            {
                yield return run;
            }

            position = position.GetNextContextPosition(LogicalDirection.Forward);
        }
    }
}
