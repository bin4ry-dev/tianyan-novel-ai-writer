using System;
using System.Windows;
using System.Windows.Media;

namespace TY.Framework.Appearance.Themes;

public static class ThemeGradients
{
    public const string BackgroundKey = "ShellBackgroundGradientBrush";

    public const string ContentGlassKey = "ShellContentGlassBrush";

    public const string PanelGlassKey = "ShellPanelGlassBrush";

    public const string GlassBorderKey = "ShellGlassBorderBrush";

    public const string PopupKey = "ShellPopupBrush";

    public const string FieldKey = "ShellFieldBrush";

    public const string FieldHoverKey = "ShellFieldHoverBrush";

    public const string FieldPressedKey = "ShellFieldPressedBrush";

    public const string SelectionKey = "ShellSelectionBrush";

    public const string SelectionHoverKey = "ShellSelectionHoverBrush";

    public const string SelectionBorderKey = "ShellSelectionBorderBrush";

    public const string FieldBorderKey = "ShellFieldBorderBrush";

    public const string WarnTextKey = "ShellWarnTextBrush";

    public const string DangerTextKey = "ShellDangerTextBrush";

    private const double TextContrast = 4.8;

    private const double HueSpread = 30;

    private const double DarkMix = 0.26;

    private const double LightMix = 0.18;

    private const double StartMixBoost = 1.20;

    private const double CenterMixDamp = 0.90;

    private const double EndMixBoost = 1.25;

    private const double AccentTint = 0.05;

    private const double ContentGlassDarkAlpha = 80;

    private const double ContentGlassLightAlpha = 51;

    private const double PanelGlassDarkAlpha = 110;

    private const double PanelGlassLightAlpha = 77;

    private const double BorderGlassDarkAlpha = 60;

    private const double BorderGlassLightAlpha = 40;

    private const double SelectionDarkAlpha = 74;

    private const double SelectionLightAlpha = 46;

    private const double SelectionHoverDarkAlpha = 38;

    private const double SelectionHoverLightAlpha = 24;

    private const double BubbleBorderDarkAlpha = 170;

    private const double BubbleBorderLightAlpha = 150;

    private const double BubbleBorderDeepen = 0.30;

    private const double FieldDarkAlpha = 80;

    private const double FieldLightAlpha = 51;

    private const double FieldHoverDarkAlpha = 100;

    private const double FieldHoverLightAlpha = 68;

    private const double FieldPressedDarkAlpha = 120;

    private const double FieldPressedLightAlpha = 85;

    private const double FieldHoverAccentMix = 0.35;

    private const double FieldPressedAccentMix = 0.55;

    public static void Inject(ResourceDictionary target, PaletteColors source)
    {
        Color chrome = ThemeColorMath.Parse(source.Chrome);
        Color content = ThemeColorMath.Parse(source.Content);
        Color accent = ThemeColorMath.Parse(source.Accent);
        double luminance = ThemeColorMath.Luminance(chrome);

        Color surface = ThemeColorMath.Blend(content, accent, AccentTint);
        double contentAlpha = ThemeColorMath.Lerp(ContentGlassDarkAlpha, ContentGlassLightAlpha, luminance);
        double panelAlpha = ThemeColorMath.Lerp(PanelGlassDarkAlpha, PanelGlassLightAlpha, luminance);
        double fieldAlpha = ThemeColorMath.Lerp(FieldDarkAlpha, FieldLightAlpha, luminance);

        target[BackgroundKey] = CreateBackground(chrome, accent, luminance);
        target[ContentGlassKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(surface, contentAlpha));
        target[PanelGlassKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(surface, panelAlpha));

        target[FieldKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(surface, fieldAlpha));

        target[FieldHoverKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            ThemeColorMath.Blend(surface, accent, FieldHoverAccentMix),
            ThemeColorMath.Lerp(FieldHoverDarkAlpha, FieldHoverLightAlpha, luminance)));

