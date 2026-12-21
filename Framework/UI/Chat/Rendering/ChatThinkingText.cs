using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace TY.Framework.UI.Chat;

public sealed class ChatThinkingText : TextEditor
{
    public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(
        nameof(Source),
        typeof(ChatStepBuffer),
        typeof(ChatThinkingText),
        new PropertyMetadata(null, OnSourceChanged));

    public static readonly DependencyProperty RawTextProperty = DependencyProperty.Register(
        nameof(RawText),
        typeof(string),
        typeof(ChatThinkingText),
        new PropertyMetadata(string.Empty, OnRawTextChanged));

    private const int VisualLineLimit = 512;

    private readonly List<int> _softBreaks = [];

    private int _lineLength;

    private ChatStepBuffer? _observed;

    private ChatProseText _normalizer = new();

    private ChatSelectionScope? _selectionScope;

    private int _generation = -1;

    private int _consumed;

    private bool _following = true;

    public ChatThinkingText()
    {
        IsReadOnly = true;
        WordWrap = true;
        ShowLineNumbers = false;
        Background = Brushes.Transparent;
        BorderThickness = new Thickness(0);
        Padding = new Thickness(0);
        MaxHeight = 200;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.EnableHyperlinks = false;
        Options.EnableEmailHyperlinks = false;
        Options.EnableTextDragDrop = false;
        Options.EnableRectangularSelection = false;
        Options.AllowScrollBelowDocument = false;
        Options.EnableImeSupport = false;
        TextArea.Caret.CaretBrush = Brushes.Transparent;
        TextArea.SetResourceReference(TextArea.SelectionBrushProperty, "ShellSelectionBrush");
        TextArea.SetResourceReference(TextArea.SelectionForegroundProperty, "ShellForegroundBrush");
        Document.UndoStack.SizeLimit = 0;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        IsVisibleChanged += OnVisibilityChanged;
        DataContextChanged += (_, _) => _selectionScope?.Dismiss();
        AddHandler(CommandManager.PreviewCanExecuteEvent, new CanExecuteRoutedEventHandler(OnCanCopy));
        AddHandler(CommandManager.PreviewExecutedEvent, new ExecutedRoutedEventHandler(OnCopy));
        AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
    }

    internal static void Warm()
    {
        ChatThinkingText view = new() { Text = ChatText.Thought, Width = 420 };
        view.SetResourceReference(FontFamilyProperty, "AppFontFamily");
        view.SetResourceReference(FontSizeProperty, "AppFontSizeSmall");
        view.ApplyTemplate();
        view.Measure(new Size(420, 200));
        view.TextArea.TextView.EnsureVisualLines();
    }

