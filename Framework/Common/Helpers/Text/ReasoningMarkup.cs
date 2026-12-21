using System;
using System.Collections.Generic;
using System.Text;

namespace TY.Framework.Common.Helpers.Text;

public sealed class ReasoningMarkupReader
{
    public const string ThinkOpen = "<think>";

    public const string ThinkClose = "</think>";

    private const int HoldLimit = 64;

    private string _held = string.Empty;

    private bool _inReasoning;

    public readonly record struct ReasoningSegment(string Text, bool IsReasoning);

    public IReadOnlyList<ReasoningSegment> Read(string? delta)
    {
        List<ReasoningSegment> segments = [];

        Scan(_held + (delta ?? string.Empty), segments, holdPartial: true);

        return segments;
    }

    public IReadOnlyList<ReasoningSegment> Flush()
    {
        List<ReasoningSegment> segments = [];

        if (_held.Length > 0)
        {
            Scan(_held, segments, holdPartial: false);
        }

        _held = string.Empty;

        return segments;
    }

    private void Scan(string buffer, List<ReasoningSegment> segments, bool holdPartial)
    {
        _held = string.Empty;

        int pos = 0;
        StringBuilder current = new();

        void Emit()
        {
            if (current.Length > 0)
            {
                segments.Add(new ReasoningSegment(current.ToString(), _inReasoning));
                current.Clear();
            }
        }

        while (pos < buffer.Length)
        {
            int lt = buffer.IndexOf('<', pos);

            if (lt < 0)
            {
                current.Append(buffer, pos, buffer.Length - pos);

                break;
            }

            if (lt > pos)
            {
                current.Append(buffer, pos, lt - pos);
            }

            ReadOnlySpan<char> rest = buffer.AsSpan(lt);

            if (rest.StartsWith(ThinkOpen, StringComparison.Ordinal))
            {
                Emit();
                _inReasoning = true;
                pos = lt + ThinkOpen.Length;

                continue;
            }

            if (rest.StartsWith(ThinkClose, StringComparison.Ordinal))
            {
                Emit();
                _inReasoning = false;
                pos = lt + ThinkClose.Length;

                continue;
            }

            if (rest.Length >= 2 && (rest[1] == '\uFF5C' || rest[1] == '|'))
            {
                int after = CloseSentinel(buffer, lt + 2);

                if (after >= 0)
                {
                    pos = after;

                    continue;
                }

                if (holdPartial && buffer.Length - lt <= HoldLimit)
                {
                    _held = buffer[lt..];

                    Emit();

                    return;
                }

                current.Append('<');
                pos = lt + 1;

                continue;
            }

            if (holdPartial && Partial(rest))
            {
                _held = buffer[lt..];

                Emit();

                return;
            }

            current.Append('<');
            pos = lt + 1;
        }

        Emit();
    }

    private static int CloseSentinel(string buffer, int from)
    {
        for (int index = from; index < buffer.Length - 1; index++)
        {
            if (buffer[index] == '<')
            {
                return -1;
            }

            if ((buffer[index] == '\uFF5C' || buffer[index] == '|') && buffer[index + 1] == '>')
            {
                return index + 2;
            }
        }

        return -1;
    }

    private static bool Partial(ReadOnlySpan<char> rest)
    {
        return Prefix(rest, ThinkOpen) || Prefix(rest, ThinkClose);
    }

    private static bool Prefix(ReadOnlySpan<char> rest, string full)
    {
        return rest.Length < full.Length && full.AsSpan(0, rest.Length).SequenceEqual(rest);
    }
}

public static class ReasoningMarkup
{
    public readonly record struct Parts(string Content, string Reasoning);

    public static bool Contains(string? text)
    {
        return !string.IsNullOrEmpty(text)
            && (text.Contains(ReasoningMarkupReader.ThinkOpen, StringComparison.Ordinal)
                || text.Contains(ReasoningMarkupReader.ThinkClose, StringComparison.Ordinal)
                || text.Contains("<\uFF5C", StringComparison.Ordinal)
                || text.Contains("<|", StringComparison.Ordinal));
    }

    public static Parts Split(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new Parts(string.Empty, string.Empty);
        }

        ReasoningMarkupReader reader = new();
        StringBuilder content = new();
        StringBuilder reasoning = new();

        void Take(IReadOnlyList<ReasoningMarkupReader.ReasoningSegment> segments)
        {
            foreach (ReasoningMarkupReader.ReasoningSegment segment in segments)
            {
                (segment.IsReasoning ? reasoning : content).Append(segment.Text);
            }
        }

        Take(reader.Read(text));
        Take(reader.Flush());

        return new Parts(content.ToString(), reasoning.ToString());
    }
}
