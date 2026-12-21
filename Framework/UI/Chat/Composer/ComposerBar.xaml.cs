using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Trees;

namespace TY.Framework.UI.Chat;

public sealed record ChatChoice(string Title, string Key);

public partial class ComposerBar : UserControl
{
    private bool _composing;

    private bool _syncing;

    private IComposerHost? _host;

    private INotifyPropertyChanged? _observed;

    private ObservableCollection<GenerationReference>? _references;

    private TextPointer? _anchor;

    public ComposerBar()
    {
        InitializeComponent();

        TextCompositionManager.AddTextInputStartHandler(InputBox, OnCompositionStarted);
        TextCompositionManager.AddTextInputHandler(InputBox, OnCompositionSettled);

        InputBox.LostKeyboardFocus += OnInputLostFocus;

        DataContextChanged += OnDataContextChanged;

        UpdatePlaceholder();
    }

    public bool IsComposing => _composing;

    public static bool Composing(KeyEventArgs args)
    {
        return args.Key == Key.ImeProcessed || args.ImeProcessedKey != Key.None;
    }

    public static bool Sends(KeyEventArgs args, ModifierKeys modifiers, bool composing)
    {
        if (composing)
        {
            return false;
        }

        if (Composing(args))
        {
            return false;
        }

        if (args.Key != Key.Enter)
        {
            return false;
        }

        return (modifiers & ModifierKeys.Shift) != ModifierKeys.Shift;
    }

    public void FocusInput()
    {
        InputBox.Focus();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (_observed is not null)
        {
            _observed.PropertyChanged -= OnHostPropertyChanged;
        }

        if (_references is not null)
        {
            _references.CollectionChanged -= OnReferencesChanged;
        }

        _host = DataContext as IComposerHost;
        _observed = DataContext as INotifyPropertyChanged;
        _references = _host?.References;

        if (_observed is not null)
        {
            _observed.PropertyChanged += OnHostPropertyChanged;
        }

        if (_references is not null)
        {
            _references.CollectionChanged += OnReferencesChanged;
        }

        RebuildDocument(_host?.Draft ?? string.Empty);
    }

    private void OnHostPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (_syncing || _host is null)
        {
            return;
        }

