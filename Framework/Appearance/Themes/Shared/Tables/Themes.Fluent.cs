using System.Windows;
using System.Windows.Media;

namespace TY.Framework.Appearance.Themes;

public sealed record ThemeRoles(
    Brush Text,
    Brush Hint,
    Brush Inverse,
    Brush Line,
    Brush StrongLine,
    Brush GlassLine,
    Brush Accent,
    Brush AccentHover,
    Brush AccentPressed,
    Brush OnAccent,
    Brush Field,
    Brush FieldHover,
    Brush FieldPressed,
    Brush Region,
    Brush Panel,
    Brush Popup,
    Brush Selection,
    Brush SelectionHover,
    Brush Track,
    Brush Thumb,
    Brush Scrim);

public static class ThemeFluentBrushes
{
    public const string InputBackgroundKey = "TextControlBackground";

    public const string DropDownBackgroundKey = "ComboBoxDropDownBackground";

    private const double ThumbAlpha = 150;

    private const double TrackAlpha = 46;

    private const double ScrimDarkAlpha = 150;

    private const double ScrimLightAlpha = 110;

    private const double AccentLift = 0.12;

    public static void Inject(ResourceDictionary target, PaletteColors source)
    {
        ThemeRoles roles = Resolve(target, source);

        InjectFoundation(target, roles);
        ThemeControlBrushes.Inject(target, roles);
    }

    public static ThemeRoles Resolve(ResourceDictionary target, PaletteColors source)
    {
        Color accent = ThemeColorMath.Parse(source.Accent);
        Color chrome = ThemeColorMath.Parse(source.Chrome);
        double luminance = ThemeColorMath.Luminance(chrome);

        return new ThemeRoles(
            Text: ThemeColorMath.Solid(ThemeColorMath.Parse(source.Foreground)),
            Hint: ThemeColorMath.Solid(ThemeColorMath.Parse(source.Muted)),
            Inverse: ThemeColorMath.Solid(ThemeColorMath.Parse(source.Content)),
            Line: ThemeColorMath.Solid(ThemeColorMath.Parse(source.ChromeBorder)),
            StrongLine: ThemeColorMath.Solid(ThemeColorMath.Parse(source.Muted)),
            GlassLine: (Brush)target[ThemeGradients.GlassBorderKey],
            Accent: ThemeColorMath.Solid(accent),
            AccentHover: ThemeColorMath.Solid(ThemeColorMath.Blend(accent, Colors.White, AccentLift)),
            AccentPressed: ThemeColorMath.Solid(ThemeColorMath.Blend(accent, Colors.Black, AccentLift)),
            OnAccent: ThemeColorMath.Solid(Colors.White),
            Field: (Brush)target[ThemeGradients.FieldKey],
            FieldHover: (Brush)target[ThemeGradients.FieldHoverKey],
            FieldPressed: (Brush)target[ThemeGradients.FieldPressedKey],
            Region: (Brush)target[ThemeGradients.ContentGlassKey],
            Panel: (Brush)target[ThemeGradients.PanelGlassKey],
            Popup: (Brush)target[ThemeGradients.PopupKey],
            Selection: (Brush)target[ThemeGradients.SelectionKey],
            SelectionHover: (Brush)target[ThemeGradients.SelectionHoverKey],
            Track: ThemeColorMath.Solid(ThemeColorMath.WithAlpha(ThemeColorMath.Parse(source.Track), TrackAlpha)),
            Thumb: ThemeColorMath.Solid(ThemeColorMath.WithAlpha(ThemeColorMath.Parse(source.Muted), ThumbAlpha)),
            Scrim: ThemeColorMath.Solid(ThemeColorMath.WithAlpha(
                Colors.Black,
                ThemeColorMath.Lerp(ScrimDarkAlpha, ScrimLightAlpha, luminance))));
    }

    public static void Set(ResourceDictionary target, Brush brush, params string[] keys)
    {
        foreach (string key in keys)
        {
            target[key] = brush;
        }
    }