    public ChatStepBuffer? Source
    {
        get => (ChatStepBuffer?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string RawText
    {
        get => (string)GetValue(RawTextProperty);
        set => SetValue(RawTextProperty, value);
    }

    public int AppliedCharacters => _consumed;

    public string PlainText => ReadText(0, Document.TextLength);

    private ChatSelectionScope SelectionScope => _selectionScope ??= new ChatSelectionScope(
        this,
        () => ReadText(SelectionStart, SelectionLength),
        () => Select(SelectionStart, 0));

    private static void OnSourceChanged(DependencyObject source, DependencyPropertyChangedEventArgs args)
    {
        ((ChatThinkingText)source).Observe();
    }

    private static void OnRawTextChanged(DependencyObject source, DependencyPropertyChangedEventArgs args)
    {
        ChatThinkingText view = (ChatThinkingText)source;

        if (view.Source is null)
        {
            view.Observe();
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs args)
    {
        Observe();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        Detach();
        _selectionScope?.Dismiss();
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true)
        {
            Observe();
        }
        else
        {
            Detach();
        }
    }

    private void Observe()
    {
        if (!IsVisible)
        {
            return;
        }

        ChatStepBuffer next = Source ?? new ChatStepBuffer(RawText ?? string.Empty);

        if (!ReferenceEquals(_observed, next))
        {
            Detach();
            _observed = next;
            next.Changed += OnBufferChanged;
            _generation = -1;
            _following = true;
        }

        Synchronize();
    }

    private void Detach()
    {
        if (_observed is not null)
        {
            _observed.Changed -= OnBufferChanged;
            _observed = null;
        }
    }

    private void OnBufferChanged(object? sender, EventArgs args)
    {
        Synchronize();
    }

    private void Synchronize()
    {
        if (_observed is not { } buffer)
        {
            return;
        }

        bool reset = _generation != buffer.Generation;

        if (reset)
        {
            _generation = buffer.Generation;
            _consumed = 0;
            _normalizer = new ChatProseText();
            _softBreaks.Clear();
            _lineLength = 0;
            Document = new TextDocument();
            Document.UndoStack.SizeLimit = 0;
        }

        int count = buffer.Length - _consumed;

        if (count <= 0)
        {
            return;
        }

        int start = SelectionStart;
        int length = SelectionLength;
        string delta = buffer.Read(_consumed, count);
        string normalized = _normalizer.Append(delta);
        _consumed += count;

        if (normalized.Length > 0)
        {
            Document.Insert(Document.TextLength, Segment(normalized));
        }

        if (length > 0)
        {
            Select(start, length);
        }
        else if (_following && !reset)
        {
            ScrollToEnd();
        }
    }

    private string Segment(string text)
    {
        StringBuilder? segmented = null;
        int copied = 0;
        int offset = Document.TextLength;

        for (int index = 0; index < text.Length; index++)
        {
            char letter = text[index];

            if (letter == '\n')
            {
                _lineLength = 0;

                continue;
            }

            if (_lineLength >= VisualLineLimit
                && !char.IsLowSurrogate(letter)
                && (index == 0 || text[index - 1] != '\u200d')
                && CharUnicodeInfo.GetUnicodeCategory(letter) is not (UnicodeCategory.NonSpacingMark
                    or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format))
            {
                segmented ??= new StringBuilder(text.Length + text.Length / VisualLineLimit);
                segmented.Append(text.AsSpan(copied, index - copied));
                _softBreaks.Add(offset + segmented.Length);
                segmented.Append('\n');
                copied = index;
                _lineLength = 0;
            }

            _lineLength++;
        }

        if (segmented is null)
        {
            return text;
        }

        segmented.Append(text.AsSpan(copied));

        return segmented.ToString();
    }

    private string ReadText(int offset, int count)
    {
        int first = _softBreaks.BinarySearch(offset);
        first = first < 0 ? ~first : first;
        int end = offset + count;

        if (first >= _softBreaks.Count || _softBreaks[first] >= end)
        {
            return Document.GetText(offset, count);
        }

        StringBuilder result = new(count);
        int cursor = offset;

        for (int index = first; index < _softBreaks.Count && _softBreaks[index] < end; index++)
        {
            int split = _softBreaks[index];
            result.Append(Document.GetText(cursor, split - cursor));
            cursor = split + 1;
        }

        result.Append(Document.GetText(cursor, end - cursor));

        return result.ToString();
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs args)
    {
        if (args.VerticalChange != 0
            && args.ViewportHeightChange == 0
            && (args.ExtentHeightChange == 0 || args.VerticalChange < 0 || !_following))
        {
            double remaining = ExtentHeight - ViewportHeight - VerticalOffset;

            if (_following && remaining > MessageScroller.LeaveDistance)
            {
                _following = false;
            }
            else if (!_following && remaining <= MessageScroller.ReturnDistance)
            {
                _following = true;
            }
        }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs args)
    {
        bool canScroll = args.Delta > 0
            ? VerticalOffset > 0.5
            : VerticalOffset + ViewportHeight < ExtentHeight - 0.5;

        if (canScroll)
        {
            base.OnPreviewMouseWheel(args);

            return;
        }

        args.Handled = true;

        if (VisualTreeHelper.GetParent(this) is UIElement parent)
        {
            parent.RaiseEvent(new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta)
            {
                RoutedEvent = MouseWheelEvent,
                Source = this
            });
        }
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs args)
    {
        _following = false;
        SelectionScope.Track(args.OriginalSource as DependencyObject);
        base.OnPreviewMouseDown(args);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs args)
    {
        SelectionScope.Track(args.NewFocus as DependencyObject);
        base.OnGotKeyboardFocus(args);
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs args)
    {
        SelectionScope.OpenMenu(args.OriginalSource as DependencyObject);
        base.OnPreviewMouseRightButtonDown(args);
    }

    private void OnCanCopy(object sender, CanExecuteRoutedEventArgs args)
    {
        if (args.Command == ApplicationCommands.Copy)
        {
            SelectionScope.CanCopy(args);
        }
    }

    private void OnCopy(object sender, ExecutedRoutedEventArgs args)
    {
        if (args.Command == ApplicationCommands.Copy)
        {
            SelectionScope.Copy(args);
        }
    }
}
