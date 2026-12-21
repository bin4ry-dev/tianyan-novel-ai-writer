using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace TY.Framework.General.Language;

public sealed record LanguageEntry(string Tag)
{
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(Tag);

    public CultureInfo Formats { get; } = CultureInfo.CreateSpecificCulture(Tag);

    public string NativeName => Culture.NativeName;

    public string DisplayName => Culture.DisplayName;

    public string Label => NativeName == DisplayName || NativeName.Contains('(') || NativeName.Contains('（')
        ? NativeName
        : LanguageText.DualName(NativeName, DisplayName);
}

public static class LanguageCatalog
{
    public const string FollowSystemTag = "";

    public const string ChineseSimplified = "zh-Hans";

    public const string English = "en";

    public static IReadOnlyList<LanguageEntry> All { get; } =
    [
        new LanguageEntry(ChineseSimplified),
        new LanguageEntry(English)
    ];

    public static LanguageEntry Fallback => All[0];

    public static LanguageEntry? Find(string tag)
    {
        return All.FirstOrDefault(entry => string.Equals(entry.Tag, tag, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsKnown(string tag)
    {
        return tag == FollowSystemTag || Find(tag) is not null;
    }

    public static LanguageEntry Resolve(string tag)
    {
        return tag == FollowSystemTag ? Match(CultureInfo.InstalledUICulture) : Find(tag) ?? Fallback;
    }

    public static LanguageEntry Match(CultureInfo culture)
    {
        for (CultureInfo walked = culture; !string.IsNullOrEmpty(walked.Name); walked = walked.Parent)
        {
            LanguageEntry? hit = Find(walked.Name);

            if (hit is not null)
            {
                return hit;
            }
        }

        return Fallback;
    }
}