    private static void InjectFoundation(ResourceDictionary target, ThemeRoles roles)
    {
        Set(target, roles.Text,
            "TextFillColorPrimaryBrush");

        Set(target, roles.Hint,
            "TextFillColorSecondaryBrush",
            "TextFillColorTertiaryBrush",
            "TextFillColorDisabledBrush",
            "TextOnAccentFillColorDisabledBrush",
            "AccentTextFillColorDisabledBrush");

        Set(target, roles.Inverse,
            "TextFillColorInverseBrush",
            "FocusStrokeColorInnerBrush");

        Set(target, roles.OnAccent,
            "TextOnAccentFillColorPrimaryBrush",
            "TextOnAccentFillColorSecondaryBrush",
            "TextOnAccentFillColorSelectedTextBrush");

        Set(target, roles.Accent,
            "AccentTextFillColorPrimaryBrush",
            "AccentTextFillColorSecondaryBrush",
            "AccentTextFillColorTertiaryBrush",
            "AccentFillColorDefaultBrush",
            "ControlStrokeColorOnAccentDefaultBrush",
            "ControlStrokeColorOnAccentSecondaryBrush",
            "ControlStrokeColorOnAccentTertiaryBrush",
            "FocusStrokeColorOuterBrush");

        Set(target, roles.AccentHover,
            "AccentFillColorSecondaryBrush");

        Set(target, roles.AccentPressed,
            "AccentFillColorTertiaryBrush");

        Set(target, roles.Selection,
            "AccentFillColorSelectedTextBackgroundBrush",
            "SubtleFillColorTertiaryBrush");

        Set(target, roles.SelectionHover,
            "SubtleFillColorSecondaryBrush");

        Set(target, roles.Panel,
            "AccentFillColorDisabledBrush",
            "ControlFillColorDisabledBrush",
            "ControlAltFillColorDisabledBrush",
            "CardBackgroundFillColorDefaultBrush",
            "LayerFillColorDefaultBrush",
            "LayerOnMicaBaseAltFillColorDefaultBrush",
            "LayerOnMicaBaseAltFillColorSecondaryBrush",
            "LayerOnMicaBaseAltFillColorTertiaryBrush");

        Set(target, roles.Region,
            "CardBackgroundFillColorSecondaryBrush",
            "LayerFillColorAltBrush",
            "LayerOnAcrylicFillColorDefaultBrush");

        Set(target, roles.Field,
            "ControlFillColorDefaultBrush");

        Set(target, roles.FieldHover,
            "ControlFillColorSecondaryBrush",
            "ControlFillColorInputActiveBrush");

        Set(target, roles.FieldPressed,
            "ControlFillColorTertiaryBrush");

        Set(target, roles.Popup,
            "ControlSolidFillColorDefaultBrush",
            "SolidBackgroundFillColorBaseBrush",
            "SolidBackgroundFillColorBaseAltBrush",
            "SolidBackgroundFillColorSecondaryBrush",
            "SolidBackgroundFillColorTertiaryBrush",
            "SolidBackgroundFillColorQuarternaryBrush");

        Set(target, roles.Line,
            "ControlStrokeColorSecondaryBrush",
            "ControlStrokeColorOnAccentDisabledBrush",
            "ControlStrongStrokeColorDisabledBrush",
            "DividerStrokeColorDefaultBrush",
            "SurfaceStrokeColorDefaultBrush",
            "SurfaceStrokeColorFlyoutBrush",
            "CardStrokeColorDefaultSolidBrush");

        Set(target, roles.GlassLine,
            "ControlStrokeColorDefaultBrush",
            "CardStrokeColorDefaultBrush");

        Set(target, roles.StrongLine,
            "ControlStrongStrokeColorDefaultBrush",
            "ControlStrongFillColorDefaultBrush",
            "ControlStrongFillColorDisabledBrush");

        Set(target, roles.SelectionHover,
            "ControlAltFillColorSecondaryBrush");

        Set(target, roles.Selection,
            "ControlAltFillColorTertiaryBrush",
            "ControlAltFillColorQuarternaryBrush",
            "LayerOnAccentAcrylicFillColorDefaultBrush");

        Set(target, roles.Scrim,
            "SmokeFillColorDefaultBrush");
    }
}
