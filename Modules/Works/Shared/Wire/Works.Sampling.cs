using System;
using System.Collections.Generic;

namespace TY.Modules.Works;

public static class WorkChapterSampling
{
    public const int MinCount = 10;

    public const int MaxCount = 15;

    public const int DefaultCount = 12;

    public const int HeadCount = 3;

    public const int TailTwoThreshold = 12;

    public static IReadOnlyList<NovelChapterLink> Pick(
        IReadOnlyList<NovelChapterLink> chapters,
        int count = DefaultCount)
    {
        List<NovelChapterLink> clean = Filter(chapters);
        int total = clean.Count;

        if (total == 0)
        {
            return [];
        }

        int target = Math.Clamp(count, MinCount, MaxCount);

        if (total <= target)
        {
            return clean;
        }

        int tail = target >= TailTwoThreshold ? 2 : 1;
        SortedSet<int> picked = [];

        for (int index = 0; index < HeadCount && index < total; index++)
        {
            picked.Add(index);
        }

        for (int offset = 0; offset < tail; offset++)
        {
            picked.Add(total - 1 - offset);
        }

        Spread(picked, HeadCount, total - 1 - tail, target);
        Fill(picked, total, target);

        List<NovelChapterLink> result = new(picked.Count);

        foreach (int index in picked)
        {
            result.Add(clean[index]);
        }

        return result;
    }

    private static List<NovelChapterLink> Filter(IReadOnlyList<NovelChapterLink> chapters)
    {
        List<NovelChapterLink> kept = [];

        foreach (NovelChapterLink chapter in chapters)
        {
            string title = chapter.Title.Trim();

            if (title.Length == 0)
            {
                continue;
            }

            if (!WorkParsing.ChapterMark.IsMatch(title) && IsNoise(title))
            {
                continue;
            }

            kept.Add(chapter);
        }

        return kept;
    }

    private static bool IsNoise(string title)
    {
        foreach (string word in WorkParsing.NoiseWords)
        {
            if (title.Contains(word, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void Spread(SortedSet<int> picked, int low, int high, int target)
    {
        int need = target - picked.Count;

        if (need <= 0 || high < low)
        {
            return;
        }

        int span = high - low;

        for (int step = 0; step < need; step++)
        {
            int index = need == 1
                ? low + (span / 2)
                : low + (int)Math.Round((double)step * span / (need - 1));

            picked.Add(Math.Clamp(index, low, high));
        }
    }

    private static void Fill(SortedSet<int> picked, int total, int target)
    {
        for (int index = 0; index < total && picked.Count < target; index++)
        {
            picked.Add(index);
        }
    }
}
