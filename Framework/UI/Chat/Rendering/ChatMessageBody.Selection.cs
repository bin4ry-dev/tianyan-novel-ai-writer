using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;

namespace TY.Framework.UI.Chat;

public sealed partial class ChatMessageBody
{
    public static readonly DependencyProperty CopySelectionCommandProperty = DependencyProperty.RegisterAttached(
        nameof(CopySelectionCommand),
        typeof(ICommand),
        typeof(ChatMessageBody),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    private ChatSelectionScope? _selectionScope;

    public ICommand? CopySelectionCommand
    {
        get => GetCopySelectionCommand(this);
        set => SetCopySelectionCommand(this, value);
    }

    public static ICommand? GetCopySelectionCommand(DependencyObject source)
    {
        return (ICommand?)source.GetValue(CopySelectionCommandProperty);
    }

    public static void SetCopySelectionCommand(DependencyObject source, ICommand? value)
    {
        source.SetValue(CopySelectionCommandProperty, value);
    }

    private ChatSelectionScope SelectionScope => _selectionScope ??= new ChatSelectionScope(
        this,
        () => SelectedText,
        () =>
        {
            if (Selection is { IsEmpty: false } selection)
            {
                selection.Select(selection.Start, selection.Start);
            }
        });

    protected override void OnMouseEnter(MouseEventArgs args)
    {
        EnableSelection();
        base.OnMouseEnter(args);
    }

    protected override void OnPreviewMouseDown(MouseButtonEventArgs args)
    {
        EnableSelection();
        SelectionScope.Track(args.OriginalSource as DependencyObject);
        base.OnPreviewMouseDown(args);
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs args)
    {
        EnableSelection();
        SelectionScope.Track(args.NewFocus as DependencyObject);
        base.OnGotKeyboardFocus(args);
    }

    private void EnableSelection()
    {
        if (!IsSelectionEnabled)
        {
            IsSelectionEnabled = true;
        }
    }

    private void CanCopy(object sender, CanExecuteRoutedEventArgs args)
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

    internal string SelectionText(DependencyObject? source)
    {
        return SelectionScope.Read(source);
    }

    private void DismissSelection()
    {
        _selectionScope?.Dismiss();
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs args)
    {
        EnableSelection();
        SelectionScope.OpenMenu(args.OriginalSource as DependencyObject);
        base.OnPreviewMouseRightButtonDown(args);
    }

    private sealed record SelectionBookmark(int Start, string Text);

    private SelectionBookmark? Bookmark()
    {
        if (Document is null || Selection is not { IsEmpty: false } selection)
        {
            return null;
        }

        int start = new TextRange(Document.ContentStart, selection.Start).Text.Length;

        return new SelectionBookmark(start, selection.Text);
    }

    private void Restore(SelectionBookmark? bookmark)
    {
        if (bookmark is null || Document is null || Selection is null)
        {
            return;
        }

        string text = new TextRange(Document.ContentStart, Document.ContentEnd).Text;
        int start = Math.Min(bookmark.Start, text.Length);

        if (start + bookmark.Text.Length > text.Length
            || !text.AsSpan(start, bookmark.Text.Length).SequenceEqual(bookmark.Text))
        {
            int nearest = -1;
            int cursor = 0;

            while (cursor <= text.Length - bookmark.Text.Length)
            {
                int found = text.IndexOf(bookmark.Text, cursor, StringComparison.Ordinal);

                if (found < 0)
                {
                    break;
                }

                if (nearest < 0 || Math.Abs(found - start) < Math.Abs(nearest - start))
                {
                    nearest = found;
                }

                cursor = found + Math.Max(1, bookmark.Text.Length);
            }

            if (nearest >= 0)
            {
                start = nearest;
            }
        }

        Selection.Select(Position(start), Position(Math.Min(start + bookmark.Text.Length, text.Length)));
    }

    private TextPointer Position(int textOffset)
    {
        TextPointer start = Document.ContentStart;
        int left = 0;
        int right = start.GetOffsetToPosition(Document.ContentEnd);

        while (left < right)
        {
            int middle = left + (right - left) / 2;
            TextPointer pointer = start.GetPositionAtOffset(middle)!;
            int length = new TextRange(start, pointer).Text.Length;

            if (length < textOffset)
            {
                left = middle + 1;
            }
            else
            {
                right = middle;
            }
        }

        return start.GetPositionAtOffset(left)!.GetInsertionPosition(LogicalDirection.Forward);
    }
}

internal sealed class ChatSelectionScope(Control owner, Func<string> read, Action clear)
{
    private static readonly DependencyProperty SelectionOwnerProperty = DependencyProperty.RegisterAttached(
        "SelectionOwner",
        typeof(ChatSelectionScope),
        typeof(ChatSelectionScope));

