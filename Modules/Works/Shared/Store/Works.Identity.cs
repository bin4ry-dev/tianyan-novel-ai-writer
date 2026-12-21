using System;
using System.Collections.Generic;
using System.Globalization;

namespace TY.Modules.Works;

public static class WorkIdentity
{
    public const string WorkPrefix = "Work";

    public const int NumberWidth = 4;

    public const int MaxNumberWidth = 9;

    public const int MaxNumber = 999_999_999;

    private const char Separator = '-';

    public static string Compose(string prefix, int number)
    {
        return string.Concat(prefix, Separator, number.ToString("D" + NumberWidth, CultureInfo.InvariantCulture));
    }

    public static bool TryParse(string? id, string prefix, out int number)
    {
        number = 0;

        if (string.IsNullOrEmpty(id) || prefix.Length == 0)
        {
            return false;
        }

        if (!id.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        int width = id.Length - prefix.Length - 1;

        if (width < NumberWidth || width > MaxNumberWidth || id[prefix.Length] != Separator)
        {
            return false;
        }

        ReadOnlySpan<char> digits = id.AsSpan(prefix.Length + 1);

        foreach (char digit in digits)
        {
            if (!char.IsAsciiDigit(digit))
            {
                return false;
            }
        }

        if (width > NumberWidth && digits[0] == '0')
        {
            return false;
        }

        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
    }

    public static bool IsValid(string? id, string prefix)
    {
        return TryParse(id, prefix, out _);
    }

    public static int ChapterNumber(string chapterId)
    {
        return TryParse(chapterId, WorkDomains.ChapterKey, out int number) ? number : 0;
    }

    public static bool Looks(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }

        int separator = id.LastIndexOf(Separator);
        int width = id.Length - separator - 1;

        if (separator <= 0 || width < NumberWidth || width > MaxNumberWidth)
        {
            return false;
        }

        for (int index = 0; index < separator; index++)
        {
            if (!char.IsAsciiLetter(id[index]))
            {
                return false;
            }
        }

        for (int index = separator + 1; index < id.Length; index++)
        {
            if (!char.IsAsciiDigit(id[index]))
            {
                return false;
            }
        }

        return true;
    }

    public static int NextNumber(IEnumerable<string?> existing, string prefix)
    {
        int highest = 0;

        foreach (string? id in existing)
        {
            if (TryParse(id, prefix, out int number) && number > highest)
            {
                highest = number;
            }
        }

        return highest + 1;
    }

    public static int VacantNumber(IEnumerable<string?> existing, string prefix)
    {
        HashSet<int> taken = [];

        foreach (string? id in existing)
        {
            if (TryParse(id, prefix, out int number))
            {
                taken.Add(number);
            }
        }

        int candidate = 1;

        while (taken.Contains(candidate))
        {
            candidate++;
        }

        return candidate;
    }

    public static string NextId(IEnumerable<string?> existing, string prefix)
    {
        return Compose(prefix, NextNumber(existing, prefix));
    }
}