        target[FieldPressedKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            ThemeColorMath.Blend(surface, accent, FieldPressedAccentMix),
            ThemeColorMath.Lerp(FieldPressedDarkAlpha, FieldPressedLightAlpha, luminance)));

        target[PopupKey] = ThemeColorMath.Solid(Flatten(
            CenterColor(chrome, accent, luminance),
            surface,
            contentAlpha,
            panelAlpha,
            fieldAlpha));

        target[GlassBorderKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            accent,
            ThemeColorMath.Lerp(BorderGlassDarkAlpha, BorderGlassLightAlpha, luminance)));

        target[SelectionKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            accent,
            ThemeColorMath.Lerp(SelectionDarkAlpha, SelectionLightAlpha, luminance)));

        target[SelectionHoverKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            accent,
            ThemeColorMath.Lerp(SelectionHoverDarkAlpha, SelectionHoverLightAlpha, luminance)));

        Color edge = luminance > 0.5 ? Colors.Black : Colors.White;
        double bubbleBorderAlpha = ThemeColorMath.Lerp(BubbleBorderDarkAlpha, BubbleBorderLightAlpha, luminance);

        target[SelectionBorderKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            ThemeColorMath.Blend(accent, edge, BubbleBorderDeepen),
            bubbleBorderAlpha));

        target[FieldBorderKey] = ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
            ThemeColorMath.Blend(surface, edge, BubbleBorderDeepen),
            bubbleBorderAlpha));

        Color corner = EndColor(chrome, accent, luminance);

        target[WarnTextKey] = ThemeColorMath.Solid(
            ThemeColorMath.Legible(ThemeColorMath.Parse(source.Warn), corner, TextContrast));
        target[DangerTextKey] = ThemeColorMath.Solid(
            ThemeColorMath.Legible(ThemeColorMath.Parse(source.Danger), corner, TextContrast));
    }

    public static Brush CreateBackground(PaletteColors source)
    {
        Color chrome = ThemeColorMath.Parse(source.Chrome);

        return CreateBackground(chrome, ThemeColorMath.Parse(source.Accent), ThemeColorMath.Luminance(chrome));
    }

    public static string Lighten(string color, double ratio)
    {
        Color parsed = ThemeColorMath.Parse(color);

        return ThemeColorMath.ToHex(ThemeColorMath.Blend(parsed, Colors.White, Math.Clamp(ratio, 0, 1)));
    }

    private static Brush CreateBackground(Color chrome, Color accent, double luminance)
    {
        LinearGradientBrush brush = new()
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1)
        };

        double mix = ThemeColorMath.Lerp(DarkMix, LightMix, luminance);

        Color start = ThemeColorMath.Blend(chrome, ThemeColorMath.RotateHue(accent, HueSpread), mix * StartMixBoost);

        brush.GradientStops.Add(new GradientStop(start, 0.00));
        brush.GradientStops.Add(new GradientStop(CenterColor(chrome, accent, luminance), 0.50));
        brush.GradientStops.Add(new GradientStop(EndColor(chrome, accent, luminance), 1.00));

        return ThemeColorMath.Freeze(brush);
    }

    private static Color EndColor(Color chrome, Color accent, double luminance)
    {
        double mix = ThemeColorMath.Lerp(DarkMix, LightMix, luminance);

        return ThemeColorMath.Blend(chrome, ThemeColorMath.RotateHue(accent, -HueSpread), mix * EndMixBoost);
    }

    private static Color CenterColor(Color chrome, Color accent, double luminance)
    {
        double mix = ThemeColorMath.Lerp(DarkMix, LightMix, luminance);

        return ThemeColorMath.Blend(chrome, accent, mix * CenterMixDamp);
    }

    private static Color Flatten(
        Color background,
        Color surface,
        double contentAlpha,
        double panelAlpha,
        double fieldAlpha)
    {
        Color flattened = ThemeColorMath.Blend(background, surface, contentAlpha / 255);
        flattened = ThemeColorMath.Blend(flattened, surface, panelAlpha / 255);

        return ThemeColorMath.Blend(flattened, surface, fieldAlpha / 255);
    }
}
