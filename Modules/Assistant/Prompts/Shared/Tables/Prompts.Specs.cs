using System;
using System.Globalization;

namespace TY.Modules.Assistant.Prompts;

public static class PromptSpecs
{
    public const string TargetWordsMarker = "【目标字数】";

    public const int TargetWordsDigits = 6;

    public static int TargetWords(string body)
    {
        int marked = body.IndexOf(TargetWordsMarker, StringComparison.Ordinal);

        if (marked < 0)
        {
            return 0;
        }

        int index = marked + TargetWordsMarker.Length;

        while (index < body.Length && body[index] is ' ' or '\t' or '\u3000')
        {
            index++;
        }

        int start = index;

        while (index < body.Length && index - start < TargetWordsDigits && char.IsAsciiDigit(body[index]))
        {
            index++;
        }

        return index > start
            && int.TryParse(
                body.AsSpan(start, index - start),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out int words)
                ? words
                : 0;
    }
}
