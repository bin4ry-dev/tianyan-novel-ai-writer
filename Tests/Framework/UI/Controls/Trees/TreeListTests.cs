using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using global::TY.Framework.UI.Trees;
using Xunit;

namespace TY.Tests.Framework.UI.Trees;

public class TreeDropTests
{
    [Fact]
    public void DroppingANodeOntoItselfIsRejected()
    {
        Node node = new("章");

        Assert.Null(TreeDrop.Translate(node, node, TreeDropPosition.After));
    }

    [Fact]
    public void DroppingAParentIntoItsOwnDescendantIsRejected()
    {
        Node chapter = new("章");
        Node volume = new("卷", chapter);

        Assert.Null(TreeDrop.Translate(volume, chapter, TreeDropPosition.Into));
    }

    [Fact]
    public void RowsAreUnwrappedToTheirNodes()
    {
        Node dragged = new("甲");
        Node target = new("乙");

        TreeDropRequest? request = TreeDrop.Translate(new TreeRow(dragged, 0), new TreeRow(target, 0), TreeDropPosition.Before);

        Assert.NotNull(request);
        Assert.Same(dragged, request!.Dragged);
        Assert.Same(target, request.Target);
        Assert.Equal(TreeDropPosition.Before, request.Position);
    }

    [Fact]
    public void ItemsThatAreNotNodesAreRejected()
    {
        Assert.Null(TreeDrop.Translate("字符串", new Node("章"), TreeDropPosition.Into));
        Assert.Null(TreeDrop.Translate(new Node("章"), null, TreeDropPosition.Into));
    }
}

public class TreeDropResolverTests
{
    private const int MoveCount = 50;

    [Fact]
    public void HoveringTheSameRowWalksTheDraggedSubtreeOnlyOnce()
    {
        CountingNode chapter = new("第一章");
        CountingNode volume = new("卷", chapter);
        CountingNode target = new("另一卷");

        TreeDropResolver resolver = new();

        for (int move = 0; move < MoveCount; move++)
        {
            Assert.NotNull(resolver.Resolve(volume, target, TreeDropPosition.Into));
        }

        Assert.Equal(1, volume.ChildrenReads);
        Assert.Equal(1, chapter.ChildrenReads);
    }

    [Fact]
    public void ANewTargetOrPositionIsResolvedAgain()
    {
        CountingNode volume = new("卷", new CountingNode("第一章"));
        CountingNode first = new("甲");
        CountingNode second = new("乙");

        TreeDropResolver resolver = new();

        resolver.Resolve(volume, first, TreeDropPosition.Into);
        resolver.Resolve(volume, second, TreeDropPosition.Into);
        resolver.Resolve(volume, second, TreeDropPosition.Before);

        Assert.Equal(3, volume.ChildrenReads);
    }

    [Fact]
    public void ForgettingAfterADropMakesTheNextHoverAskAgain()
    {
        CountingNode volume = new("卷", new CountingNode("第一章"));
        CountingNode target = new("另一卷");

        TreeDropResolver resolver = new();

        resolver.Resolve(volume, target, TreeDropPosition.Into);
        resolver.Forget();
        resolver.Resolve(volume, target, TreeDropPosition.Into);

        Assert.Equal(2, volume.ChildrenReads);
    }

    [Fact]
    public void TheCachedAnswerIsTheSameOneTranslateWouldGive()
    {
        CountingNode chapter = new("第一章");
        CountingNode volume = new("卷", chapter);

        TreeDropResolver resolver = new();

        Assert.Null(resolver.Resolve(volume, chapter, TreeDropPosition.Into));
        Assert.Null(resolver.Resolve(volume, chapter, TreeDropPosition.Into));
    }
}

public class TreeListTests
{
    private const int RowCount = 1000;

    [Fact]
    public void SelectingANodeThroughThePropertyReachesTheList()
    {
        UIThread.Run(() =>
        {
            Node node = new("章");
            TreeList list = new() { Roots = new ITreeNode[] { node } };

            list.SelectedNode = node;

            Assert.Equal([node], list.SelectedNodes);
        });
    }

