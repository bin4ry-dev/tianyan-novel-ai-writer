using System;
using System.Collections.Generic;
using System.Globalization;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Controls;

namespace TY.Modules.Works;

public static class ConversationChoices
{
    public static bool SameStrings(IReadOnlyList<string> left, IReadOnlyList<string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (!string.Equals(left[index], right[index], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public static bool SameTiers(IReadOnlyList<int> left, IReadOnlyList<int> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            if (left[index] != right[index])
            {
                return false;
            }
        }

        return true;
    }

    public static bool SameCandidates(IReadOnlyList<ModelOption> left, IReadOnlyList<ModelOption> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        for (int index = 0; index < left.Count; index++)
        {
            ModelOption one = left[index];
            ModelOption another = right[index];

            if (one.ProviderKey != another.ProviderKey
                || one.ModelId != another.ModelId
                || one.Title != another.Title)
            {
                return false;
            }
        }

        return true;
    }

    public static bool Same(ModelOption? left, ModelOption? right)
    {
        return left is not null
            && right is not null
            && left.ProviderKey == right.ProviderKey
            && left.ModelId == right.ModelId;
    }

    public static string Sized(int tokens)
    {
        if (tokens >= 1_000_000 && tokens % 100_000 == 0)
        {
            return (tokens / 1_000_000d).ToString("0.##", CultureInfo.InvariantCulture) + "M";
        }

        return (tokens / 1_000d).ToString("0.#", CultureInfo.InvariantCulture) + "K";
    }

    public static ModelOption? Real(ModelOption? chosen)
    {
        return chosen is null || chosen.ProviderKey.Length == 0 ? null : chosen;
    }

    public static Choice<bool?> Pick(IReadOnlyList<Choice<bool?>> choices, bool? value)
    {
        foreach (Choice<bool?> choice in choices)
        {
            if (choice.Value == value)
            {
                return choice;
            }
        }

        return choices[0];
    }

    public static Choice<string> Pick(IReadOnlyList<Choice<string>> choices, string value)
    {
        foreach (Choice<string> choice in choices)
        {
            if (choice.Value == value)
            {
                return choice;
            }
        }

        return choices[0];
    }

    public static Choice<int?> Pick(IReadOnlyList<Choice<int?>> choices, int? value)
    {
        foreach (Choice<int?> choice in choices)
        {
            if (choice.Value == value)
            {
                return choice;
            }
        }

        return choices[0];
    }
}
