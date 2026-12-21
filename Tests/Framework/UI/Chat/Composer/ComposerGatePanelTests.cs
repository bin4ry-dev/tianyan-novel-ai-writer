using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class GatePanelDouble : INotifyPropertyChanged
{
    private bool _isOpen;

    private bool _proseChecked = true;

    private bool _polishChecked = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (_isOpen == value)
            {
                return;
            }

            _isOpen = value;
            Raise(nameof(IsOpen));
        }
    }

    public bool ProseChecked
    {
        get => _proseChecked;
        set
        {
            if (_proseChecked == value)
            {
                return;
            }

            _proseChecked = value;
            Raise(nameof(ProseChecked));
            Raise(nameof(CanEditPolish));
        }
    }

    public bool PolishChecked
    {
        get => _polishChecked;
        set
        {
            if (_polishChecked == value)
            {
                return;
            }

            _polishChecked = value;
            Raise(nameof(PolishChecked));
            Raise(nameof(CanEditPolish));
        }
    }

    public bool CanEditPolish => ProseChecked && PolishChecked;

    public string ProseFloor { get; set; } = "62";

    public string ProseCeiling { get; set; } = "138";

    public string PolishFloor { get; set; } = "93";

    public string PolishCeiling { get; set; } = "107";

    public string Validation { get; set; } = string.Empty;

    public string ProseRange { get; set; } = "3000 → 1860~4140";

    public string PolishRange { get; set; } = "原文 93%~107%";

    private void Raise(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public sealed class GateHostDouble : INotifyPropertyChanged
{
    private bool _canCompose = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public GatePanelDouble Gates { get; } = new();

    public GateAttachCommand AttachCommand { get; } = new();

    public bool CanCompose
    {
        get => _canCompose;
        set
        {
            if (_canCompose == value)
            {
                return;
            }

            _canCompose = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanCompose)));
        }
    }
}

public sealed class GateAttachCommand : ICommand
{
    public int Runs { get; private set; }

    public event EventHandler? CanExecuteChanged
    {
        add
        {
        }
        remove
        {
        }
    }

    public bool CanExecute(object? parameter)
    {
        return true;
    }

    public void Execute(object? parameter)
    {
        Runs++;
    }
}

public class ComposerGatePanelTests
{
    [Fact]
    public void TheGenerationParametersToggleTakesThePaperclipsPlaceAndUploadLivesOnlyInItsPanel()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ComposerBar bar = new();

            ToggleButton gates = Assert.IsType<ToggleButton>(bar.FindName("GatesToggle"));
            ToggleButton quick = Assert.IsType<ToggleButton>(bar.FindName("QuickToggle"));

            Assert.Equal(ChatText.Gates, gates.ToolTip);
            Assert.Equal(ChatText.Gates, AutomationProperties.GetName(gates));
            Assert.Equal(3, Grid.GetColumn(gates));
            Assert.Equal(4, Grid.GetColumn(quick));

            Button upload = Upload(bar);