        if (args.PropertyName == nameof(IComposerHost.Draft)
            && !string.Equals(_host.Draft, ComposerPills.Flatten(InputBox.Document), System.StringComparison.Ordinal))
        {
            RebuildDocument(_host.Draft);
        }
    }

    private void OnReferencesChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        if (_syncing)
        {
            return;
        }

        switch (args.Action)
        {
            case NotifyCollectionChangedAction.Add when args.NewItems is not null && _anchor is not null:
                foreach (GenerationReference reference in args.NewItems.OfType<GenerationReference>())
                {
                    InsertPill(reference);
                }

                break;

            case NotifyCollectionChangedAction.Remove when args.OldItems is not null:
                foreach (GenerationReference reference in args.OldItems.OfType<GenerationReference>())
                {
                    RemovePill(reference);
                }

                break;

            case NotifyCollectionChangedAction.Reset:
                RebuildDocument(_host?.Draft ?? string.Empty);

                break;
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs args)
    {
        if (_syncing)
        {
            return;
        }

        string flat = ComposerPills.Flatten(InputBox.Document);

        PushDraft(flat);
        Reconcile();
        UpdatePlaceholder(flat);
        DetectMention();
    }

    private void PushDraft(string flat)
    {
        if (_host is null)
        {
            return;
        }

        _syncing = true;

        try
        {
            _host.Draft = flat;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void Reconcile()
    {
        if (_references is null)
        {
            return;
        }

        var present = ComposerPills.References(InputBox.Document).ToHashSet();

        GenerationReference[] gone =
        [
            .. _references.Where(reference => !present.Contains(reference))
        ];

        if (gone.Length == 0)
        {
            return;
        }

        _syncing = true;

        try
        {
            foreach (GenerationReference reference in gone)
            {
                _references.Remove(reference);
            }
        }
        finally
        {
            _syncing = false;
        }
    }

    private void DetectMention()
    {
        TextPointer caret = InputBox.CaretPosition;
        string before = caret.GetTextInRun(LogicalDirection.Backward);

        if (ComposerPills.MentionKeyword(before) is { } keyword)
        {
            _anchor = caret.GetPositionAtOffset(-(keyword.Length + 1), LogicalDirection.Backward);

            _host?.FilterReferences(keyword);

            OpenReferences();

            return;
        }

        if (ReferencePopup.IsOpen)
        {
            ReferencePopup.IsOpen = false;
        }
    }

    private async void OpenReferences()
    {
        if (ReferencePopup.IsOpen)
        {
            return;
        }

        if (_host is null)
        {
            return;
        }

        if (_host.LoadReferencesCommand.CanExecute(null))
        {
            await _host.LoadReferencesCommand.ExecuteAsync(null);
        }

        ReferencePopup.IsOpen = true;
    }

    private void InsertPill(GenerationReference reference)
    {
        _syncing = true;

        try
        {
            TextPointer at = _anchor ?? InputBox.CaretPosition;

            if (_anchor is not null)
            {
                TextRange span = new(_anchor, InputBox.CaretPosition);

                if (!span.IsEmpty)
                {
                    span.Text = string.Empty;
                }

                at = _anchor;
            }

            InlineUIContainer pill = ComposerPills.Pill(reference, at);
            TextPointer after = pill.ElementEnd;
            Run trailing = new(" ", after);

            InputBox.CaretPosition = trailing.ElementEnd;
        }
        finally
        {
            _syncing = false;
        }

        _anchor = null;
        ReferencePopup.IsOpen = false;

        Settle();
        InputBox.Focus();
    }

    private void RemovePill(GenerationReference reference)
    {
        InlineUIContainer? pill = InputBox.Document.Blocks
            .OfType<Paragraph>()
            .SelectMany(paragraph => paragraph.Inlines)
            .OfType<InlineUIContainer>()
            .FirstOrDefault(container => Equals(container.Tag, reference));

        if (pill is null)
        {
            return;
        }

        _syncing = true;

        try
        {
            if (pill.Parent is Paragraph paragraph)
            {
                paragraph.Inlines.Remove(pill);
            }
        }
        finally
        {
            _syncing = false;
        }

        Settle();
    }

    private void Settle()
    {
        string flat = ComposerPills.Flatten(InputBox.Document);

        PushDraft(flat);
        UpdatePlaceholder(flat);
    }

    private void RebuildDocument(string text)
    {
        _syncing = true;

        try
        {
            FlowDocument document = new();
            Paragraph paragraph = new();

            string[] lines = text.Split('\n');

            for (int index = 0; index < lines.Length; index++)
            {
                if (index > 0)
                {
                    paragraph.Inlines.Add(new LineBreak());
                }

                FillLine(paragraph, lines[index]);
            }

            document.Blocks.Add(paragraph);

            InputBox.Document = document;
            InputBox.CaretPosition = InputBox.Document.ContentEnd;
        }
        finally
        {
            _syncing = false;
        }

        _anchor = null;

        UpdatePlaceholder();
    }

    private void FillLine(Paragraph paragraph, string line)
    {
        GenerationReference[] mentions = _references is null
            ? []
            : [.. _references.OrderByDescending(reference => reference.Title.Length)];

        int cursor = 0;

        while (cursor < line.Length)
        {
            int at = line.IndexOf(ComposerPills.Marker, cursor);

            if (at < 0)
            {
                paragraph.Inlines.Add(new Run(line[cursor..]));

                return;
            }

            GenerationReference? hit = mentions.FirstOrDefault(reference =>
                reference.Title.Length > 0
                && string.CompareOrdinal(line, at + 1, reference.Title, 0, reference.Title.Length) == 0);

            if (hit is null)
            {
                paragraph.Inlines.Add(new Run(line[cursor..(at + 1)]));

                cursor = at + 1;

                continue;
            }

            if (at > cursor)
            {
                paragraph.Inlines.Add(new Run(line[cursor..at]));
            }

            paragraph.Inlines.Add(ComposerPills.Pill(hit));

            cursor = at + 1 + hit.Title.Length;
        }
    }

    private void UpdatePlaceholder()
    {
        UpdatePlaceholder(ComposerPills.Flatten(InputBox.Document));
    }

    private void UpdatePlaceholder(string flat)
    {
        InputPlaceholder.Visibility = flat.Length == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnModelEditClicked(object sender, RoutedEventArgs args)
    {
        args.Handled = true;

        if (sender is FrameworkElement source && DataContext is IComposerHost host)
        {
            host.BeginTuning(source.DataContext);
        }
    }

    private void OnTunePanelClicked(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
    }

    private void OnAutoRowClicked(object sender, MouseButtonEventArgs args)
    {
        args.Handled = true;
    }

    private void OnModelDropDownClosed(object? sender, System.EventArgs args)
    {
        if (DataContext is IComposerHost host)
        {
            host.EndTuning();
        }
    }

    private void OnQuickSlotDropDownClosed(object? sender, System.EventArgs args)
    {
        if (sender is FrameworkElement { Tag: string slot } && DataContext is IComposerHost host)
        {
            host.FocusQuickSlot(slot);
        }
    }

    private void OnCompositionStarted(object sender, TextCompositionEventArgs args)
    {
        _composing = true;
    }

    private void OnCompositionSettled(object sender, TextCompositionEventArgs args)
    {
        _composing = false;
    }

    private void OnInputLostFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        _composing = false;
    }

    private void OnReferencePopupClosed(object? sender, System.EventArgs args)
    {
        _anchor = null;
        _host?.FilterReferences(string.Empty);
    }

    private void OnInputKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape && ReferencePopup.IsOpen)
        {
            ReferencePopup.IsOpen = false;
            _anchor = null;
            args.Handled = true;

            return;
        }

        if (args.Key == Key.Enter && !Composing(args))
        {
            _composing = false;
        }

        if (!Sends(args, Keyboard.Modifiers, _composing))
        {
            return;
        }

        args.Handled = true;

        if (DataContext is IComposerHost host && host.SendCommand.CanExecute(null))
        {
            host.SendCommand.Execute(null);
        }
    }

    private void OnResizeDrag(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs args)
    {
        double current = InputBox.ActualHeight;
        double wanted = current - args.VerticalChange;

        InputBox.Height = System.Math.Clamp(wanted, InputBox.MinHeight, InputBox.MaxHeight);
    }
}

public interface IComposerHost
{
    ICommand SendCommand { get; }

    ICommand StopCommand { get; }

    IAsyncRelayCommand LoadReferencesCommand { get; }

    string Draft { get; set; }

    ObservableCollection<GenerationReference> References { get; }

    void FilterReferences(string keyword);

    void BeginTuning(object? row);

    void EndTuning();

    void FocusQuickSlot(string slot);
}
