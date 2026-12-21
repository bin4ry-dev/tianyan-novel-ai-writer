using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace TY.Framework.UI.Chat;

public sealed partial class ChatMessageBody : FlowDocumentScrollViewer
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(ChatMessageBody),
        new FrameworkPropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(
        nameof(Markdown),
        typeof(string),
        typeof(ChatMessageBody),
        new FrameworkPropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty TailProperty = DependencyProperty.Register(
        nameof(Tail),
        typeof(string),
        typeof(ChatMessageBody),
        new FrameworkPropertyMetadata(string.Empty, OnContentChanged));

    public static readonly DependencyProperty MentionsProperty = DependencyProperty.Register(
        nameof(Mentions),
        typeof(IReadOnlyList<string>),
        typeof(ChatMessageBody),
        new FrameworkPropertyMetadata(null, OnContentChanged));

    private bool _dirty = true;

    private string? _renderedMarkdown;

    private string? _renderedText;

    private IReadOnlyList<string>? _renderedMentions;

    private Paragraph? _plain;

    private Paragraph? _tail;

    private Run? _tailRun;

    private string _tailText = string.Empty;

    private TextBlock? _measure;

    private readonly ChatSeams _seams = new();

    private bool _rendered;

    private double _settledBottom;

    private string? _measuredText;

    private Shape _measuredShape;

    private Size _measuredSize;

    public ChatMessageBody()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        IsToolBarVisible = false;
        IsSelectionEnabled = false;
        IsInactiveSelectionHighlightEnabled = true;
        Padding = new Thickness(0);
        Background = Brushes.Transparent;
        Visibility = Visibility.Collapsed;
        ContextMenu = null;
        SetResourceReference(ForegroundProperty, "ShellForegroundBrush");
        SetResourceReference(FontFamilyProperty, "AppFontFamily");
        DataContextChanged += OnMessageChanged;

        AddHandler(CommandManager.PreviewCanExecuteEvent, new CanExecuteRoutedEventHandler(CanCopy));
        AddHandler(CommandManager.PreviewExecutedEvent, new ExecutedRoutedEventHandler(OnCopy));
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Markdown
    {
        get => (string)GetValue(MarkdownProperty);
        set => SetValue(MarkdownProperty, value);
    }

    public string Tail
    {
        get => (string)GetValue(TailProperty);
        set => SetValue(TailProperty, value);
    }

    public IReadOnlyList<string>? Mentions
    {
        get => (IReadOnlyList<string>?)GetValue(MentionsProperty);
        set => SetValue(MentionsProperty, value);
    }

    public int RenderPasses { get; private set; }

    public int FullRenders { get; private set; }

    public int Measures { get; private set; }

    public string SelectedText => Selection?.Text ?? string.Empty;

    private void OnMessageChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is ChatBubble)
        {
            DismissSelection();
        }
    }

    private static void OnContentChanged(DependencyObject source, DependencyPropertyChangedEventArgs args)
    {
        ChatMessageBody body = (ChatMessageBody)source;
        body._dirty = true;
        body.SetCurrentValue(VisibilityProperty,
            string.IsNullOrEmpty(body.Text) && string.IsNullOrEmpty(body.Markdown) && string.IsNullOrEmpty(body.Tail)
                ? Visibility.Collapsed
                : Visibility.Visible);
        body.InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size constraint)
    {
        UpdateDocument();

        if (string.IsNullOrEmpty(Markdown))
        {
            string text = string.IsNullOrEmpty(Text) ? Tail ?? string.Empty : Text;
            Shape shape = new(constraint, FontFamily, FontSize, FontStyle, FontWeight, FontStretch, FlowDirection, Language);
            bool same = _measuredText is not null && shape == _measuredShape;
            bool reused = same
                && (string.Equals(_measuredText, text, StringComparison.Ordinal)
                    || (_measuredSize.Width >= constraint.Width
                        && text.StartsWith(_measuredText!, StringComparison.Ordinal)));

            if (!reused)
            {
                _measure ??= new TextBlock { TextWrapping = TextWrapping.Wrap };
                _measure.FontFamily = FontFamily;
                _measure.FontSize = FontSize;
                _measure.FontStyle = FontStyle;
                _measure.FontWeight = FontWeight;
                _measure.FontStretch = FontStretch;
                _measure.FlowDirection = FlowDirection;
                _measure.Language = Language;
                _measure.Text = text;
                _measure.Measure(constraint);

                Measures++;
                _measuredText = text;
                _measuredShape = shape;
                _measuredSize = _measure.DesiredSize;
            }

            constraint.Width = Math.Min(constraint.Width, _measuredSize.Width);
        }
        else
        {
            _measuredText = null;
        }

        Size measured = base.MeasureOverride(constraint);

        return measured.Width > 0 || _measure is null ? measured : _measuredSize;
    }

    private readonly record struct Shape(
        Size Constraint,
        FontFamily Family,
        double Size,
        FontStyle Style,
        FontWeight Weight,
        FontStretch Stretch,
        FlowDirection Direction,
        System.Windows.Markup.XmlLanguage Language);

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs args)
    {
        base.OnPropertyChanged(args);

        if (args.Property == FontSizeProperty
            || args.Property == FontFamilyProperty
            || args.Property == FontStyleProperty
            || args.Property == FontWeightProperty
            || args.Property == FontStretchProperty
            || args.Property == FlowDirectionProperty
            || args.Property == LanguageProperty)
        {
            SyncTypography();
            InvalidateMeasure();
        }
    }

    private void UpdateDocument()
    {
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        string markdown = Markdown ?? string.Empty;
        string text = Text ?? string.Empty;
        string tail = Tail ?? string.Empty;
        bool changed = _renderedMarkdown != markdown || _renderedText != text || !ReferenceEquals(_renderedMentions, Mentions);
        string? delta = changed ? Extension(markdown, text, tail) : null;
        bool rebuild = changed && delta is null;
        bool touched = delta is not null
            && Selection is { IsEmpty: false } held
            && (_tail is null || held.End.CompareTo(_tail.ContentStart) >= 0);
        SelectionBookmark? bookmark = rebuild || touched ? Bookmark() : null;
        TextPointer? start = bookmark is null && !rebuild && Selection is { IsEmpty: false } selection
            ? selection.Start.GetPositionAtOffset(0, LogicalDirection.Backward)
            : null;
        TextPointer? end = start is null ? null : Selection.End.GetPositionAtOffset(0, LogicalDirection.Backward);

        if (Document is null)
        {
            Document = new FlowDocument { PagePadding = new Thickness(0) };
        }

        if (rebuild)
        {
            Rebuild(markdown, text, bookmark);
        }
        else if (delta is not null)
        {
            Append(delta);
        }

        if (changed)
        {
            _renderedMarkdown = markdown;
            _renderedText = text;
            _renderedMentions = Mentions;
        }

        if (tail.Length > 0)
        {
            if (_tail is null)
            {
                _tailRun = new Run();
                _tail = Paragraph();
                _tail.Inlines.Add(_tailRun);
                Document.Blocks.Add(_tail);
            }

            if (tail.StartsWith(_tailText, StringComparison.Ordinal))
            {
                _tailRun!.ContentEnd.InsertTextInRun(tail[_tailText.Length..]);
            }
            else
            {
                _tailRun!.Text = tail;
            }

            _tailText = tail;
        }
        else if (_tail is not null)
        {
            Document.Blocks.Remove(_tail);
            _tail = null;
            _tailRun = null;
            _tailText = string.Empty;
        }

        if (rebuild)
        {
            SyncTypography();
        }

        Restore(bookmark);

        if (start is not null && end is not null)
        {
            Selection.Select(start, end);
        }
    }

    private void Rebuild(string markdown, string text, SelectionBookmark? bookmark)
    {
        _plain = null;
        _tail = null;
        _tailRun = null;
        _tailText = string.Empty;
        _rendered = false;
        _seams.Reset();

        if (markdown.Length > 0 && ChatDocuments.Transform(markdown) is { } rendered)
        {
            RenderPasses++;
            FullRenders++;
            _rendered = true;
            _settledBottom = rendered.Blocks.LastBlock?.Margin.Bottom ?? 0;
            _seams.Read(markdown);

            ChatDocuments.Flatten(rendered);

            if (bookmark is null)
            {
                Document = rendered;
            }
            else
            {
                Document.Blocks.Clear();
                Document.Style = rendered.Style;
                Document.Resources = rendered.Resources;

                while (rendered.Blocks.FirstBlock is { } block)
                {
                    rendered.Blocks.Remove(block);
                    Document.Blocks.Add(block);
                }
            }

            SyncTypography();
            ChatDocuments.Accent(Document, FontSize);

            return;
        }

        Document.Blocks.Clear();
        Document.Style = null;

        if (text.Length > 0 || markdown.Length > 0)
        {
            _plain = Paragraph();

            foreach (Run run in ChatDocuments.Mentions(text.Length > 0 ? text : markdown, Mentions))
            {
                _plain.Inlines.Add(run);
            }

            Document.Blocks.Add(_plain);
        }
    }

    private string? Extension(string markdown, string text, string tail)
    {
        if (!_rendered
            || tail.Length == 0
            || text.Length > 0
            || _renderedText is { Length: > 0 }
            || !ReferenceEquals(_renderedMentions, Mentions)
            || _renderedMarkdown is not { Length: > 0 } before
            || markdown.Length <= before.Length
            || !markdown.StartsWith(before, StringComparison.Ordinal))
        {
            return null;
        }

        string delta = markdown[before.Length..];

        return _seams.Joins(before, delta) && !ChatSeams.Refers(delta) ? delta : null;
    }

    private void Append(string delta)
    {
        if (Document is null || ChatDocuments.Transform(delta) is not { } rendered || rendered.Blocks.FirstBlock is null)
        {
            _seams.Read(delta);

            return;
        }

        RenderPasses++;

        Block? previous = _tail is null ? Document.Blocks.LastBlock : _tail.PreviousBlock;

        if (previous is not null)
        {
            Thickness margin = previous.Margin;
            previous.Margin = new Thickness(margin.Left, margin.Top, margin.Right, _settledBottom);
        }

        _settledBottom = rendered.Blocks.LastBlock!.Margin.Bottom;

        Block? trailing = null;

        while (rendered.Blocks.FirstBlock is { } block)
        {
            rendered.Blocks.Remove(block);

            if (_tail is null)
            {
                Document.Blocks.Add(block);
            }
            else
            {
                Document.Blocks.InsertBefore(_tail, block);
            }

            ChatDocuments.Accent(block, FontSize);
            trailing = block;
        }

        if (trailing is not null)
        {
            Thickness margin = trailing.Margin;
            trailing.Margin = new Thickness(margin.Left, margin.Top, margin.Right, 0);
        }

        _seams.Read(delta);
    }

    private void SyncTypography()
    {
        if (Document is not { } document)
        {
            return;
        }

        document.FontSize = FontSize;
        document.FontFamily = FontFamily;
        document.FontStyle = FontStyle;
        document.FontWeight = FontWeight;
        document.FontStretch = FontStretch;
        document.FlowDirection = FlowDirection;
        document.Language = Language;
    }

    private static Paragraph Paragraph()
    {
        return new Paragraph { Margin = new Thickness(0), Padding = new Thickness(0) };
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs args)
    {
        if (args.Handled)
        {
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
}
