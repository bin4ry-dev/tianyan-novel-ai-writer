namespace TY.Modules.Works;

public static class WorkTokens
{
    public const int NarrowPerToken = 4;

    public const int Overhead = 1;

    public static int Estimate(params string[] parts)
    {
        int narrow = 0;
        int wide = 0;

        foreach (string part in parts)
        {
            Weigh(part, ref narrow, ref wide);
        }

        return narrow == 0 && wide == 0 ? 0 : wide + Rounded(narrow) + Overhead;
    }

    public static int ForChars(int chars)
    {
        return chars <= 0 ? 0 : chars + Overhead;
    }

    public static int ForWords(int words)
    {
        return ForChars(words);
    }

    private static void Weigh(string part, ref int narrow, ref int wide)
    {
        for (int index = 0; index < part.Length; index++)
        {
            char letter = part[index];

            if (char.IsAscii(letter))
            {
                narrow++;

                continue;
            }

            wide++;

            if (char.IsHighSurrogate(letter) && index + 1 < part.Length && char.IsLowSurrogate(part[index + 1]))
            {
                index++;
            }
        }
    }

    private static int Rounded(int letters)
    {
        return (letters + NarrowPerToken - 1) / NarrowPerToken;
    }
}