    private Window? _window;

    private TextEditor? _editor;

    public string Read(DependencyObject? source)
    {
        TextEditor? editor = CodeEditor(source);

        return editor is null || ReferenceEquals(editor, owner) ? read() : editor.SelectedText;
    }

    public void Track(DependencyObject? source)
    {
        Window? window = Window.GetWindow(owner);

        if (window is null)
        {
            return;
        }

        if (!ReferenceEquals(_window, window))
        {
            if (window.GetValue(SelectionOwnerProperty) is ChatSelectionScope previous)
            {
                previous.Dismiss();
            }

            Stop();
            _window = window;
            window.SetValue(SelectionOwnerProperty, this);
            window.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnMouseDown), true);
            window.Deactivated += OnDeactivated;
            owner.Unloaded += OnUnloaded;
        }

        TextEditor? editor = CodeEditor(source);

        if (_editor is not null && !ReferenceEquals(_editor, editor))
        {
            _editor.Select(_editor.SelectionStart, 0);
        }

        _editor = editor;
    }

    public void Dismiss()
    {
        Clear();
        Stop();
    }

    public void CanCopy(CanExecuteRoutedEventArgs args)
    {
        string selected = Read(args.OriginalSource as DependencyObject);
        args.CanExecute = selected.Length > 0 && ChatMessageBody.GetCopySelectionCommand(owner)?.CanExecute(selected) == true;
        args.Handled = true;
    }

    public void Copy(ExecutedRoutedEventArgs args)
    {
        string selected = Read(args.OriginalSource as DependencyObject);
        ICommand? command = ChatMessageBody.GetCopySelectionCommand(owner);

        if (selected.Length > 0 && command?.CanExecute(selected) == true)
        {
            command.Execute(selected);
        }

        args.Handled = true;
    }

    public void OpenMenu(DependencyObject? source)
    {
        Control target = (Control?)CodeEditor(source) ?? owner;

        if (target.ContextMenu is not null)
        {
            return;
        }

        target.ContextMenu = new ContextMenu
        {
            Items =
            {
                new MenuItem { Header = ChatText.AccessCopySelection, Command = ApplicationCommands.Copy, CommandTarget = target },
                new MenuItem { Header = ChatText.AccessSelectAll, Command = ApplicationCommands.SelectAll, CommandTarget = target }
            }
        };
    }

    private TextEditor? CodeEditor(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is TextEditor editor)
            {
                return editor;
            }

            if (ReferenceEquals(source, owner))
            {
                break;
            }

            source = ParentOf(source);
        }

        return null;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs args)
    {
        DependencyObject? source = args.OriginalSource as DependencyObject;

        for (DependencyObject? node = source; node is not null; node = ParentOf(node))
        {
            if (node is ContextMenu menu && (ReferenceEquals(menu, owner.ContextMenu) || ReferenceEquals(menu, _editor?.ContextMenu)))
            {
                return;
            }
        }

        bool inside = false;

        for (DependencyObject? node = source; node is not null; node = ParentOf(node))
        {
            if (ReferenceEquals(node, owner))
            {
                inside = true;

                break;
            }
        }

        if (inside && args.ChangedButton == MouseButton.Right)
        {
            return;
        }

        Clear();

        if (!inside)
        {
            Stop();
        }
    }

    private void Clear()
    {
        clear();

        if (_editor is { SelectionLength: > 0 } editor)
        {
            editor.Select(editor.SelectionStart, 0);
        }
    }

    private void Stop()
    {
        if (_window is { } window)
        {
            window.RemoveHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(OnMouseDown));
            window.Deactivated -= OnDeactivated;

            if (ReferenceEquals(window.GetValue(SelectionOwnerProperty), this))
            {
                window.ClearValue(SelectionOwnerProperty);
            }

            _window = null;
        }

        owner.Unloaded -= OnUnloaded;
        _editor = null;
    }

    private void OnDeactivated(object? sender, EventArgs args)
    {
        Dismiss();
    }

    private void OnUnloaded(object sender, RoutedEventArgs args)
    {
        Dismiss();
    }

    private static DependencyObject? ParentOf(DependencyObject source)
    {
        return source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
    }
}
