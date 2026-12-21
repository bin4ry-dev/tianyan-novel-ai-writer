using System;
using System.Collections.Generic;
using System.Linq;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public static class WorkRepetition
{
    public const int OpeningTail = 300;

    public const int OpeningHead = 500;

    public const int ParagraphFloor = 40;

    public const int HalvesFloor = 200;

    public static IReadOnlyList<AgentIssue> Issues(string text, string previous)
    {
        if (text.Length == 0)
        {
            return [];
        }

        List<AgentIssue> issues = [];

        string[] paragraphs =
        [
            .. text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => line.Length > ParagraphFloor)
        ];

        HashSet<int>[] grams = new HashSet<int>[paragraphs.Length];

        for (int index = 0; index < paragraphs.Length; index++)
        {
            grams[index] = Grams(paragraphs[index]);
        }

        for (int left = 0; left < paragraphs.Length; left++)
        {
            for (int right = left + 1; right < paragraphs.Length; right++)
            {
                if (Alike(grams[left], grams[right]) <= WorkLedgerThresholds.ParagraphRepeat)
                {
                    continue;
                }

                issues.Add(WorkLedgerRules.Issue(
                    WorkLedgerRules.ParagraphRepeated,
                    WorkAllocation.Count(left + 1),
                    WorkAllocation.Count(right + 1)));

                return issues;
            }
        }

        if (text.Length > HalvesFloor
            && Alike(text.AsSpan(0, text.Length / 2), text.AsSpan(text.Length / 2))
                > WorkLedgerThresholds.HalfRepeat)
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.HalvesRepeated));
        }

        if (previous.Length > 0
            && Alike(Tail(previous, OpeningTail), Head(text, OpeningHead)) > WorkLedgerThresholds.OpeningRepeat)
        {
            issues.Add(WorkLedgerRules.Issue(WorkLedgerRules.OpeningRepeated));
        }

        return issues;
    }

    public static double Alike(string left, string right)
    {
        return Alike(left.AsSpan(), right.AsSpan());
    }

    public static double Alike(ReadOnlySpan<char> left, ReadOnlySpan<char> right)
    {
        return Alike(Grams(left), Grams(right));
    }

    private static double Alike(HashSet<int> first, HashSet<int> second)
    {
        if (first.Count == 0 || second.Count == 0)
        {
            return 0;
        }

        int shared = 0;

        foreach (int gram in first)
        {
            if (second.Contains(gram))
            {
                shared++;
            }
        }

        return (double)shared / (first.Count + second.Count - shared);
    }

    private static HashSet<int> Grams(ReadOnlySpan<char> text)
    {
        HashSet<int> grams = new(Math.Max(0, text.Length - 1));

        for (int index = 0; index + 1 < text.Length; index++)
        {
            grams.Add((text[index] << 16) | text[index + 1]);
        }

        return grams;
    }

    private static string Tail(string body, int length)
    {
        return body.Length <= length ? body : body[^length..];
    }

    private static string Head(string body, int length)
    {
        return body.Length <= length ? body : body[..length];
    }
}
