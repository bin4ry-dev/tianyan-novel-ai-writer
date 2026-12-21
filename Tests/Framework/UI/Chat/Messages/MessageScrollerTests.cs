using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class MessageScrollerTests
{
    [Fact]
    public void StreamingKeepsTheNewestMessageInView()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.Grow(60);

                Assert.True(stage.Viewer.ScrollableHeight > 0, "内容没有超过一屏，这条断言就是空的");
                Assert.True(stage.Scroller.IsFollowing);
                Assert.Equal(stage.Viewer.ScrollableHeight, stage.Viewer.VerticalOffset, 1);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void ScrollingUpStopsTheFollowingSoNewMessagesDoNotYankTheViewAway()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.Grow(60);

                stage.To(stage.Viewer.ScrollableHeight - (MessageScroller.LeaveDistance * 4));

                Assert.False(stage.Scroller.IsFollowing);

                double parked = stage.Viewer.VerticalOffset;

                stage.Grow(20);

                Assert.False(stage.Scroller.IsFollowing);
                Assert.Equal(parked, stage.Viewer.VerticalOffset, 1);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void ScrollingBackToTheBottomPicksTheFollowingUpAgain()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.Grow(60);

                stage.To(stage.Viewer.ScrollableHeight - (MessageScroller.LeaveDistance * 4));

                Assert.False(stage.Scroller.IsFollowing);

                stage.To(stage.Viewer.ScrollableHeight);

                Assert.True(stage.Scroller.IsFollowing);

                stage.Grow(20);

                Assert.Equal(stage.Viewer.ScrollableHeight, stage.Viewer.VerticalOffset, 1);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void AGrowingLastMessageScrollsWithoutAnythingBeingAdded()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.Grow(60);

                double before = stage.Viewer.VerticalOffset;

                stage.Stretch();

                Assert.True(
                    stage.Viewer.VerticalOffset > before,
                    "最后一条自己变长时没有跟着滚，流式输出到屏幕外就看不见了");

                Assert.Equal(stage.Viewer.ScrollableHeight, stage.Viewer.VerticalOffset, 1);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void AHostThatNeverGetsAScrollViewerJustReportsItInsteadOfThrowing()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            MessageScroller scroller = new();

            Assert.False(scroller.Attach(new ItemsControl()));
            Assert.Null(scroller.Viewer);

            scroller.Queue();
            scroller.Detach();
        });
    }

    private sealed class Stage
    {
        private readonly ObservableCollection<ChatBubble> _messages = [];

        private readonly FixedClock _clock = new();

        private ListBox _list = null!;

        private Window _window = null!;

        public MessageScroller Scroller { get; } = new();

        public ScrollViewer Viewer => Scroller.Viewer!;

        public static Stage Open()
        {
            Stage stage = new();

            stage._list = new ListBox
            {
                Style = Styles()["MessageListStyle"] as Style,
                ItemTemplate = Rows(),
                ItemsSource = stage._messages
            };

            stage._window = new Window
            {
                Width = 360,
                Height = 240,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = stage._list
            };

            stage._window.Show();
            stage._window.UpdateLayout();

            Assert.True(stage.Scroller.Attach(stage._list), "没有拿到消息列表内层的 ScrollViewer");

            return stage;
        }

        public void Grow(int count)
        {
            for (int index = 0; index < count; index++)
            {
                _messages.Add(new ChatBubble(
                    ChatBubbleKind.Assistant,
                    _clock,
                    body: "第 " + index + " 条消息，够长才能把一屏撑满，不然滚动条不出现"));
            }

            Settle();
        }

        public void Stretch()
        {
            ChatBubble last = _messages[^1];

            for (int index = 0; index < 40; index++)
            {
                _clock.Advance(TimeSpan.FromMilliseconds(ChatBubble.MergeWindowMilliseconds + 10));

                last.Append("这一段是流式追加进去的正文，会把最后那一条撑高。");
            }

            Settle();
        }

        public void To(double offset)
        {
            Viewer.ScrollToVerticalOffset(offset);

            Settle();
        }

        public void Close()
        {
            Scroller.Detach();

            _window.Close();
        }

        private void Settle()
        {
            _window.UpdateLayout();

            Pump();

            _window.UpdateLayout();

            Pump();
        }

        private static void Pump()
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }

        private static DataTemplate Rows()
        {
            FrameworkElementFactory text = new(typeof(TextBlock));

            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(ChatBubble.Body)));
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);

            return new DataTemplate(typeof(ChatBubble)) { VisualTree = text };
        }

        private static ResourceDictionary Styles()
        {
            string assembly = typeof(ChatBubble).Assembly.GetName().Name ?? string.Empty;

            return new ResourceDictionary
            {
                Source = new Uri(
                    $"pack://application:,,,/{assembly};component/Framework/UI/Controls/Styles/ShellControls.xaml")
            };
        }
    }
}
