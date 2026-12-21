using System;
using System.Collections.Generic;
using System.Linq;

namespace TY.Modules.Works;

public static class WorkChapterNumbers
{
    public static int Of(WorkIndexEntry chapter)
    {
        return chapter.Number > 0 ? chapter.Number : WorkIdentity.ChapterNumber(chapter.Id);
    }

    public static HashSet<int> Present(IEnumerable<WorkIndexEntry> chapters)
    {
        HashSet<int> present = [];

        foreach (WorkIndexEntry chapter in chapters)
        {
            if (Of(chapter) is > 0 and int number)
            {
                present.Add(number);
            }
        }

        return present;
    }

    public static HashSet<int> Taken(IEnumerable<WorkIndexEntry> chapters)
    {
        HashSet<int> taken = [];

        foreach (WorkIndexEntry chapter in chapters)
        {
            if (Of(chapter) is > 0 and int number)
            {
                taken.Add(number);
            }

            if (WorkIdentity.ChapterNumber(chapter.Id) is > 0 and int own)
            {
                taken.Add(own);
            }
        }

        return taken;
    }

    public static IReadOnlyList<int> Free(WorkVolumePlan row, IReadOnlySet<int> taken)
    {
        List<int> free = [];

        for (int number = Math.Max(1, row.StartChapter); number <= row.EndChapter; number++)
        {
            if (!taken.Contains(number))
            {
                free.Add(number);
            }
        }

        return free;
    }

    public static IReadOnlyList<int> Missing(WorkVolumePlan row, IReadOnlySet<int> present)
    {
        int last = Math.Min(row.EndChapter, present.Count == 0 ? 0 : present.Max());
        List<int> missing = [];

        for (int number = Math.Max(1, row.StartChapter); number <= last; number++)
        {
            if (!present.Contains(number))
            {
                missing.Add(number);
            }
        }

        return missing;
    }

    public static bool Covers(WorkVolumePlan row, IEnumerable<WorkIndexEntry> chapters)
    {
        HashSet<int> present = Present(chapters);

        for (int number = row.StartChapter; number <= row.EndChapter; number++)
        {
            if (!present.Contains(number))
            {
                return false;
            }
        }

        return true;
    }

    public static IReadOnlyList<WorkIndexEntry> Uncovered(
        IEnumerable<WorkIndexEntry> chapters,
        string volumeId,
        IReadOnlySet<string> covered)
    {
        List<WorkIndexEntry> open = [];

        foreach (WorkIndexEntry chapter in chapters)
        {
            if (string.Equals(chapter.ParentId, volumeId, StringComparison.Ordinal) && !covered.Contains(chapter.Id))
            {
                open.Add(chapter);
            }
        }

        open.Sort(Compare);

        return open;
    }

    public static IReadOnlyList<WorkIndexEntry> Ordered(IEnumerable<WorkIndexEntry> chapters)
    {
        List<WorkIndexEntry> ordered = [.. chapters];

        ordered.Sort(Compare);

        return ordered;
    }

    public static int Compare(WorkIndexEntry left, WorkIndexEntry right)
    {
        int byNumber = Of(left).CompareTo(Of(right));

        return byNumber != 0 ? byNumber : string.CompareOrdinal(left.Id, right.Id);
    }
}

public sealed class WorkVacancy
{
    private readonly IReadOnlyList<WorkIndexEntry> _chapters;

    private readonly IReadOnlySet<int> _taken;

    private readonly IReadOnlySet<string> _covered;

    public WorkVacancy(IReadOnlyList<WorkIndexEntry> chapters, IReadOnlySet<string> covered)
    {
        _chapters = chapters;
        _taken = WorkChapterNumbers.Taken(chapters);
        _covered = covered;
    }

    public int Unnumbered(WorkVolumePlan row)
    {
        return WorkChapterNumbers.Free(row, _taken).Count;
    }

    public int Uncovered(string volumeId)
    {
        return WorkChapterNumbers.Uncovered(_chapters, volumeId, _covered).Count;
    }
}
