namespace TY.Framework.Common.Helpers.Tokens;

public interface ITokenCounter
{
    int Estimate(string text);
}

public sealed class TokenCounter : ITokenCounter
{
    public const int CharactersPerToken = 4;

    public int Estimate(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        int wide = 0;
        int narrow = 0;

        foreach (char symbol in text)
        {
            if (IsWide(symbol))
            {
                wide++;
            }
            else
            {
                narrow++;
            }
        }

        return wide + ((narrow + CharactersPerToken - 1) / CharactersPerToken);
    }

    private static bool IsWide(char symbol)
    {
        return symbol is >= '\u1100' and <= '\u115f'
            or >= '\u2e80' and <= '\u303e'
            or >= '\u3041' and <= '\u33ff'
            or >= '\u3400' and <= '\u4dbf'
            or >= '\u4e00' and <= '\u9fff'
            or >= '\ua000' and <= '\ua4cf'
            or >= '\uac00' and <= '\ud7a3'
            or >= '\uf900' and <= '\ufaff'
            or >= '\ufe30' and <= '\ufe4f'
            or >= '\uff00' and <= '\uff60'
            or >= '\uffe0' and <= '\uffe6';
    }
}
