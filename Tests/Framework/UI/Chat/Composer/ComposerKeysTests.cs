using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.UI.Chat;
using Xunit;

namespace TY.Tests.Framework.UI.Chat;

public sealed class RecordingComposerHost : IComposerHost, INotifyPropertyChanged
{
    private readonly RelayAction _send;

    private readonly RelayAction _stop;

    private readonly AsyncRelayCommand _loadReferences;

    private string _draft = string.Empty;

    public RecordingComposerHost()
    {
        _send = new RelayAction(() => Sends++);
        _stop = new RelayAction(() => Stops++);
        _loadReferences = new AsyncRelayCommand(LoadReferencesAsync);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Sends { get; private set; }

    public int Stops { get; private set; }

    public ICommand SendCommand => _send;

    public ICommand StopCommand => _stop;

    public IAsyncRelayCommand LoadReferencesCommand => _loadReferences;

    public string Draft
    {
        get => _draft;
        set
        {
            if (string.Equals(_draft, value, StringComparison.Ordinal))
            {
                return;
            }

            _draft = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Draft)));
        }
    }

    public ObservableCollection<GenerationReference> References { get; } = [];

    public string? Filtered { get; private set; }

    public void FilterReferences(string keyword)
    {
        Filtered = keyword;
    }

    public void BeginTuning(object? row)
    {
    }

    public void EndTuning()
    {
    }

    public void FocusQuickSlot(string slot)
    {
    }

    private Task LoadReferencesAsync(CancellationToken token)
    {
        return Task.CompletedTask;
    }

    private sealed class RelayAction : ICommand
    {
        private readonly Action _run;

        public RelayAction(Action run)
        {
            _run = run;
        }

        public event EventHandler? CanExecuteChanged;

        public bool CanExecute(object? parameter)
        {
            return true;
        }

        public void Execute(object? parameter)
        {
            _run();

            CanExecuteChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}

public class ComposerKeysTests
{
    [Fact]
    public void AnEnterThatTheInputMethodAlreadyAteNeverSendsTheHalfBuiltWord()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                bool handled = stage.Press(Key.ImeProcessed);

                Assert.Equal(0, stage.Host.Sends);
                Assert.False(handled, "组词期间把这一下标成已处理，输入法就收不到回车了");
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void APlainEnterStillSends()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                Assert.True(stage.Press(Key.Enter));
                Assert.Equal(1, stage.Host.Sends);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void ACleanEnterOverridesAGuardThatGotStuckOnAndSends()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.StartComposing();

                Assert.True(stage.Bar.IsComposing);
                Assert.True(stage.Press(Key.Enter));
                Assert.Equal(1, stage.Host.Sends);
                Assert.False(stage.Bar.IsComposing);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void OnceTheWordIsCommittedEnterSendsAgain()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.StartComposing();
                stage.SettleComposing();

                Assert.False(stage.Bar.IsComposing);
                Assert.True(stage.Press(Key.Enter));
                Assert.Equal(1, stage.Host.Sends);
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void LosingFocusMidWordDoesNotLeaveTheGuardStuckOn()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                stage.StartComposing();

                Assert.True(stage.Bar.IsComposing);

                stage.DropFocus();

                Assert.False(stage.Bar.IsComposing);
                Assert.True(stage.Press(Key.Enter));
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void ShiftEnterKeepsMakingNewLinesInsteadOfSending()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                Assert.False(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.Shift, false));
                Assert.True(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.None, false));
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void PlainEnterAndCtrlEnterBothSendWhileShiftEnterDoesNot()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                Assert.True(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.None, false));
                Assert.True(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.Control, false));
                Assert.False(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.Shift, false));
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void NoOtherKeyEverSends()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                foreach (Key key in new[] { Key.A, Key.Space, Key.Tab, Key.Escape, Key.Back })
                {
                    Assert.False(
                        ComposerBar.Sends(stage.Args(key), ModifierKeys.None, false),
                        $"{key} 也触发了发送");
                }
            }
            finally
            {
                stage.Close();
            }
        });
    }

    [Fact]
    public void TheGuardReadsTheOfficialImeFlagsAndNotAHomeGrownStateBit()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            Stage stage = Stage.Open();

            try
            {
                Assert.True(ComposerBar.Composing(stage.Args(Key.ImeProcessed)));
                Assert.False(ComposerBar.Composing(stage.Args(Key.Enter)));
                Assert.False(ComposerBar.Sends(stage.Args(Key.Enter), ModifierKeys.None, true));
            }
            finally
            {
                stage.Close();
            }
        });
    }

    private sealed class Stage
    {
        private Window _window = null!;

        public ComposerBar Bar { get; private set; } = null!;

        public RichTextBox Input { get; private set; } = null!;

        public RecordingComposerHost Host { get; } = new();

        public static Stage Open()
        {
            Stage stage = new();

            stage.Bar = new ComposerBar { DataContext = stage.Host };

            stage._window = new Window
            {
                Width = 520,
                Height = 240,
                Left = -20000,
                Top = -20000,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                Content = stage.Bar
            };

            stage._window.Show();
            stage._window.UpdateLayout();

            stage.Input = Assert.IsType<RichTextBox>(stage.Bar.FindName("InputBox"));

            return stage;
        }

        public KeyEventArgs Args(Key key)
        {
            return new KeyEventArgs(
                Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(_window)!,
                Environment.TickCount,
                key)
            {
                RoutedEvent = Keyboard.PreviewKeyDownEvent
            };
        }

        public bool Press(Key key)
        {
            KeyEventArgs pressed = Args(key);

            Input.RaiseEvent(pressed);

            return pressed.Handled;
        }

        public void StartComposing()
        {
            Raise(TextCompositionManager.TextInputStartEvent);
        }

        public void SettleComposing()
        {
            Raise(TextCompositionManager.TextInputEvent);
        }

        public void DropFocus()
        {
            Input.RaiseEvent(new KeyboardFocusChangedEventArgs(
                Keyboard.PrimaryDevice,
                Environment.TickCount,
                Input,
                null)
            {
                RoutedEvent = UIElement.LostKeyboardFocusEvent
            });
        }

        public void Close()
        {
            _window.Close();
        }

        private void Raise(RoutedEvent routed)
        {
            Input.RaiseEvent(new TextCompositionEventArgs(
                Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current, Input, string.Empty))
            {
                RoutedEvent = routed
            });
        }
    }
}
