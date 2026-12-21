using System;
using System.Windows.Media;

namespace TY.Framework.Appearance.Themes;

internal static class ThemeColorMath
{
    public static Color Parse(string color)
    {
        return (Color)ColorConverter.ConvertFromString(color)!;
    }

    public static string ToHex(Color color)
    {
        return $"#{color.A:X2}{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    public static double Lerp(double from, double to, double ratio)
    {
        return from + (to - from) * ratio;
    }

    public static double Luminance(Color color)
    {
        return (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255.0;
    }

    public static Color Blend(Color from, Color to, double ratio)
    {
        ratio = Math.Clamp(ratio, 0, 1);

        return Color.FromArgb(
            from.A,
            (byte)(from.R + (to.R - from.R) * ratio),
            (byte)(from.G + (to.G - from.G) * ratio),
            (byte)(from.B + (to.B - from.B) * ratio));
    }

    public static Color WithAlpha(Color color, double alpha)
    {
        return Color.FromArgb((byte)Math.Clamp(alpha, 0, 255), color.R, color.G, color.B);
    }

    public static Brush Freeze(Brush brush)
    {
        brush.Freeze();

        return brush;
    }

    public static Brush Solid(Color color)
    {
        return Freeze(new SolidColorBrush(color));
    }

    public static double Contrast(Color first, Color second)
    {
        double one = RelativeLuminance(first);
        double two = RelativeLuminance(second);

        return (Math.Max(one, two) + 0.05) / (Math.Min(one, two) + 0.05);
    }

    public static Color Legible(Color color, Color background, double target)
    {
        if (Contrast(color, background) >= target)
        {
            return color;
        }

        ToHsl(color, out double hue, out double saturation, out double lightness);

        double step = RelativeLuminance(color) < RelativeLuminance(background) ? -0.005 : 0.005;
        Color legible = color;

        while (Contrast(legible, background) < target && lightness > 0 && lightness < 1)
        {
            lightness = Math.Clamp(lightness + step, 0, 1);
            legible = ToRgb(hue, saturation, lightness);
        }

        return legible;
    }

    private static double RelativeLuminance(Color color)
    {
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static double Linear(byte channel)
    {
        double value = channel / 255.0;

        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    public static Color RotateHue(Color color, double degrees)
    {
        ToHsl(color, out double hue, out double saturation, out double lightness);

        hue = ((hue + degrees) % 360 + 360) % 360;

        return ToRgb(hue, saturation, lightness);
    }

    private static void ToHsl(Color color, out double hue, out double saturation, out double lightness)
    {
        double red = color.R / 255.0;
        double green = color.G / 255.0;
        double blue = color.B / 255.0;

        double max = Math.Max(red, Math.Max(green, blue));
        double min = Math.Min(red, Math.Min(green, blue));
        double delta = max - min;

        lightness = (max + min) / 2.0;

        if (delta == 0)
        {
            hue = 0;
            saturation = 0;

            return;
        }

        saturation = delta / (1 - Math.Abs(2 * lightness - 1));

        if (max == red)
        {
            hue = 60 * (((green - blue) / delta % 6 + 6) % 6);
        }
        else if (max == green)
        {
            hue = 60 * ((blue - red) / delta + 2);
        }
        else
        {
            hue = 60 * ((red - green) / delta + 4);
        }
    }

    private static Color ToRgb(double hue, double saturation, double lightness)
    {
        double chroma = (1 - Math.Abs(2 * lightness - 1)) * saturation;
        double second = chroma * (1 - Math.Abs(hue / 60 % 2 - 1));
        double match = lightness - chroma / 2;

        (double red, double green, double blue) = hue switch
        {
            < 60 => (chroma, second, 0d),
            < 120 => (second, chroma, 0d),
            < 180 => (0d, chroma, second),
            < 240 => (0d, second, chroma),
            < 300 => (second, 0d, chroma),
            _ => (chroma, 0d, second)
        };

        return Color.FromArgb(
            255,
            (byte)Math.Clamp((red + match) * 255, 0, 255),
            (byte)Math.Clamp((green + match) * 255, 0, 255),
            (byte)Math.Clamp((blue + match) * 255, 0, 255));
    }
}
