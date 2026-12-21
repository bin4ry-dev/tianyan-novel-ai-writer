using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace TY.Framework.Appearance.Themes;

public sealed record PaletteColors(
    string Chrome,
    string ChromeBorder,
    string ChromeForeground,
    string ChromeHover,
    string ChromePressed,
    string Content,
    string Foreground,
    string Muted,
    string Accent,
    string AccentSoft,
    string Track,
    string Warn,
    string Ok,
    string Danger);

public sealed record ThemeSwatch(string Name, string Color);

public sealed record ThemePalette(string Id, string Name, bool IsDark, PaletteColors Source)
{
    public IReadOnlyDictionary<string, string> Colors { get; } = Build(Source);

    public IReadOnlyList<ThemeSwatch> CreateSwatches()
    {
        return ThemePalettes.PreviewKeys
            .Where(preview => Colors.ContainsKey(preview.Key))
            .Select(preview => new ThemeSwatch(preview.Name, Colors[preview.Key]))
            .ToList();
    }

    public ResourceDictionary CreateResources()
    {
        ResourceDictionary resources = new();

        foreach ((string key, string color) in Colors)
        {
            SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(color)!);
            brush.Freeze();

            resources[key] = brush;
        }

        ThemeGradients.Inject(resources, Source);
        ThemeFluentBrushes.Inject(resources, Source);

        return resources;
    }

    private static IReadOnlyDictionary<string, string> Build(PaletteColors source)
    {
        return new Dictionary<string, string>
        {
            ["ShellChromeBrush"] = source.Chrome,
            ["ShellChromeBorderBrush"] = source.ChromeBorder,
            ["ShellChromeForegroundBrush"] = source.ChromeForeground,
            ["ShellChromeHoverBrush"] = source.ChromeHover,
            ["ShellChromePressedBrush"] = source.ChromePressed,
            ["ShellContentBrush"] = source.Content,
            ["ShellForegroundBrush"] = source.Foreground,
            ["ShellMutedBrush"] = source.Muted,
            ["ShellAccentBrush"] = source.Accent,
            ["ShellDangerBrush"] = source.Danger,
            ["ShellOkBrush"] = source.Ok,
            ["WindowCloseHoverBrush"] = source.Danger,
            ["WindowCloseForegroundBrush"] = "#FFFFFFFF",
            ["IconPrimaryBrush"] = source.Accent,
            ["IconSecondaryBrush"] = source.AccentSoft,
            ["IconTrackBrush"] = source.Track,
            ["IconWarnBrush"] = source.Warn,
            ["IconOkBrush"] = source.Ok
        };
    }
}

public static class ThemePalettes
{
    public const string FollowSystemId = "System";

    public const string LightId = "Light";

    public const string DarkId = "Dark";

    public static IReadOnlyList<(string Key, string Name)> PreviewKeys { get; } =
    [
        ("ShellAccentBrush", ThemesText.SwatchAccent),
        ("ShellContentBrush", ThemesText.SwatchContent),
        ("ShellChromeBrush", ThemesText.SwatchChrome),
        ("ShellForegroundBrush", ThemesText.SwatchForeground),
        ("IconWarnBrush", ThemesText.SwatchWarn),
        ("IconOkBrush", ThemesText.SwatchOk)
    ];

    public static IReadOnlyList<ThemePalette> BuiltIn { get; } =
    [
        new ThemePalette(LightId, ThemesText.PaletteLight, false, new PaletteColors(
            Chrome: "#FFF1F5F9",
            ChromeBorder: "#FFE2E8F0",
            ChromeForeground: "#FF64748B",
            ChromeHover: "#FFE2E8F0",
            ChromePressed: "#FFCBD5E1",
            Content: "#FFFFFFFF",
            Foreground: "#FF1E293B",
            Muted: "#FF94A3B8",
            Accent: "#FF3B82F6",
            AccentSoft: "#FF93C5FD",
            Track: "#FFCBD5E1",
            Warn: "#FFF59E0B",
            Ok: "#FF10B981",
            Danger: "#FFEF4444")),

        new ThemePalette(DarkId, ThemesText.PaletteDark, true, new PaletteColors(
            Chrome: "#FF0F172A",
            ChromeBorder: "#FF334155",
            ChromeForeground: "#FF94A3B8",
            ChromeHover: "#FF334155",
            ChromePressed: "#FF475569",
            Content: "#FF1E293B",
            Foreground: "#FFF1F5F9",
            Muted: "#FF64748B",
            Accent: "#FF60A5FA",
            AccentSoft: "#FF3B82F6",
            Track: "#FF475569",
            Warn: "#FFFBBF24",
            Ok: "#FF34D399",
            Danger: "#FFF87171")),

        new ThemePalette("Sepia", ThemesText.PaletteSepia, false, new PaletteColors(
            Chrome: "#FFE8DCC8",
            ChromeBorder: "#FFD8CCBA",
            ChromeForeground: "#FF6B5744",
            ChromeHover: "#FFE2D5C2",
            ChromePressed: "#FFD8CCBA",
            Content: "#FFF5EDDC",
            Foreground: "#FF4A3728",
            Muted: "#FF998B78",
            Accent: "#FF8B6914",
            AccentSoft: "#FFC2A24A",
            Track: "#FFBEB0A0",
            Warn: "#FFC89030",
            Ok: "#FF6B8E5A",
            Danger: "#FFC0543C")),

        new ThemePalette("Violet", ThemesText.PaletteViolet, false, new PaletteColors(
            Chrome: "#FFF0E8F5",
            ChromeBorder: "#FFDCC8EC",
            ChromeForeground: "#FF5B3E8A",
            ChromeHover: "#FFE8D8F2",
            ChromePressed: "#FFDCC8EC",
            Content: "#FFF8F0FF",
            Foreground: "#FF2D1B4E",
            Muted: "#FF8B6DB8",
            Accent: "#FF7C3AED",
            AccentSoft: "#FFA78BFA",
            Track: "#FFB8A0D0",
            Warn: "#FFF59E0B",
            Ok: "#FF10B981",
            Danger: "#FFEF4444")),

        new ThemePalette("WarmOrange", ThemesText.PaletteWarmOrange, false, new PaletteColors(
            Chrome: "#FFFFF0E0",
            ChromeBorder: "#FFF5D8B8",
            ChromeForeground: "#FF8C6540",
            ChromeHover: "#FFFFEDD0",
            ChromePressed: "#FFF5D8B8",
            Content: "#FFFFF7E6",
            Foreground: "#FF5C3A18",
            Muted: "#FFB08060",
            Accent: "#FFE8780A",
            AccentSoft: "#FFF5A94D",
            Track: "#FFD4B8A0",
            Warn: "#FFFA8C16",
            Ok: "#FF52C41A",
            Danger: "#FFF5222D"))
    ];

    public static ThemePalette Find(string id)
    {
        return BuiltIn.FirstOrDefault(palette => palette.Id == id) ?? BuiltIn[0];
    }
}
