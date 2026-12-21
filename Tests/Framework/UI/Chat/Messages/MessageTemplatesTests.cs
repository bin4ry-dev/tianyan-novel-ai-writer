using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using global::TY.Tests.Framework.Common;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class MessageTemplatesTests
{
    [Fact]
    public void EveryBubbleKindFindsATemplateInTheOneDictionary()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary templates = MessageTemplateSelector.Templates();

            foreach (ChatBubbleKind kind in Enum.GetValues<ChatBubbleKind>())
            {
                Assert.IsType<DataTemplate>(templates[MessageTemplateSelector.KeyFor(kind)]);
            }
        });
    }

    [Fact]
    public void EveryTemplateActuallyInflatesSoAMistypedResourceKeyCannotHide()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary templates = MessageTemplateSelector.Templates();

            foreach (ChatBubbleKind kind in Enum.GetValues<ChatBubbleKind>())
            {
                DataTemplate template = (DataTemplate)templates[MessageTemplateSelector.KeyFor(kind)];

                Assert.NotNull(template.LoadContent());
            }
        });
    }

    [Fact]
    public void TheTwoNewKindsGetTheirOwnTemplatesAndTheFoldedOnesStayShared()
    {
        Assert.Equal(
            MessageTemplateSelector.ApprovalKey,
            MessageTemplateSelector.KeyFor(ChatBubbleKind.Approval));

        Assert.Equal(
            MessageTemplateSelector.ProgressKey,
            MessageTemplateSelector.KeyFor(ChatBubbleKind.Progress));

        Assert.Equal(
            MessageTemplateSelector.IssueKey,
            MessageTemplateSelector.KeyFor(ChatBubbleKind.Issue));

        Assert.Equal(
            MessageTemplateSelector.FoldedKey,
            MessageTemplateSelector.KeyFor(ChatBubbleKind.Tool));
    }

    [Fact]
    public async Task AnAnsweredApprovalStopsTakingAnswers()
    {
        int answers = 0;

        ChatBubble bubble = new(
            ChatBubbleKind.Approval,
            new FixedClock(),
            "要不要",
            "query",
            "call-write",
            (_, _, _, _) =>
            {
                answers++;

                return Task.CompletedTask;
            });

        Assert.True(bubble.ApproveCommand.CanExecute(null));
        Assert.True(bubble.RejectCommand.CanExecute(null));

        await bubble.ApproveCommand.ExecuteAsync(null);
        await bubble.RejectCommand.ExecuteAsync(null);

        Assert.Equal(1, answers);
        Assert.True(bubble.IsAnswered);
        Assert.False(bubble.ApproveCommand.CanExecute(null));
        Assert.False(bubble.RejectCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChoosingAScopeFromTheDropdownAnswersWithItAndClosesTheMenu()
    {
        GenerationApprovalScope seen = GenerationApprovalScope.Once;

        ChatBubble bubble = new(
            ChatBubbleKind.Approval,
            new FixedClock(),
            "要不要",
            "query",
            "call-write",
            (_, _, scope, _) =>
            {
                seen = scope;

                return Task.CompletedTask;
            })
        {
            MoreOpen = true
        };

        await bubble.ApproveGlobalCommand.ExecuteAsync(null);

        Assert.Equal(GenerationApprovalScope.Global, seen);
        Assert.False(bubble.MoreOpen);
        Assert.True(bubble.IsAnswered);
    }

    [Fact]
    public async Task PermanentIsOfferedAsAScopeAndFlowsThroughWhenConfirmed()
    {
        GenerationApprovalScope seen = GenerationApprovalScope.Once;

        ChatBubble bubble = new(
            ChatBubbleKind.Approval,
            new FixedClock(),
            "要不要",
            "query",
            "call-write",
            (_, _, scope, _) =>
            {
                seen = scope;

                return Task.CompletedTask;
            },
            confirmScope: _ => true)
        {
            MoreOpen = true
        };

        await bubble.ApprovePermanentCommand.ExecuteAsync(null);

        Assert.Equal(GenerationApprovalScope.Permanent, seen);
        Assert.False(bubble.MoreOpen);
        Assert.True(bubble.IsAnswered);
    }

    [Fact]
    public async Task TurningDownTheScopeExplanationLeavesTheApprovalOpen()
    {
        int answers = 0;

        ChatBubble bubble = new(
            ChatBubbleKind.Approval,
            new FixedClock(),
            "要不要",
            "query",
            "call-write",
            (_, _, _, _) =>
            {
                answers++;

                return Task.CompletedTask;
            },
            confirmScope: _ => false)
        {
            MoreOpen = true
        };

        await bubble.ApproveGlobalCommand.ExecuteAsync(null);

        Assert.Equal(0, answers);
        Assert.False(bubble.IsAnswered);
        Assert.False(bubble.MoreOpen);
        Assert.True(bubble.ApproveGlobalCommand.CanExecute(null));
    }

    [Fact]
    public void AnApprovalWithNobodyListeningNeverOffersTheButtons()
    {
        ChatBubble bubble = new(ChatBubbleKind.Approval, new FixedClock());

        Assert.False(bubble.ApproveCommand.CanExecute(null));
        Assert.False(bubble.RejectCommand.CanExecute(null));
        Assert.Equal(string.Empty, bubble.CallId);
    }

    [Fact]
    public void NeitherTheApprovalNorTheProgressCardFolds()
    {
        Assert.False(new ChatBubble(ChatBubbleKind.Approval, new FixedClock()).Folds);
        Assert.False(new ChatBubble(ChatBubbleKind.Progress, new FixedClock()).Folds);
        Assert.True(new ChatBubble(ChatBubbleKind.Domain, new FixedClock()).Folds);
    }

    [Fact]
    public void EntryGroupsShowFiveEntriesAndSwitchWithoutDroppingTheFullResult()
    {
        ChatBubble five = new(ChatBubbleKind.Domain, new FixedClock());

        five.SetEntryGroupSize(5);
        five.AddEntries(
            Enumerable.Range(1, 5)
                .Select(index => new ChatEntry("Character", $"Character-{index:D4}", $"角色 {index}", "File")));

        Assert.Equal(5, five.VisibleEntries.Count);
        Assert.False(five.HasEntryGroups);

        ChatBubble bubble = new(ChatBubbleKind.Domain, new FixedClock());

        bubble.SetEntryGroupSize(5);
        bubble.AddEntries(
            Enumerable.Range(1, 11)
                .Select(index => new ChatEntry("Character", $"Character-{index:D4}", $"角色 {index}", "File")));

        Assert.Equal(11, bubble.Entries.Count);
        Assert.Equal(5, bubble.VisibleEntries.Count);
        Assert.Equal("角色 1", bubble.VisibleEntries[0].Title);
        Assert.Equal("角色 5", bubble.VisibleEntries[^1].Title);
        Assert.Equal(3, bubble.EntryGroupCount);
        Assert.Equal(ChatText.SummaryEntryGroup(1, 3), bubble.EntryGroupStatus);
        Assert.False(bubble.CanPreviousGroup);
        Assert.True(bubble.CanNextGroup);

        bubble.NextGroupCommand.Execute(null);

        Assert.Equal(5, bubble.VisibleEntries.Count);
        Assert.Equal("角色 6", bubble.VisibleEntries[0].Title);
        Assert.Equal("角色 10", bubble.VisibleEntries[^1].Title);
        Assert.Equal(ChatText.SummaryEntryGroup(2, 3), bubble.EntryGroupStatus);

        bubble.NextGroupCommand.Execute(null);

        Assert.Single(bubble.VisibleEntries);
        Assert.Equal("角色 11", bubble.VisibleEntries[0].Title);
        Assert.False(bubble.CanNextGroup);

        bubble.PreviousGroupCommand.Execute(null);

        Assert.Equal("角色 6", bubble.VisibleEntries[0].Title);
        Assert.True(bubble.CanNextGroup);
    }

    [Fact]
    public void ACardWithABatchActionPutsTheButtonInTheHeaderAndPaintsItTheMainColour()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Domain, new FixedClock(), "正文 · 新增 2 条")
            {
                BatchLabel = "全部润色",
                Batched = (_, _) => Task.CompletedTask
            };

            bubble.SetEntryGroupSize(5);
            bubble.AddEntries(
                Enumerable.Range(1, 2)
                    .Select(index => new ChatEntry(
                        "Manuscript",
                        $"Chapter-{index:D4}",
                        $"第 {index} 章",
                        "File",
                        actionLabel: "进行润色",
                        act: (_, _) => Task.CompletedTask)));

            bubble.IsExpanded = true;

            (Window window, FrameworkElement root) = Inflated(bubble);

            try
            {
                Button batch = Assert.IsType<Button>(root.FindName("Batch"));

                Assert.Same(bubble.BatchCommand, batch.Command);
                Assert.Equal("全部润色", batch.Content);
                Assert.Equal(Visibility.Visible, batch.Visibility);
                Assert.Equal(Painted(batch, "ShellAccentBrush"), batch.Foreground);
                Assert.Equal(FontWeights.SemiBold, batch.FontWeight);

                Button act = Assert.IsType<Button>(
                    Buttons(root).First(candidate => Equals(candidate.Content, "进行润色")));

                Assert.Equal(Painted(act, "ShellAccentBrush"), act.Foreground);
                Assert.NotEqual(Painted(act, "ShellMutedBrush"), act.Foreground);
                Assert.Equal(FontWeights.Normal, act.FontWeight);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(1)]
    [InlineData(6)]
    public void TheHeaderBatchButtonLinesUpWithTheRowButtonsWhetherOrNotTheGroupPagerShows(int count)
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Domain, new FixedClock(), "正文 · 新增")
            {
                BatchLabel = "全部润色",
                Batched = (_, _) => Task.CompletedTask
            };

            bubble.SetEntryGroupSize(5);
            bubble.AddEntries(
                Enumerable.Range(1, count)
                    .Select(index => new ChatEntry(
                        "Manuscript",
                        $"Chapter-{index:D4}",
                        $"第 {index} 章",
                        "File",
                        actionLabel: "进行润色",
                        act: (_, _) => Task.CompletedTask)));

            bubble.IsExpanded = true;

            (Window window, FrameworkElement root) = Inflated(bubble);

            try
            {
                Button batch = Assert.IsType<Button>(root.FindName("Batch"));
                Button act = Buttons(root).First(candidate => Equals(candidate.Content, "进行润色"));

                Assert.Equal(count > 5, bubble.HasEntryGroups);
                Assert.Equal(Right(act, root), Right(batch, root), 1);
                Assert.Equal(act.ActualWidth, batch.ActualWidth, 1);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ACardWithoutABatchActionKeepsTheHeaderButtonOut()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Domain, new FixedClock(), "角色 · 新增 1 条");

            bubble.SetEntryGroupSize(5);
            bubble.AddEntries([new ChatEntry("Character", "Character-0001", "林昭", "File")]);

            (Window window, FrameworkElement root) = Inflated(bubble);

            try
            {
                Button batch = Assert.IsType<Button>(root.FindName("Batch"));

                Assert.False(bubble.HasBatch);
                Assert.Equal(Visibility.Collapsed, batch.Visibility);
                Assert.False(batch.Command.CanExecute(null));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void AnIssueWithDetailsKeepsItsChevronVisibleWhenThePointerIsAway()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Issue, new FixedClock(), "生成未通过");
            bubble.AddNotice(new ChatNotice("原因", "生成内容没有通过检查。", ChatBubbleTone.Danger));

            (Window window, FrameworkElement root) = Inflated(bubble);

            try
            {
                TextBlock chevron = Assert.Single(
                    Descendants<TextBlock>(root),
                    text => text.Text == ">");

                Assert.Equal(1, chevron.Opacity);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void AnIssueWithoutDetailsDoesNotShowAnExpandChevron()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ChatBubble bubble = new(ChatBubbleKind.Issue, new FixedClock(), "生成未通过");

            (Window window, FrameworkElement root) = Inflated(bubble);

            try
            {
                TextBlock chevron = Assert.Single(
                    Descendants<TextBlock>(root),
                    text => text.Text == ">");

                Assert.Equal(Visibility.Collapsed, chevron.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static (Window Window, FrameworkElement Root) Inflated(ChatBubble bubble)
    {
        ResourceDictionary templates = MessageTemplateSelector.Templates();
        DataTemplate template = (DataTemplate)templates[MessageTemplateSelector.KeyFor(bubble.Kind)];

        FrameworkElement root = Assert.IsAssignableFrom<FrameworkElement>(template.LoadContent());

        root.DataContext = bubble;
        root.Resources.MergedDictionaries.Add(templates);
        root.Resources["ShellForegroundBrush"] = Brushes.Black;
        root.Resources["ShellMutedBrush"] = Brushes.Gray;
        root.Resources["ShellAccentBrush"] = Brushes.RoyalBlue;

        Window window = new()
        {
            Width = 480,
            Height = 320,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = root
        };

        window.Show();
        window.UpdateLayout();

        return (window, root);
    }

    private static double Right(FrameworkElement element, FrameworkElement root)
    {
        return element.TranslatePoint(new Point(element.ActualWidth, 0), root).X;
    }

    private static Brush Painted(FrameworkElement element, string key)
    {
        return Assert.IsAssignableFrom<Brush>(element.TryFindResource(key));
    }

    private static System.Collections.Generic.IEnumerable<Button> Buttons(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is Button button)
            {
                yield return button;
            }

            foreach (Button nested in Buttons(child))
            {
                yield return nested;
            }
        }
    }

    [Fact]
    public void AThousandMessagesRealizeOnlyWhatFitsTheViewport()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ListBox messages = new()
            {
                Style = Styles()["MessageListStyle"] as Style,
                ItemTemplateSelector = new MessageTemplateSelector(),
                ItemsSource = Enumerable
                    .Range(1, MessageCount)
                    .Select(index => new ChatBubble(
                        ChatBubbleKind.Assistant,
                        new FixedClock(),
                        body: $"第 {index} 条"))
                    .ToArray()
            };

            messages.Resources.MergedDictionaries.Add(MessageTemplateSelector.Templates());

            Window window = new()
            {
                Width = 380,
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

                VirtualizingStackPanel host = Assert.IsType<VirtualizingStackPanel>(
                    Find<VirtualizingStackPanel>(messages));

                Assert.Equal(MessageCount, messages.Items.Count);
                Assert.True(host.Children.Count > 0, "一条都没有实例化，这条断言就是空的");
                Assert.True(
                    host.Children.Count < MessageCount / 10,
                    $"实例化了 {host.Children.Count} / {MessageCount} 条，虚拟化没有生效");
            }
            finally
            {
                window.Close();
            }
        });
    }

    private const int MessageCount = 1000;

    private static ResourceDictionary Styles()
    {
        string assembly = typeof(ChatBubble).Assembly.GetName().Name ?? string.Empty;

        return new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/{assembly};component/Framework/UI/Controls/Styles/ShellControls.xaml")
        };
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            yield return match;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            foreach (T descendant in Descendants<T>(VisualTreeHelper.GetChild(root, index)))
            {
                yield return descendant;
            }
        }
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
        {
            return match;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            if (Find<T>(VisualTreeHelper.GetChild(root, index)) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