            Assert.Contains(upload, Descendants<Button>(Content(GatePopup(bar))));
        });
    }

    [Fact]
    public void TheToggleCarriesAnIconRatherThanItsWordsAndDoesNotReuseTheQuickPanelsPicture()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            ResourceDictionary icons = new()
            {
                Source = new Uri("pack://application:,,,/天衍;component/Framework/UI/Controls/Icons/Icons.xaml")
            };

            ComposerBar bar = new();
            Window window = Shown(bar, icons);

            try
            {
                ToggleButton gates = Assert.IsType<ToggleButton>(bar.FindName("GatesToggle"));
                ToggleButton quick = Assert.IsType<ToggleButton>(bar.FindName("QuickToggle"));

                Geometry drawn = Assert.IsAssignableFrom<Geometry>(gates.Content);
                Geometry tuned = Assert.IsAssignableFrom<Geometry>(quick.Content);

                Assert.NotSame(tuned, drawn);
                Assert.NotEqual(ChatText.Gates, gates.Content);

                Assert.Equal(quick.Width, gates.Width);
                Assert.Equal(quick.Height, gates.Height);

                Assert.Single(Drawn<Path>(gates), drawing => drawing.Data == drawn);
                Assert.Empty(Drawn<TextBlock>(gates));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheUploadTitleReadsLikeTheOtherSectionHeadsAndTheButtonBesideItHasAnOutline()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GateHostDouble host = new();
            ComposerBar bar = new() { DataContext = host };
            Window window = Shown(bar);

            try
            {
                host.Gates.IsOpen = true;
                Drain();

                Border content = Content(GatePopup(bar));
                TextBlock[] texts = [.. Descendants<TextBlock>(content)];

                TextBlock title = Assert.Single(texts, text => text.Text == ChatText.Attach);
                TextBlock prose = Assert.Single(
                    texts,
                    text => text.Inlines.OfType<Run>().Any(run => run.Text == ChatText.GateProse));

                Assert.Equal(prose.FontWeight, title.FontWeight);
                Assert.Equal(prose.FontSize, title.FontSize);
                Assert.Equal(prose.Foreground, title.Foreground);

                Button upload = Upload(bar);

                Assert.Equal(ChatText.AttachPick, upload.Content);
                Assert.Equal(ChatText.Attach, AutomationProperties.GetName(upload));
                Assert.Equal(new Thickness(1), upload.BorderThickness);
                Assert.NotNull(upload.BorderBrush);
                Assert.NotEqual(Brushes.Transparent, upload.BorderBrush);

                Point titleAt = title.TranslatePoint(new Point(0, 0), content);
                Point uploadAt = upload.TranslatePoint(new Point(0, 0), content);

                Assert.True(
                    uploadAt.Y >= titleAt.Y + title.ActualHeight,
                    $"标题与按钮没分开：标题底边 {titleAt.Y + title.ActualHeight}，按钮顶边 {uploadAt.Y}");

                TextBlock label = Assert.Single(Drawn<TextBlock>(upload));

                Assert.Equal(ChatText.AttachPick, label.Text);
                Assert.True(
                    upload.ActualWidth >= label.DesiredSize.Width,
                    $"按钮装不下这行字：面板 {content.ActualWidth}，按钮 {upload.ActualWidth}，"
                        + $"文字连内边距要 {label.DesiredSize.Width}");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheToggleAndThePanelOpenAndCloseTogetherThroughTheHost()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GateHostDouble host = new();
            ComposerBar bar = new() { DataContext = host };
            Window window = Shown(bar);

            try
            {
                ToggleButton toggle = Assert.IsType<ToggleButton>(bar.FindName("GatesToggle"));
                Popup panel = GatePopup(bar);

                host.Gates.IsOpen = true;
                Drain();

                Assert.True(toggle.IsChecked);
                Assert.True(panel.IsOpen);

                panel.SetCurrentValue(Popup.IsOpenProperty, false);
                Drain();

                Assert.False(host.Gates.IsOpen, "面板自己关掉之后没写回 IsOpen，关闭时的保存就不会触发");
                Assert.False(toggle.IsChecked);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TheUploadRowSaysWhatItShowsRunsTheAttachCommandAndGreysOutWhenComposingIsOff()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GateHostDouble host = new();
            ComposerBar bar = new() { DataContext = host };
            Window window = Shown(bar);

            try
            {
                host.Gates.IsOpen = true;
                Drain();

                Button upload = Upload(bar);

                Assert.Equal(ChatText.AttachPick, upload.Content);
                Assert.Equal(ChatText.Attach, AutomationProperties.GetName(upload));
                Assert.True(upload.IsEnabled);

                Assert.NotNull(upload.Command);
                upload.Command.Execute(null);

                Assert.Equal(1, host.AttachCommand.Runs);

                host.CanCompose = false;
                Drain();

                Assert.False(upload.IsEnabled, "不能输入的时候上传附件还能点");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void ClosingTheProseSwitchGreysOutThePolishSwitchAndAllFourNumberBoxes()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GateHostDouble host = new();
            ComposerBar bar = new() { DataContext = host };
            Window window = Shown(bar);

            try
            {
                host.Gates.IsOpen = true;
                Drain();

                Border content = Content(GatePopup(bar));
                TextBox[] boxes = [.. Descendants<TextBox>(content)];
                ToggleButton[] switches = [.. Descendants<ToggleButton>(content)];

                Assert.Equal(4, boxes.Length);
                Assert.Equal(2, switches.Length);
                Assert.All(boxes, box => Assert.True(box.IsEnabled));
                Assert.True(switches[1].IsEnabled);

                host.Gates.PolishChecked = false;
                Drain();

                Assert.True(boxes[0].IsEnabled);
                Assert.True(boxes[1].IsEnabled);
                Assert.False(boxes[2].IsEnabled, "润色关掉之后上限格还能改");
                Assert.False(boxes[3].IsEnabled, "润色关掉之后下限格还能改");

                host.Gates.PolishChecked = true;
                host.Gates.ProseChecked = false;
                Drain();

                Assert.All(boxes, box => Assert.False(box.IsEnabled, "正文关掉之后数字格还能改"));
                Assert.True(switches[0].IsEnabled);
                Assert.False(switches[1].IsEnabled, "正文关掉之后润色开关还能点");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void BothSectionsPutTheCeilingBeforeTheFloorAndBindThemThatWayRound()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            GateHostDouble host = new();
            ComposerBar bar = new() { DataContext = host };
            Window window = Shown(bar);

            try
            {
                host.Gates.IsOpen = true;
                Drain();

                Border content = Content(GatePopup(bar));
                TextBox[] boxes = [.. Descendants<TextBox>(content)];

                Assert.Equal(
                    ["Gates.ProseCeiling", "Gates.ProseFloor", "Gates.PolishCeiling", "Gates.PolishFloor"],
                    boxes.Select(box => BindingOperations.GetBinding(box, TextBox.TextProperty)?.Path?.Path));

                Assert.Equal(
                    [ChatText.GateCeiling, ChatText.GateFloor, ChatText.GateCeiling, ChatText.GateFloor],
                    boxes.Select(AutomationProperties.GetName));

                string[] labels =
                [
                    .. Descendants<TextBlock>(content)
                        .Select(text => text.Text)
                        .Where(text => text == ChatText.GateCeiling || text == ChatText.GateFloor)
                ];

                Assert.Equal(
                    [ChatText.GateCeiling, ChatText.GateFloor, ChatText.GateCeiling, ChatText.GateFloor],
                    labels);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static Popup GatePopup(ComposerBar bar)
    {
        Popup[] matched =
        [
            .. Descendants<Popup>(bar).Where(popup =>
                BindingOperations.GetBinding(popup, Popup.IsOpenProperty)?.Path?.Path == "Gates.IsOpen")
        ];

        return Assert.Single(matched);
    }

    private static Border Content(Popup popup)
    {
        return Assert.IsType<Border>(popup.Child);
    }

    private static Button Upload(ComposerBar bar)
    {
        Button[] matched =
        [
            .. Descendants<Button>(bar).Where(button =>
                BindingOperations.GetBinding(button, ButtonBase.CommandProperty)?.Path?.Path == "AttachCommand")
        ];

        return Assert.Single(matched);
    }

    private static Window Shown(ComposerBar bar, params ResourceDictionary[] resources)
    {
        Window window = new()
        {
            Width = 720,
            Height = 420,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Content = bar
        };

        foreach (ResourceDictionary dictionary in resources)
        {
            window.Resources.MergedDictionaries.Add(dictionary);
        }

        window.Show();
        window.Activate();
        window.UpdateLayout();

        Drain();

        return window;
    }

    private static void Drain()
    {
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
            () => { },
            System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static System.Collections.Generic.IEnumerable<T> Drawn<T>(DependencyObject root)
        where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);

        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);

            if (child is T hit)
            {
                yield return hit;
            }

            foreach (T nested in Drawn<T>(child))
            {
                yield return nested;
            }
        }
    }

    private static System.Collections.Generic.IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject node)
            {
                continue;
            }

            if (node is T hit)
            {
                yield return hit;
            }

            foreach (T nested in Descendants<T>(node))
            {
                yield return nested;
            }
        }
    }
}
