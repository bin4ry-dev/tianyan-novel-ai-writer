using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class ChatAnimationLifetimeTests(ITestOutputHelper output)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("TodoSpin")]
    [InlineData("ThinkPulse")]
    [InlineData("SkeletonPulse")]
    public async Task HiddenAndDetachedAnimationsStopAndVisibleBusyElementsResume(string name)
    {
        await UIThread.RunAsync(async () =>
        {
            using Shown shown = new(name);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(shown.Animated);
            shown.Host.Visibility = Visibility.Collapsed;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(shown.Animated);
            shown.Host.Visibility = Visibility.Visible;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(shown.Animated);
            shown.Window.Content = null;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(shown.Animated);
            shown.Window.Content = shown.Host;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.True(shown.Animated);
            shown.Host.Visibility = Visibility.Collapsed;
            shown.Complete();
            shown.Host.Visibility = Visibility.Visible;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.False(shown.Animated);

            if (shown.Todo is { } todo)
            {
                Assert.Equal(AgentPlanLineState.Done, todo.State);
            }
            else
            {
                Assert.False(shown.Bubble!.IsBusy);
            }
        });
    }

    [Fact(Explicit = true)]
    public async Task ReportHiddenAnimationClockChanges()
    {
        ProbeReport report = new("D15 实际模板可见与隐藏的动画属性通知");
        await UIThread.RunAsync(async () =>
        {
            foreach (string name in new[] { "TodoSpin", "ThinkPulse", "SkeletonPulse" })
            {
                using Shown shown = new(name);
                DependencyPropertyDescriptor descriptor = DependencyPropertyDescriptor.FromProperty(shown.Property, shown.Target.GetType());
                int changes = 0;
                EventHandler changed = (_, _) => changes++;
                descriptor.AddValueChanged(shown.Target, changed);

                try
                {
                    for (int round = 0; round <= report.Repeat; round++)
                    {
                        report.Warming = round == 0;
                        shown.Host.Visibility = Visibility.Visible;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        changes = 0;
                        await Task.Delay(160, Token);
                        report.Count(name + "可见160毫秒属性通知", changes);
                        Assert.True(changes > 0);
                        shown.Host.Visibility = Visibility.Collapsed;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        changes = 0;
                        await Task.Delay(160, Token);
                        report.Count(name + "隐藏160毫秒属性通知", changes);
                        report.Count(name + "隐藏仍持动画", shown.Animated ? 1 : 0);
                    }

                    shown.Complete();
                    shown.Host.Visibility = Visibility.Visible;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    report.Output(name + "完成状态", shown.Todo?.State.ToString() ?? shown.Bubble!.IsBusy.ToString());
                }
                finally
                {
                    descriptor.RemoveValueChanged(shown.Target, changed);
                }
            }
        });
        report.Write(output);
    }

    private sealed class Shown : IDisposable
    {
        public Shown(string name)
        {
            string key;
            object content;

            if (name == "TodoSpin")
            {
                Todo = new ChatTodo("Probe", "完整步骤", AgentPlanLineState.Running);
                key = "ChatTodoRowTemplate";
                content = Todo;
            }
            else
            {
                bool thinking = name == "ThinkPulse";
                Bubble = new ChatBubble(thinking ? ChatBubbleKind.Reasoning : ChatBubbleKind.Skeleton, new FixedClock(), busy: true);
                key = thinking ? MessageTemplateSelector.ThinkingKey : MessageTemplateSelector.SkeletonKey;
                content = Bubble;
            }

            ResourceDictionary templates = MessageTemplateSelector.Templates();
            Host = new ContentControl { Content = content, ContentTemplate = (DataTemplate)templates[key] };
            Host.Resources.MergedDictionaries.Add(templates);
            Window = ChatMessageLayoutTests.Offscreen(Host);
            Window.Show();
            Window.UpdateLayout();

            if (name == "TodoSpin")
            {
                Path mark = ChatMessageLayoutTests.All<Path>(Host).Single(path => path.Name == "Mark");
                Target = (RotateTransform)mark.RenderTransform;
                Property = RotateTransform.AngleProperty;
            }
            else
            {
                Target = name == "ThinkPulse"
                    ? ChatMessageLayoutTests.All<ToggleButton>(Host).First()
                    : ChatMessageLayoutTests.All<TextBlock>(Host).First();
                Property = UIElement.OpacityProperty;
            }
        }

        public Window Window { get; }

        public ContentControl Host { get; }

        public ChatTodo? Todo { get; }

        public ChatBubble? Bubble { get; }

        public DependencyObject Target { get; }

        public DependencyProperty Property { get; }

        public bool Animated => DependencyPropertyHelper.GetValueSource(Target, Property).IsAnimated;

        public void Complete()
        {
            if (Todo is not null)
            {
                Todo.State = AgentPlanLineState.Done;
            }
            else
            {
                Bubble!.Reasoned();
            }
        }

        public void Dispose()
        {
            Window.Close();
        }
    }
}
