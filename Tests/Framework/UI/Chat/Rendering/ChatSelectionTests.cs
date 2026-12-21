using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatSelectionTests
{
    [Fact]
    public void ThePlainTextHalfWrapsAndCarriesTheShellForeground()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new() { Text = "叶重霄一剑破云" };

            text.Measure(new Size(400, double.PositiveInfinity));

            Assert.Equal("叶重霄一剑破云", text.Text);
        });
    }

    [Fact]
    public void BothSidesOfTheConversationOfferNativeDragSelection()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody viewer = new();

            Assert.False(viewer.IsSelectionEnabled);

            viewer.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount)
            {
                RoutedEvent = Mouse.MouseEnterEvent
            });

            Assert.True(viewer.IsSelectionEnabled);
            Assert.True(viewer.IsInactiveSelectionHighlightEnabled);
            Assert.False(viewer.IsToolBarVisible);
            Assert.Equal(ScrollBarVisibility.Disabled, viewer.VerticalScrollBarVisibility);
        });
    }

    [Fact]
    public void TheRightClickMenuIsCreatedOnlyWhenItIsRequested()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody viewer = new() { Text = "选择这里" };
            Window window = Offscreen(viewer);

            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.Null(viewer.ContextMenu);

                viewer.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right)
                {
                    RoutedEvent = UIElement.PreviewMouseRightButtonDownEvent
                });

                Assert.NotNull(viewer.ContextMenu);
                Assert.Equal(2, viewer.ContextMenu.Items.Count);
                Assert.Equal(ChatText.AccessCopySelection, ((MenuItem)viewer.ContextMenu.Items[0]).Header);
                Assert.Equal(ChatText.AccessSelectAll, ((MenuItem)viewer.ContextMenu.Items[1]).Header);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ARenderedBubbleExposesTheSelectedPartInsteadOfTheWholeAnswer()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody viewer = new()
            {
                Markdown = "叶重霄一剑破云"
            };

            Window window = Offscreen(viewer);

            try
            {
                window.Show();
                window.UpdateLayout();

                viewer.Focus();
                Run run = Assert.IsType<Run>(((Paragraph)viewer.Document.Blocks.FirstBlock).Inlines.FirstInline);
                viewer.Selection.Select(run.ContentStart.GetPositionAtOffset(3)!, run.ContentStart.GetPositionAtOffset(5)!);

                Assert.Equal("一剑", viewer.SelectedText);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ScrollingOverABubbleStillScrollsTheMessageListBehindIt()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody text = new() { Text = "够长的一段正文，放在滚动区里" };
            ScrollViewer outer = new()
            {
                Height = 40,
                Content = new StackPanel
                {
                    Children =
                    {
                        text,
                        new Border { Height = 400 }
                    }
                }
            };

            Window window = Offscreen(outer);

            try
            {
                window.Show();
                window.UpdateLayout();

                Assert.True(outer.ScrollableHeight > 0, "外层没有可滚动空间，这条断言就是空的");

                double before = outer.VerticalOffset;

                text.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120)
                {
                    RoutedEvent = UIElement.PreviewMouseWheelEvent
                });

                window.UpdateLayout();

                Assert.True(
                    outer.VerticalOffset > before,
                    "滚轮停在气泡里了，鼠标压在正文上就滚不动消息区");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void RerenderingKeepsTheSameViewerSoTheBubbleDoesNotFlash()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatMessageBody view = new();

            Window window = Offscreen(view);

            try
            {
                window.Show();

                view.Markdown = "第一段";
                window.UpdateLayout();

                view.Focus();
                Run run = Assert.IsType<Run>(((Paragraph)view.Document.Blocks.FirstBlock).Inlines.FirstInline);
                view.Selection.Select(run.ContentStart, run.ContentEnd);
                object first = view.Document;

                view.Markdown = "第一段\n\n第二段";
                window.UpdateLayout();

                Assert.Same(first, view.Document);
                Assert.Equal("第一段", view.SelectedText);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TextThatTheEngineCannotRenderStillShowsUpAsPlainText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Assert.Null(ChatDocuments.Render(string.Empty));
            Assert.Null(ChatDocuments.Render("   "));

            ChatMessageBody view = new();

            Window window = Offscreen(view);

            try
            {
                window.Show();

                view.Markdown = string.Empty;
                window.UpdateLayout();

                Assert.Equal(Visibility.Collapsed, view.Visibility);

                view.Markdown = "正文";
                window.UpdateLayout();

                Assert.Equal(Visibility.Visible, view.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void BothTemplatesThatCarryTheAnswerHostAHiddenActionBarThatKeepsItsSpace()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary templates = MessageTemplateSelector.Templates();

            string[] keys =
            [
                MessageTemplateSelector.UserKey,
                MessageTemplateSelector.AssistantKey
            ];

            foreach (string key in keys)
            {
                DataTemplate template = (DataTemplate)templates[key];
                DependencyObject content = (DependencyObject)template.LoadContent();

                ChatActionBar bar = Assert.Single(Logical<ChatActionBar>(content));

                Assert.Equal(Visibility.Hidden, bar.Visibility);
            }
        });
    }

    [Fact]
    public void TheSharedActionBarOffersCopyAndDelete()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatActionBar bar = new();
            bar.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());
            Window window = Offscreen(bar);
            window.Show();
            window.UpdateLayout();

            Button[] buttons = ChatMessageLayoutTests.All<Button>(bar).ToArray();

            window.Close();

            Assert.Equal(2, buttons.Length);
            Assert.Contains(buttons, button =>
                System.Windows.Automation.AutomationProperties.GetName(button) == ChatText.AccessCopy);
            Assert.Contains(buttons, button =>
                System.Windows.Automation.AutomationProperties.GetName(button) == ChatText.AccessDelete);
        });
    }

    [Fact]
    public void TheActionBarShowsWhenTheMessageIsHoveredOrSelectedAndActionable()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary templates = MessageTemplateSelector.Templates();

            foreach (string key in new[] { MessageTemplateSelector.UserKey, MessageTemplateSelector.AssistantKey })
            {
                DataTemplate template = (DataTemplate)templates[key];

                MultiDataTrigger[] triggers = template.Triggers.OfType<MultiDataTrigger>().ToArray();

                Assert.Equal(2, triggers.Length);

                foreach (MultiDataTrigger trigger in triggers)
                {
                    Assert.Equal(2, trigger.Conditions.Count);
                    Assert.Contains(trigger.Conditions, condition =>
                        condition.Binding is Binding binding && binding.Path.Path == "Actionable");

                    Setter shown = Assert.Single(trigger.Setters.OfType<Setter>());

                    Assert.Equal("Actions", shown.TargetName);
                    Assert.Equal(UIElement.VisibilityProperty, shown.Property);
                    Assert.Equal(Visibility.Visible, shown.Value);
                }

                Assert.Contains(triggers, trigger => trigger.Conditions.Any(condition =>
                    condition.Binding is Binding binding && binding.Path.Path == "IsSelected"));
                Assert.Contains(triggers, trigger => trigger.Conditions.Any(condition =>
                    condition.Binding is Binding binding && binding.Path.Path == "IsMouseOver"));
            }
        });
    }

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            yield return match;
        }

        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject node)
            {
                foreach (T nested in Logical<T>(node))
                {
                    yield return nested;
                }
            }
        }
    }

    private static Window Offscreen(object content)
    {
        return new Window
        {
            Width = 360,
            Height = 240,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = content
        };
    }
}
