using System;
using System.Text.RegularExpressions;

namespace TY.Framework.UI.Chat;

internal sealed partial class ChatSeams
{
    private char _fence;

    private int _fenceLength;

    private bool _blank = true;

    private bool _list;

    private bool _indented;

    private bool _quote;

    private bool _table;

    private int _lines;

    public bool Referenced { get; private set; }

    public void Reset()
    {
        _fence = '\0';
        _fenceLength = 0;
        _blank = true;
        _list = false;
        _indented = false;
        _quote = false;
        _table = false;
        _lines = 0;
        Referenced = false;
    }

    public bool Joins(string rendered, string delta)
    {
        if (_fence != '\0' || !EndsBlank(rendered) || Referenced)
        {
            return false;
        }

        if (_lines == 0)
        {
            return true;
        }

        ReadOnlySpan<char> first = FirstLine(delta);

        if (first.IsEmpty)
        {
            return true;
        }

        Kind next = Classify(first);
        bool leading = first[0] is ' ' or '\t';

        if ((_list || _quote || _table)
            && (leading || next is Kind.List or Kind.Indented or Kind.Quote or Kind.Table))
        {
            return false;
        }

        return !(_indented && next == Kind.Indented);
    }

    public static bool Refers(string text)
    {
        int start = 0;

        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            int stop = end < 0 ? text.Length : end;

            if (ReferencePattern().IsMatch(text.AsSpan(start, stop - start)))
            {
                return true;
            }

            start = end < 0 ? text.Length : end + 1;
        }

        return false;
    }

    public void Read(string text)
    {
        int start = 0;

        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            int stop = end < 0 ? text.Length : end;
            ReadOnlySpan<char> line = text.AsSpan(start, stop - start).TrimEnd('\r');

            Line(line);

            start = end < 0 ? text.Length : end + 1;
        }
    }

    public static int Settled(string text, int floor)
    {
        int lower = Math.Max(1, floor - 1);

        for (int index = text.Length - 1; index >= lower; index--)
        {
            if (text[index] != '\n')
            {
                continue;
            }

            int previous = index - 1;

            if (previous > 0 && text[previous] == '\r')
            {
                previous--;
            }

            if (text[previous] == '\n')
            {
                return index + 1;
            }
        }

        return floor > 0 && floor <= text.Length && text[floor - 1] == '\n' ? floor : -1;
    }

    private void Line(ReadOnlySpan<char> line)
    {
        if (_fence != '\0')
        {
            if (Closes(line))
            {
                _fence = '\0';
                _fenceLength = 0;
            }

            return;
        }

        if (line.IsWhiteSpace())
        {
            _blank = true;

            return;
        }

        if (_blank)
        {
            _list = false;
            _indented = false;
            _quote = false;
            _table = false;
            _blank = false;
        }

        _lines++;

        if (ReferencePattern().IsMatch(line))
        {
            Referenced = true;
        }

        switch (Classify(line))
        {
            case Kind.Fence:
                ReadOnlySpan<char> marker = line.TrimStart();

                _fence = marker[0];
                _fenceLength = Run(marker, _fence);

                break;

            case Kind.List:
                _list = true;

                break;

            case Kind.Indented:
                _indented = true;

                break;

            case Kind.Quote:
                _quote = true;

                break;

            case Kind.Table:
                _table = true;

                break;
        }
    }

    private bool Closes(ReadOnlySpan<char> line)
    {
        ReadOnlySpan<char> trimmed = line.Trim();

        return trimmed.Length >= _fenceLength
            && Run(trimmed, _fence) == trimmed.Length;
    }

    private static Kind Classify(ReadOnlySpan<char> line)
    {
        int indent = 0;

        foreach (char character in line)
        {
            if (character == ' ')
            {
                indent++;
            }
            else if (character == '\t')
            {
                indent += 4;
            }
            else
            {
                break;
            }
        }

        if (indent >= 4)
        {
            return Kind.Indented;
        }

        ReadOnlySpan<char> body = line.TrimStart();

        if (body.StartsWith("```") || body.StartsWith("~~~"))
        {
            return Kind.Fence;
        }

        if (body.StartsWith(">"))
        {
            return Kind.Quote;
        }

        if (RulePattern().IsMatch(body))
        {
            return Kind.Rule;
        }

        if (ListPattern().IsMatch(body))
        {
            return Kind.List;
        }

        return body.IndexOf('|') >= 0 ? Kind.Table : Kind.Other;
    }

    private static ReadOnlySpan<char> FirstLine(string text)
    {
        int start = 0;

        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            int stop = end < 0 ? text.Length : end;
            ReadOnlySpan<char> line = text.AsSpan(start, stop - start).TrimEnd('\r');

            if (!line.IsWhiteSpace())
            {
                return line;
            }

            start = end < 0 ? text.Length : end + 1;
        }

        return [];
    }

    private static bool EndsBlank(string text)
    {
        int end = text.Length - 1;

        if (end < 1 || text[end] != '\n')
        {
            return false;
        }

        int previous = end - 1;

        if (previous > 0 && text[previous] == '\r')
        {
            previous--;
        }

        return text[previous] == '\n';
    }

    private static int Run(ReadOnlySpan<char> text, char marker)
    {
        int count = 0;

        while (count < text.Length && text[count] == marker)
        {
            count++;
        }

        return count;
    }

    [GeneratedRegex(@"^\s{0,3}\[[^\]]+\]:")]
    private static partial Regex ReferencePattern();

    [GeneratedRegex(@"^([-*_])(\s*\1){2,}\s*$")]
    private static partial Regex RulePattern();

    [GeneratedRegex(@"^([-*+]|\d+[.)])(\s|$)")]
    private static partial Regex ListPattern();

    private enum Kind
    {
        Other,
        Fence,
        List,
        Indented,
        Quote,
        Rule,
        Table
    }
}
