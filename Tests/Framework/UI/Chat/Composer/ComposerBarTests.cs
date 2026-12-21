using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Controls;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ComposerBarTests
{
    [Fact]
    public void TheInputBoxOffersAPlaceholderAndCanBeDraggedTaller()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ComposerBar bar = new();

            RichTextBox input = Assert.IsType<RichTextBox>(bar.FindName("InputBox"));

            TextBlock placeholder = Assert.IsType<TextBlock>(bar.FindName("InputPlaceholder"));

            Assert.False(string.IsNullOrEmpty(placeholder.Text));
            Assert.Equal(Visibility.Visible, placeholder.Visibility);
            Assert.True(input.MaxHeight >= 400, $"输入框最高只有 {input.MaxHeight}，贴一大段原文装不下");
            Assert.NotNull(bar.FindName("ResizeGrip"));
        });
    }

    [Fact]
    public void TheFirstLineSitsAsFarFromTheTopEdgeAsTheToolbarSitsFromTheBottomEdge()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ComposerBar bar = new();

            Window window = new()
            {
                Width = 520,
                Height = 240,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = bar
            };

            try
            {
                window.Show();

                RichTextBox input = Assert.IsType<RichTextBox>(bar.FindName("InputBox"));
                ComboBox model = Assert.IsType<ComboBox>(bar.FindName("ModelBox"));

                input.Document = new System.Windows.Documents.FlowDocument(
                    new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("那就少一点")));

                window.UpdateLayout();

                Border shell = Assert.IsType<Border>(bar.Content);
                Grid toolbar = Assert.IsType<Grid>(VisualTreeHelper.GetParent(model));

                Rect caret = input.Document.ContentStart
                    .GetInsertionPosition(System.Windows.Documents.LogicalDirection.Forward)
                    .GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward);

                double top = input.TranslatePoint(new Point(0, caret.Top), shell).Y;
                double bottom = shell.ActualHeight - toolbar.TranslatePoint(new Point(0, toolbar.ActualHeight), shell).Y;

                Assert.True(
                    Math.Abs(top - bottom) <= 1,
                    $"首行离上边 {top:0.#}，工具行离下边 {bottom:0.#}，上下内间距不一致");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void AClickOnTheParameterPanelIsEatenThereSoTheComboBoxNeverGetsToCloseTheDropDown()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Border panel = Panel(out Window window);

            try
            {
                Assert.True(Handled(panel), "面板没有吃掉这一下，事件会冒到 ComboBox 上把整个下拉关掉");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void AClickOnTheModelListStaysUnhandledBecausePickingAModelIsSupposedToClose()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Border panel = Panel(out Window window);

            try
            {
                Assert.False(
                    Handled(Sibling(panel)),
                    "模型清单那一下也被吃掉了，选完模型下拉不会收起来");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheParameterPanelStaysEnabledOtherwiseADisabledPanelWouldNotSeeTheClickAtAll()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Border panel = Panel(out Window window);

            try
            {
                Assert.True(panel.IsEnabled, "面板自己被禁用了，鼠标事件根本不会停在它这一层");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static bool Handled(UIElement target)
    {
        MouseButtonEventArgs clicked = new(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        };

        target.RaiseEvent(clicked);

        return clicked.Handled;
    }

    private static Border Panel(out Window window)
    {
        ComposerBar bar = new();

        window = new Window
        {
            Width = 520,
            Height = 240,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = bar
        };

        window.Show();
        window.UpdateLayout();

        ComboBox box = Assert.IsType<ComboBox>(bar.FindName("ModelBox"));

        box.ApplyTemplate();

        object? found = box.Template.FindName("TunePanel", box);

        Assert.NotNull(found);

        return Assert.IsType<Border>(found);
    }

    private static Border Sibling(Border panel)
    {
        StackPanel row = Assert.IsType<StackPanel>(VisualTreeHelper.GetParent(panel));

        foreach (object child in row.Children)
        {
            if (child is Border candidate && !ReferenceEquals(candidate, panel))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("弹出层里只剩下参数面板，模型清单那一格不见了");
    }
}
