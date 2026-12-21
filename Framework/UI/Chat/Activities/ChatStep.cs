using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TY.Framework.UI.Chat;

public enum ChatStepKind
{
    Note,
    Tool,
    Search
}

public sealed record ChatStepPart(string Caption, string Body);

public sealed class ChatStepBuffer
{
    private string _text;

    private StringBuilder? _pending;

    private string? _publishedText;

    private int _publishedLength;

    public ChatStepBuffer(string text = "")
    {
        _text = text;
        _publishedText = text;
        _publishedLength = text.Length;
    }

    public event EventHandler? Changed;

    public int Generation { get; private set; }

    public int Length => _publishedLength;

    public string PublishedText => _publishedText ??= Read(0, _publishedLength);

    public string Text => _pending?.ToString() ?? _text;

    public string Read(int offset, int count)
    {
        return _pending is null ? _text.Substring(offset, count) : _pending.ToString(offset, count);
    }

    public void Append(string delta)
    {
        (_pending ??= new StringBuilder(_text)).Append(delta);
    }

    public void Publish()
    {
        int length = _pending?.Length ?? _text.Length;

        if (_publishedLength == length)
        {
            return;
        }

        _publishedLength = length;
        _publishedText = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Seal()
    {
        _text = PublishedText;
        _pending = null;
    }

    public void Reset(string text)
    {
        if (_pending is null && _text == text)
        {
            return;
        }

        _text = text;
        _pending = null;
        _publishedText = text;
        _publishedLength = text.Length;
        Generation++;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class ChatProseText
{
    private static readonly Regex BlankRun = new(@"[ \t]*\n(?:[ \t]*\n)+", RegexOptions.NonBacktracking);

    private readonly StringBuilder _spaces = new();

    private bool _started;

    private bool _carriage;

    private int _lineBreaks;

    private int _lastBreak;

    private bool _simpleSpaces = true;

    public string Append(ReadOnlySpan<char> text)
    {
        StringBuilder output = new(text.Length);

        foreach (char original in text)
        {
            if (_carriage && original == '\n')
            {
                _carriage = false;

                continue;
            }

            _carriage = original == '\r';
            char letter = _carriage ? '\n' : original;

            if (char.IsWhiteSpace(letter))
            {
                if (_started)
                {
                    _spaces.Append(letter);

                    if (letter == '\n')
                    {
                        _lineBreaks++;
                        _lastBreak = _spaces.Length - 1;
                    }
                    else
                    {
                        _simpleSpaces &= letter is ' ' or '\t';
                    }
                }

                continue;
            }

            if (_spaces.Length > 0)
            {
                if (_lineBreaks < 2)
                {
                    output.Append(_spaces);
                }
                else if (_simpleSpaces)
                {
                    output.Append('\n');
                    output.Append(_spaces, _lastBreak + 1, _spaces.Length - _lastBreak - 1);
                }
                else
                {
                    output.Append(BlankRun.Replace(_spaces.ToString(), "\n"));
                }

                _spaces.Clear();
                _lineBreaks = 0;
                _simpleSpaces = true;
            }

            output.Append(letter);
            _started = true;
        }

        return output.ToString();
    }

    public static string Normalize(string text)
    {
        return new ChatProseText().Append(text);
    }
}

public static class ChatStepText
{
    public const int PreviewCharacters = 512;

    private const string Bold = "**";

    public static string FirstLine(string text)
    {
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (Clean(line) is { Length: > 0 } cleaned)
            {
                return cleaned;
            }
        }

        return string.Empty;
    }

    public static string Clean(ReadOnlySpan<char> line)
    {
        ReadOnlySpan<char> trimmed = line.Trim();

        if (trimmed.IsEmpty)
        {
            return string.Empty;
        }

        if (trimmed.Length > PreviewCharacters)
        {
            int length = char.IsHighSurrogate(trimmed[PreviewCharacters - 1]) ? PreviewCharacters - 1 : PreviewCharacters;
            trimmed = trimmed[..length];
        }

        if (!trimmed.IsEmpty && char.IsHighSurrogate(trimmed[^1]))
        {
            trimmed = trimmed[..^1];
        }

        return trimmed.IndexOf(Bold, StringComparison.Ordinal) < 0
            ? trimmed.ToString()
            : trimmed.ToString().Replace(Bold, string.Empty, StringComparison.Ordinal).Trim();
    }
}

public sealed class ChatStepPreview
{
    private readonly StringBuilder _line = new();

    private bool _heading = true;

    private bool _blank = true;

    public string Latest { get; private set; } = string.Empty;

    public bool Feed(ReadOnlySpan<char> delta)
    {
        bool moved = false;

        foreach (char letter in delta)
        {
            if (letter == '\r')
            {
                continue;
            }

            if (letter != '\n')
            {
                if (letter != ' ' && letter != '\t')
                {
                    _blank = false;
                }

                if (_heading
                    && _line.Length < ChatStepText.PreviewCharacters
                    && (_line.Length > 0 || !char.IsWhiteSpace(letter)))
                {
                    _line.Append(letter);
                }

                continue;
            }

            if (_blank)
            {
                _heading = true;
                _line.Clear();

                continue;
            }

            if (_heading)
            {
                if (ChatStepText.Clean(_line.ToString()) is { Length: > 0 } candidate && candidate != Latest)
                {
                    Latest = candidate;
                    moved = true;
                }

                _heading = false;
                _line.Clear();
            }

            _blank = true;
        }

        return moved;
    }
}

public readonly record struct ChatStepSlot(ChatStep Step, int Index)
{
    public void Settle(string body)
    {
        Step.Settle(Index, body);
    }
}

public sealed partial class ChatStep : ObservableObject
{
    private readonly TimeProvider? _clock;

    private readonly ChatStepBuffer _buffer;

    private List<ChatCall>? _calls;

    private List<string>? _keywords;

    private HashSet<string>? _keywordSet;

    private ChatStepPreview? _preview;

    private ObservableCollection<ChatStepPart>? _parts;

    private string? _callBody;

    private string _label = string.Empty;

    private DateTimeOffset? _published;

    private int _busyCalls;

    private bool _dirty;

    private bool _closed;

    public ChatStep(
        ChatStepKind kind,
        string callId = "",
        string header = "",
        string body = "",
        bool busy = false,
        TimeProvider? clock = null,
        string iconKey = "")
    {
        Kind = kind;
        CallId = callId;
        _header = header;
        _buffer = new ChatStepBuffer(body);
        _isBusy = busy;
        _clock = clock;
        _iconKey = iconKey;

        if (kind != ChatStepKind.Note)
        {
            return;
        }

        if (body.Length == 0)
        {
            _preview = new ChatStepPreview();

            return;
        }

        _closed = true;
        _summary = ChatStepText.FirstLine(body);
    }

    public ChatStepKind Kind { get; }

    public string CallId { get; }

    public int Seconds { get; set; }

    public bool Plain { get; init; }

    public bool IsNote => Kind == ChatStepKind.Note;

    public bool IsCall => Kind != ChatStepKind.Note;

    public bool ShowsSummary => Summary.Length > 0 && !Plain && (IsCall || !IsExpanded);

    public int Calls => Kind == ChatStepKind.Note ? 0 : Math.Max(1, _calls?.Count ?? 0);

    public string Text => IsCall && _calls is { Count: > 0 } ? Body : _dirty ? _buffer.Text : Body;

    public ChatStepBuffer Buffer => _buffer;

    public string Body
    {
        get => _calls is { Count: > 0 }
            ? _callBody ??= string.Join(Environment.NewLine, _calls.Where(call => call.Got.Length > 0).Select(call => call.Got))
            : _buffer.PublishedText;
        set
        {
            if (Body == value)
            {
                return;
            }

            _callBody = value;
            _buffer.Reset(value);
            OnPropertyChanged();
        }
    }

    public IReadOnlyList<ChatStepPart> Parts
    {
        get
        {
            if (_parts is null)
            {
                _parts = [];

                if (_calls is not null)
                {
                    foreach (ChatCall call in _calls)
                    {
                        _parts.Add(new ChatStepPart(call.Ask, call.Got));
                    }
                }
            }

            return _parts;
        }
    }

    [ObservableProperty]
    private string _header;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSummary))]
    private string _summary = string.Empty;

    [ObservableProperty]
    private string _iconKey;

    [ObservableProperty]
    private string _suffix = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsSummary))]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _isMerged;

    public static ChatStep Called(string label, string iconKey = "")
    {
        ChatStep step = new(ChatStepKind.Tool, iconKey: iconKey);
        step._label = label;

        return step;
    }

    public static ChatStep Searched(string iconKey = "")
    {
        return new ChatStep(ChatStepKind.Search, iconKey: iconKey);
    }

    public bool Joins(ChatStepKind kind, string label)
    {
        return Kind == kind
            && _calls is { Count: > 0 }
            && (kind == ChatStepKind.Search || string.Equals(_label, label, StringComparison.Ordinal));
    }

    public int Join(IReadOnlyList<string> keywords, string body, bool busy, string? asked = null)
    {
        if (keywords.Count > 0)
        {
            _keywords ??= [];
            _keywordSet ??= new HashSet<string>(StringComparer.Ordinal);

            foreach (string keyword in keywords)
            {
                if (_keywordSet.Add(keyword))
                {
                    _keywords.Add(keyword);
                }
            }
        }

        string ask = asked ?? (Kind == ChatStepKind.Search
            ? string.Join(ChatText.Separator, keywords)
            : ChatStepText.FirstLine(body));
        (_calls ??= []).Add(new ChatCall(ask, body, busy));
        _busyCalls += busy ? 1 : 0;
        int index = _calls.Count - 1;
        Refresh(index);

        return index;
    }

    public void Settle(int index, string body)
    {
        if (_calls is null || index < 0 || index >= _calls.Count)
        {
            return;
        }

        ChatCall call = _calls[index];

        if (body.Length > 0)
        {
            call.Got = body;
        }

        if (call.Busy)
        {
            _busyCalls--;
            call.Busy = false;
        }

        Refresh(index);
    }

    public void Append(string delta)
    {
        if (delta.Length == 0)
        {
            return;
        }

        Glance(delta);
        _buffer.Append(delta);
        _dirty = true;

        if (_clock is null)
        {
            Flush();

            return;
        }

        if (!IsExpanded)
        {
            return;
        }

        DateTimeOffset now = _clock.GetUtcNow();

        if (_published is { } last && (now - last).TotalMilliseconds < ChatBubble.MergeWindowMilliseconds)
        {
            return;
        }

        Flush();
    }

    public void Flush()
    {
        if (!_dirty)
        {
            return;
        }

        _dirty = false;
        _published = _clock?.GetUtcNow();
        _buffer.Publish();
        OnPropertyChanged(nameof(Body));
    }

    public void Done()
    {
        Flush();
        _buffer.Seal();

        if (!IsNote || Plain)
        {
            return;
        }

        _closed = true;
        Summary = ChatStepText.FirstLine(Body);
    }

    private void Glance(string delta)
    {
        if (!IsNote || Plain)
        {
            return;
        }

        if (_preview is null)
        {
            _preview = new ChatStepPreview();
            _preview.Feed(_buffer.PublishedText);
        }

        bool reopened = _closed;
        _closed = false;

        if (_preview.Feed(delta) || reopened)
        {
            Summary = _preview.Latest;
        }
    }

    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
        {
            Flush();
        }
    }

    private void Refresh(int index)
    {
        _callBody = null;
        Header = Kind == ChatStepKind.Search ? ChatText.Searched : ChatText.SummaryTool(_label);
        Summary = Kind == ChatStepKind.Search ? SearchPreview() : ChatStepText.Clean(_calls![^1].Ask);
        IsBusy = _busyCalls > 0;
        IsMerged = _calls!.Count > 1;
        Suffix = IsMerged ? ChatText.SummaryTimes(_calls.Count) : string.Empty;

        if (!IsMerged)
        {
            _buffer.Reset(_calls[0].Got);
        }

        if (_parts is not null)
        {
            ChatStepPart part = new(_calls[index].Ask, _calls[index].Got);

            if (index < _parts.Count)
            {
                _parts[index] = part;
            }
            else
            {
                _parts.Add(part);
            }
        }

        OnPropertyChanged(nameof(Body));
    }

    private string SearchPreview()
    {
        if (_keywords is null)
        {
            return string.Empty;
        }

        StringBuilder result = new();

        foreach (string keyword in _keywords)
        {
            if (result.Length > 0)
            {
                result.Append(ChatText.Separator);
            }

            int count = Math.Min(keyword.Length, ChatStepText.PreviewCharacters - result.Length);

            if (count > 0)
            {
                result.Append(keyword.AsSpan(0, count));
            }

            if (result.Length >= ChatStepText.PreviewCharacters)
            {
                break;
            }
        }

        return ChatStepText.Clean(result.ToString());
    }

    private sealed class ChatCall
    {
        public ChatCall(string ask, string got, bool busy)
        {
            Ask = ask;
            Got = got;
            Busy = busy;
        }

        public string Ask { get; }

        public string Got { get; set; }

        public bool Busy { get; set; }
    }
}
