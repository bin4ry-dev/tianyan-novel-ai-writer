using System.Collections.Generic;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.UI.Chat;
using global::TY.Framework.UI.Menus;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public class ComposerTuneFocusTests
{
    [Fact]
    public void PickingAValueKeepsTheDropDownOpenSoTheNextParameterCanBeChosenRightAway()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out ComboBox box, out TuneHost host, out List<Button> rows);

            try
            {
                Button value = Value(rows);

                int before = host.Quick.Rebuilds;

                value.Focus();

                value.Command!.Execute(value.CommandParameter);

                window.UpdateLayout();
                Drain();

                Assert.True(host.Quick.Rebuilds > before, "菜单没重建，这个测试就没测到会踩的那条路");
                Assert.True(
                    box.IsDropDownOpen,
                    "选完一项整个下拉就收起来了，改第二项得重新点开");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheGroupHeaderAlsoKeepsTheDropDownOpenBecauseExpandingRebuildsTheSameList()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out ComboBox box, out TuneHost host, out List<Button> rows);

            try
            {
                Button header = Header(rows);

                int before = host.Quick.Rebuilds;

                header.Focus();

                header.Command!.Execute(header.CommandParameter);

                window.UpdateLayout();
                Drain();

                Assert.True(host.Quick.Rebuilds > before, "菜单没重建，这个测试就没测到会踩的那条路");
                Assert.True(
                    box.IsDropDownOpen,
                    "折叠一个分组就把整个下拉收起来了");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheMouseDownThatPrecedesEveryRealClickCannotPushFocusOutOfTheComboBox()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out ComboBox box, out TuneHost host, out List<Button> rows);

            try
            {
                Button value = Value(rows);

                box.Focus();

                Drain();

                Assert.True(box.IsKeyboardFocusWithin, "真实操作里点开下拉时焦点一定在 ComboBox 上，这个前提得先立住");

                value.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent,
                    Source = value
                });

                Drain();

                Assert.True(
                    box.IsKeyboardFocusWithin,
                    $"按下时 Button 那句 Focus() 把焦点推到了 {Keyboard.FocusedElement?.GetType().Name ?? "null"}，"
                    + "焦点已经不在 ComboBox 里，下拉马上就会自己关掉");

                Assert.True(box.IsDropDownOpen, "还没松手，下拉就已经关了");

                int before = host.Quick.Rebuilds;

                value.Command!.Execute(value.CommandParameter);

                window.UpdateLayout();
                Drain();

                Assert.True(host.Quick.Rebuilds > before, "菜单没重建，这个测试就没测到会踩的那条路");
                Assert.True(box.IsDropDownOpen, "走完真实的按下加点击，下拉还是收起来了");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void EveryRowInTheParameterPanelRefusesFocusSoARebuildCannotDropFocusOutOfTheComboBox()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Opened(out Window window, out _, out _, out List<Button> rows);

            try
            {
                Assert.NotEmpty(rows);

                foreach (Button row in rows)
                {
                    Assert.False(
                        row.Focusable,
                        $"「{Titled(row)}」这一行还能拿焦点，重建列表时焦点会跟着消失的按钮掉出 ComboBox，下拉随之关闭");
                }
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Button Value(List<Button> rows)
    {
        foreach (Button row in rows)
        {
            if (row.DataContext is MenuEntry { IsHeader: false })
            {
                return row;
            }
        }

        Assert.Fail("参数面板里找不到具体取值那一行");

        return null!;
    }

    private static Button Header(List<Button> rows)
    {
        foreach (Button row in rows)
        {
            if (row.DataContext is MenuEntry { IsHeader: true })
            {
                return row;
            }
        }

        Assert.Fail("参数面板里找不到分组标题那一行");

        return null!;
    }

    private static string Titled(Button row)
    {
        return row.DataContext is MenuEntry entry ? entry.Title : row.GetType().Name;
    }

    private static void Opened(
        out Window window,
        out ComboBox box,
        out TuneHost host,
        out List<Button> rows)
    {
        ComposerBar bar = new();

        host = new TuneHost();
        bar.DataContext = host;

        window = new Window
        {
            Width = 720,
            Height = 420,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Content = bar
        };

        window.Show();
        window.Activate();
        window.UpdateLayout();

        Drain();

        box = Assert.IsType<ComboBox>(bar.FindName("ModelBox"));

        box.ItemsSource = new List<ChatChoice>
        {
            new("甲 · 模型一", "a|one"),
            new("乙 · 模型二", "b|two")
        };

        box.ApplyTemplate();

        host.Quick.IsEditing = true;

        Drain();

        box.IsDropDownOpen = true;

        window.UpdateLayout();
        Drain();

        Assert.True(box.IsDropDownOpen, "下拉没开起来，后面的判断都不成立");

        Border panel = Assert.IsType<Border>(box.Template.FindName("TunePanel", box));

        Assert.Equal(Visibility.Visible, panel.Visibility);

        rows = [];

        Collect(panel, rows);
    }

    private static void Drain()
    {
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            () => { },
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static void Collect(DependencyObject root, List<Button> found)
    {
        if (root is Button { Command: not null } button)
        {
            found.Add(button);
        }

        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            Collect(VisualTreeHelper.GetChild(root, index), found);
        }
    }

    private sealed class TuneHost
    {
        public TuneQuick Quick { get; } = new();
    }

    private sealed class TuneQuick : INotifyPropertyChanged
    {
        private readonly RelayCommand<object?> _pick;

        private IReadOnlyList<MenuEntry>? _built;

        private bool _isEditing;

        public TuneQuick()
        {
            _pick = new RelayCommand<object?>(_ => Restack());
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public int Rebuilds { get; private set; }

        public bool IsEditing
        {
            get => _isEditing;
            set
            {
                _isEditing = value;

                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEditing)));
            }
        }

        public IReadOnlyList<MenuEntry> Menu => _built ??= Build();

        public ICommand ToggleGroupCommand => _pick;

        private IReadOnlyList<MenuEntry> Build()
        {
            Rebuilds++;

            return
            [
                new MenuEntry("上下文档位", string.Empty, null, null)
                {
                    Detail = "1M",
                    Children =
                    [
                        new MenuEntry("200K", string.Empty, _pick, "200K"),
                        new MenuEntry("1M", string.Empty, _pick, "1M")
                    ]
                }
            ];
        }

        private void Restack()
        {
            _built = null;

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Menu)));
        }
    }
}
