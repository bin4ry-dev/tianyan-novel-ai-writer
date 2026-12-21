using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatSelectionDismissalTests
{
    [Theory]
    [InlineData("Blank")]
    [InlineData("Button")]
    [InlineData("Composer")]
    [InlineData("OtherMessage")]
    public void OneClickOutsideTheSelectedBodyReallyClearsItsSelection(string target)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            double width = stage.First.ActualWidth;
            double height = stage.First.ActualHeight;
            int renders = stage.First.RenderPasses;

            UIElement outside = target switch
            {
                "Button" => stage.Button,
                "Composer" => stage.Composer,
                "OtherMessage" => stage.Second,
                _ => stage.Blank
            };

            Press(outside);
            stage.Window.UpdateLayout();

            Assert.True(stage.First.Selection.IsEmpty);
            Assert.Equal(string.Empty, stage.First.SelectedText);
            Assert.False(ApplicationCommands.Copy.CanExecute(null, stage.First));
            Assert.Equal(width, stage.First.ActualWidth, 3);
            Assert.Equal(height, stage.First.ActualHeight, 3);
            Assert.Equal(renders, stage.First.RenderPasses);
        });
    }

    [Fact]
    public void AClickOnAnUnfocusableAreaClearsTheSelectionEvenWhenKeyboardFocusNeverMoves()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            IInputElement? focused = Keyboard.FocusedElement;

            Assert.False(stage.Blank.Focusable);
            Press(stage.Blank);

            Assert.Same(focused, Keyboard.FocusedElement);
            Assert.True(stage.First.Selection.IsEmpty);
        });
    }

    [Fact]
    public void AClickOnTheSelectedWordsClearsThemBeforeANewDragCanStart()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            Run run = (Run)((Paragraph)stage.First.Document.Blocks.FirstBlock).Inlines.FirstInline;

            run.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            {
                RoutedEvent = Mouse.PreviewMouseDownEvent
            });

            Assert.True(stage.First.Selection.IsEmpty);
        });
    }

    [Fact]
    public void SelectingAnotherMessageDoesNotLeaveAnInactiveSelectionOnThePreviousOne()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            Select(stage.Second, "另一条");

            Assert.True(stage.First.Selection.IsEmpty);
            Assert.Equal("另一条", stage.Second.SelectedText);

            Press(stage.Blank);

            Assert.True(stage.Second.Selection.IsEmpty);
        });
    }

    [Fact]
    public void CopyingByKeyboardKeepsTheSelectionUntilTheNextClickAndDoesNotChangeTheCopiedText()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");

            ApplicationCommands.Copy.Execute(null, stage.First);

            Assert.Equal(["消息"], stage.Copied);
            Assert.Equal("消息", stage.First.SelectedText);

            Press(stage.Blank);

            Assert.True(stage.First.Selection.IsEmpty);
            Assert.Equal(["消息"], stage.Copied);
        });
    }

    [Fact]
    public void TheSelectionSurvivesOpeningAndClickingItsCopyMenu()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            Press(stage.First, MouseButton.Right);

            Assert.Equal("消息", stage.First.SelectedText);
            Assert.NotNull(stage.First.ContextMenu);
            ContextMenu menu = stage.First.ContextMenu;
            menu.PlacementTarget = stage.First;
            menu.IsOpen = true;
            stage.Window.UpdateLayout();

            try
            {
                MenuItem copy = (MenuItem)menu.Items[0];
                Press(copy);

                Assert.Equal("消息", stage.First.SelectedText);
                Assert.True(ApplicationCommands.Copy.CanExecute(null, copy.CommandTarget));
                ApplicationCommands.Copy.Execute(null, copy.CommandTarget);

                Assert.Equal(["消息"], stage.Copied);
            }
            finally
            {
                menu.IsOpen = false;
            }

            Press(stage.Blank);

            Assert.True(stage.First.Selection.IsEmpty);
        });
    }

    [Fact]
    public void ClickingOutsideAlsoClearsAnEmbeddedCodeBlocksSelection()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            stage.First.Text = string.Empty;
            stage.First.Markdown = "```csharp\nint value = 1;\n```";
            stage.Window.UpdateLayout();
            ICSharpCode.AvalonEdit.TextEditor editor = Assert.Single(ChatMessageLayoutTests.All<ICSharpCode.AvalonEdit.TextEditor>(stage.First));
            editor.Focus();
            Press(editor.TextArea);
            editor.Select(editor.Text.IndexOf("value", StringComparison.Ordinal), 5);

            ApplicationCommands.Copy.Execute(null, editor.TextArea);
            Assert.Equal(["value"], stage.Copied);

            Press(stage.Blank);

            Assert.Equal(0, editor.SelectionLength);
            Assert.False(ApplicationCommands.Copy.CanExecute(null, editor.TextArea));
        });
    }

    [Fact]
    public void DeactivatingTheWindowClearsTheSelectionInsteadOfLeavingAnInactiveHighlight()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");

            stage.Window.Deactivate();

            Assert.True(stage.First.Selection.IsEmpty);
        });
    }

    [Fact]
    public void AnUnloadedBodyDropsItsSelectionAndCanTrackClicksAgainAfterBeingReloaded()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using Stage stage = new();
            Select(stage.First, "消息");
            stage.Panel.Children.Remove(stage.First);
            stage.Window.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);

            Assert.True(stage.First.Selection.IsEmpty);

            stage.Panel.Children.Insert(0, stage.First);
            stage.Window.UpdateLayout();
            Select(stage.First, "消息");
            Press(stage.Blank);

            Assert.True(stage.First.Selection.IsEmpty);
        });
    }

    private static void Select(ChatMessageBody body, string text)
    {
        body.Focus();
        Press(body);
        Run run = (Run)((Paragraph)body.Document.Blocks.FirstBlock).Inlines.FirstInline;
        int index = run.Text.IndexOf(text, StringComparison.Ordinal);
        body.Selection.Select(run.ContentStart.GetPositionAtOffset(index)!, run.ContentStart.GetPositionAtOffset(index + text.Length)!);

        Assert.Equal(text, body.SelectedText);
    }

    private static void Press(UIElement element, MouseButton button = MouseButton.Left)
    {
        element.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, button)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent
        });
    }

    private sealed class TestWindow : Window
    {
        public void Deactivate()
        {
            OnDeactivated(EventArgs.Empty);
        }
    }

    private sealed class Stage : IDisposable
    {
        public ChatMessageBody First { get; } = new() { Text = "第一条消息里的文字" };

        public ChatMessageBody Second { get; } = new() { Text = "另一条消息正文" };

        public Border Blank { get; } = new() { Height = 50, Focusable = false };

        public Button Button { get; } = new() { Content = "其他操作" };

        public TextBox Composer { get; } = new();

        public StackPanel Panel { get; } = new();

        public List<string> Copied { get; } = [];

        public TestWindow Window { get; }

        public Stage()
        {
            First.CopySelectionCommand = new RelayCommand<string?>(text => Copied.Add(text!));
            Second.CopySelectionCommand = First.CopySelectionCommand;
            Panel.Children.Add(First);
            Panel.Children.Add(Second);
            Panel.Children.Add(Blank);
            Panel.Children.Add(Button);
            Panel.Children.Add(Composer);
            Window = new TestWindow
            {
                Width = 480,
                Height = 600,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = Panel
            };
            Window.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());
            Window.Show();
            Window.UpdateLayout();
        }

        public void Dispose()
        {
            Mouse.Capture(null);
            Window.Close();
        }
    }
}
