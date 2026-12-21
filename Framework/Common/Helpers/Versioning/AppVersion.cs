using System;
using System.Globalization;
using System.Reflection;

namespace TY.Framework.Common.Helpers.Versioning;

public sealed record AppVersion(int Major, int Minor, int Patch, string PreRelease) : IComparable<AppVersion>
{
    public static AppVersion Zero { get; } = new(0, 0, 0, string.Empty);

    public static AppVersion Current { get; } = ReadCurrent();

    public bool IsPreRelease => PreRelease.Length > 0;

    public static bool TryParse(string? text, out AppVersion version)
    {
        version = Zero;

        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string trimmed = text.Trim();
        int metadata = trimmed.IndexOf('+');

        if (metadata >= 0)
        {
            trimmed = trimmed[..metadata];
        }

        string pre = string.Empty;
        int dash = trimmed.IndexOf('-');

        if (dash >= 0)
        {
            pre = trimmed[(dash + 1)..];
            trimmed = trimmed[..dash];

            if (pre.Length == 0)
            {
                return false;
            }
        }

        string[] parts = trimmed.Split('.');

        if (parts.Length is < 2 or > 4)
        {
            return false;
        }

        int[] numbers = new int[3];

        for (int index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            {
                return false;
            }

            if (index < 3)
            {
                numbers[index] = number;
            }
        }

        version = new AppVersion(numbers[0], numbers[1], numbers[2], pre);

        return true;
    }

    public int CompareTo(AppVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        int result = Major.CompareTo(other.Major);

        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);

        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);

        if (result != 0)
        {
            return result;
        }

        if (PreRelease.Length == 0 && other.PreRelease.Length == 0)
        {
            return 0;
        }

        if (PreRelease.Length == 0)
        {
            return 1;
        }

        if (other.PreRelease.Length == 0)
        {
            return -1;
        }

        return string.CompareOrdinal(PreRelease, other.PreRelease);
    }

    public override string ToString()
    {
        string core = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");

        return PreRelease.Length == 0 ? core : core + "-" + PreRelease;
    }

    private static AppVersion ReadCurrent()
    {
        Assembly assembly = Assembly.GetExecutingAssembly();

        string? text = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString(3);

        return TryParse(text, out AppVersion version) ? version : Zero;
    }
}