    [Fact]
    public void RootsFeedTheFlattenedSource()
    {
        UIThread.Run(() =>
        {
            TreeList list = new() { Roots = new ITreeNode[] { new Node("甲"), new Node("乙") } };

            Assert.Equal(2, list.Source.Rows.Count);
        });
    }

    [Fact]
    public void AThousandRowsRealizeOnlyWhatFitsTheViewport()
    {
        UIThread.Run(() =>
        {
            TreeList list = new()
            {
                Roots = Enumerable.Range(1, RowCount).Select(index => (ITreeNode)new Node($"第{index}章")).ToArray()
            };

            Window window = new()
            {
                Width = 300,
                Height = 400,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = list
            };

            try
            {
                window.Show();
                window.UpdateLayout();

                ListBox rows = Assert.IsType<ListBox>(Find<ListBox>(list));
                VirtualizingStackPanel host = Assert.IsType<VirtualizingStackPanel>(Find<VirtualizingStackPanel>(rows));

                Assert.Equal(RowCount, rows.Items.Count);
                Assert.True(
                    host.Children.Count < RowCount / 2,
                    $"实例化了 {host.Children.Count} / {RowCount} 行，虚拟化没有生效");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task RevealSelectsTheNodeAfterOpeningItsAncestors()
    {
        await UIThread.RunAsync(async () =>
        {
            Node target = new("目标章");
            TreeList list = new() { Roots = new ITreeNode[] { new Node("卷", target) } };

            Assert.True(await list.RevealAsync(target));
            Assert.Same(target, list.SelectedNode);
        });
    }

    [Fact]
    public void ClickingAnywhereOnARowWithChildrenTogglesIt()
    {
        UIThread.Run(() =>
        {
            TreeList list = new() { Roots = new ITreeNode[] { new Node("卷", new Node("第一章")) } };

            Window window = OffscreenWindow(list);

            try
            {
                window.Show();
                window.UpdateLayout();

                ListBox rows = Assert.IsType<ListBox>(Find<ListBox>(list));
                ListBoxItem container = Assert.IsType<ListBoxItem>(rows.ItemContainerGenerator.ContainerFromIndex(0));

                ClickRow(container);

                Assert.Equal(2, list.Source.Rows.Count);
                Assert.True(list.Source.Rows[0].IsExpanded);

                ClickRow(container);

                Assert.Single(list.Source.Rows);
                Assert.False(list.Source.Rows[0].IsExpanded);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ClickingALeafChangesNothingBecauseItHasNoChildren()
    {
        UIThread.Run(() =>
        {
            TreeList list = new() { Roots = new ITreeNode[] { new Node("孤节") } };

            Window window = OffscreenWindow(list);

            try
            {
                window.Show();
                window.UpdateLayout();

                ListBox rows = Assert.IsType<ListBox>(Find<ListBox>(list));
                ListBoxItem container = Assert.IsType<ListBoxItem>(rows.ItemContainerGenerator.ContainerFromIndex(0));

                ClickRow(container);

                Assert.Single(list.Source.Rows);
                Assert.False(list.Source.Rows[0].IsExpanded);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheExpanderArrowTakesItsColourFromThePaletteSoItIsVisibleWithoutHovering()
    {
        UIThread.Run(() =>
        {
            Style style = Assert.IsType<Style>(new TreeList().Resources["TreeExpanderGlyphStyle"]);

            Setter fill = Assert.Single(
                style.Setters.OfType<Setter>(),
                setter => setter.Property == Shape.FillProperty);

            DynamicResourceExtension reference = Assert.IsType<DynamicResourceExtension>(fill.Value);

            Assert.Equal("ShellAccentBrush", reference.ResourceKey);
            Assert.DoesNotContain(
                style.Triggers.OfType<DataTrigger>().SelectMany(trigger => trigger.Setters).OfType<Setter>(),
                setter => setter.Property == Shape.FillProperty);
        });
    }

    private static void ClickRow(UIElement row)
    {
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
    }

    private static Window OffscreenWindow(object content)
    {
        return new Window
        {
            Width = 300,
            Height = 400,
            Left = -20000,
            Top = -20000,
            ShowActivated = false,
            ShowInTaskbar = false,
            WindowStyle = WindowStyle.None,
            Content = content
        };
    }

    private static T? Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T match)
            {
                return match;
            }

            T? nested = Find<T>(child);

            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
