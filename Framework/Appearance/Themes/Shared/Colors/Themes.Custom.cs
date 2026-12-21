using System;
using System.Windows.Media;

namespace TY.Framework.Appearance.Themes;

public static class ThemeColor
{
    public static bool IsValid(string? color)
    {
        if (string.IsNullOrWhiteSpace(color))
        {
            return false;
        }

        try
        {
            return ColorConverter.ConvertFromString(color) is Color;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string Normalize(string color)
    {
        Color parsed = (Color)ColorConverter.ConvertFromString(color)!;

        return $"#{parsed.A:X2}{parsed.R:X2}{parsed.G:X2}{parsed.B:X2}";
    }
}

public sealed class CustomPalette
{
    public const double AccentSoftLighten = 0.35;

    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string BaseId { get; set; } = ThemePalettes.LightId;

    public string Accent { get; set; } = string.Empty;

    public static CustomPalette Create(string name, string baseId, string accent)
    {
        return new CustomPalette
        {
            Id = "Custom-" + Guid.NewGuid().ToString("N")[..8],
            Name = name,
            BaseId = baseId,
            Accent = accent
        };
    }

    public ThemePalette ToPalette()
    {
        ThemePalette basePalette = ThemePalettes.Find(BaseId);

        PaletteColors source = basePalette.Source with
        {
            Accent = Accent,
            AccentSoft = ThemeGradients.Lighten(Accent, AccentSoftLighten)
        };

        return new ThemePalette(Id, Name, basePalette.IsDark, source);
    }
}
