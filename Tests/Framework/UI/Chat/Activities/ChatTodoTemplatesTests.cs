using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ChatTodoTemplatesTests
{
    [Fact]
    public void ARowThatTurnsRunningStartsSpinningInsteadOfThrowingOnAFrozenTransform()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatTodo todo = new("Place", "地点 1/2", AgentPlanLineState.Pending);

            Shown(Template("ChatTodoRowTemplate"), todo, 320, window =>
            {
                todo.State = AgentPlanLineState.Running;

                window.UpdateLayout();

                Assert.True(Spinning(window), "进行中那一行的转圈没有真的转起来");

                todo.State = AgentPlanLineState.Done;

                window.UpdateLayout();

                Path mark = Descendants<Path>(window).Single(path => path.Name == "Mark");
                Path track = Descendants<Path>(window).Single(path => path.Name == "Track");
                Path glyph = Descendants<Path>(window).Single(path => path.Name == "Glyph");

                Assert.Equal(Visibility.Collapsed, track.Visibility);
                Assert.Equal(Visibility.Visible, glyph.Visibility);
                Assert.False(Assert.IsType<RotateTransform>(mark.RenderTransform).IsFrozen);
            });
        });
    }

    [Fact]
    public void ARowThatIsAlreadyRunningWhenItFirstAppearsSpinsWithoutCrashing()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatTodo todo = new("Place", "地点 1/2", AgentPlanLineState.Running);

            Shown(Template("ChatTodoRowTemplate"), todo, 320, window =>
            {
                Assert.True(Spinning(window), "一出现就是进行中的那一行没有转起来");
            });
        });
    }

    [Fact]
    public void ASkippedRowSaysSoUnderItsTitle()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatTodo todo = new("Place", "地点 ×2", AgentPlanLineState.Skipped);

            Shown(Template("ChatTodoRowTemplate"), todo, 320, window =>
            {
                TextBlock note = Descendants<TextBlock>(window).Single(block => block.Text == ChatText.StatusTodoSkipped);

                Assert.Equal(Visibility.Visible, note.Visibility);
            });
        });
    }

    [Fact]
    public void EveryRowTellsAScreenReaderWhatStateItIsIn()
    {
        foreach (AgentPlanLineState state in System.Enum.GetValues<AgentPlanLineState>())
        {
            Assert.False(
                string.IsNullOrEmpty(ChatTodoStatusConverter.Spoken(state)),
                $"{state} 这一档没有给读屏软件的说法");
        }
    }

    [Fact]
    public void TheChevronTurnsWhenThePlanCardIsOpened()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble card = Planned("第 1 / 2 步");

            card.IsExpanded = true;

            Shown(Template(MessageTemplateSelector.ProgressKey), card, 360, window =>
            {
                TextBlock chevron = Descendants<TextBlock>(window).First(block => block.Text == ">");

                RotateTransform turned = Assert.IsType<RotateTransform>(chevron.RenderTransform);

                Assert.Equal(90, turned.Angle);
            });
        });
    }

    [Fact]
    public void ALongHeaderWrapsInsideTheCardInsteadOfRunningOffTheEdge()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            string headline = string.Concat(Enumerable.Repeat("已完成 120 / 300 章 · 第一百二十章 雾港码头的午夜来电", 3));

            ChatBubble card = new(ChatBubbleKind.Progress, new FixedClock(), headline);

            Shown(Template(MessageTemplateSelector.ProgressKey), card, 300, window =>
            {
                TextBlock header = Descendants<TextBlock>(window).First(block => block.Text == headline);

                Assert.True(
                    header.ActualWidth <= 300,
                    $"标题量出来 {header.ActualWidth:0} 宽，超出卡片的 300，被截掉了");
            });
        });
    }

    private static ChatBubble Planned(string header)
    {
        ChatBubble card = new(ChatBubbleKind.Progress, new FixedClock(), header);

        card.Retodo(
        [
            new ChatTodo("Character", "角色 3/3", AgentPlanLineState.Done),
            new ChatTodo("Place", "地点 1/2", AgentPlanLineState.Running)
        ]);

        return card;
    }

    private static DataTemplate Template(string key)
    {
        return Assert.IsType<DataTemplate>(MessageTemplateSelector.Templates()[key]);
    }

    private static void Shown(DataTemplate template, object content, double width, System.Action<Window> check)
    {
        Window window = new()
        {
            Width = width,
            SizeToContent = SizeToContent.Height,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = new ContentControl { Content = content, ContentTemplate = template }
        };

        try
        {
            window.Show();
            window.UpdateLayout();

            check(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static bool Spinning(DependencyObject root)
    {
        Path mark = Descendants<Path>(root).Single(path => path.Name == "Mark");

        RotateTransform spin = Assert.IsType<RotateTransform>(mark.RenderTransform);

        return spin.HasAnimatedProperties;
    }

    private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root)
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

            foreach (T deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }
}
