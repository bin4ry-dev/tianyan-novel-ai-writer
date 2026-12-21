using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TY.Framework.Appearance.Typography;

public sealed record TypographyStep(string Key, double Offset);

public sealed record TypographyWeightOption(TypographyWeight Weight, FontWeight Value);

public static class TypographyScale
{
    public const string FamilyKey = "AppFontFamily";

    public const string MonoFamilyKey = "AppFontFamilyMono";

    public const string MonoFamily = "Consolas, Cascadia Mono, Courier New";

    public const string DefaultFamily = "Microsoft YaHei UI, Microsoft YaHei";

    public const string BaseKey = "AppFontSize";

    public const string WeightKey = "AppFontWeight";

    public const string ScaleKey = "AppScale";

    public const string LineHeightKey = "AppLineHeight";

    public const double LineHeightRatio = 1.65;

    public static IReadOnlyList<TypographyStep> Steps { get; } =
    [
        new TypographyStep("AppFontSizeSmall", -2),
        new TypographyStep("AppFontSizeCompact", -1),
        new TypographyStep(BaseKey, 0),
        new TypographyStep("AppFontSizeHeading", 2),
        new TypographyStep("AppFontSizeLarge", 4),
        new TypographyStep("AppFontSizeTitle", 7),
        new TypographyStep("AppFontSizeBrand", 21)
    ];

    public static IReadOnlyList<TypographyWeightOption> Weights { get; } =
    [
        new TypographyWeightOption(TypographyWeight.Normal, FontWeights.Normal),
        new TypographyWeightOption(TypographyWeight.Medium, FontWeights.Medium),
        new TypographyWeightOption(TypographyWeight.SemiBold, FontWeights.SemiBold)
    ];

    private static readonly FrozenDictionary<TypographyWeight, FontWeight> WeightValues =
        Weights.ToFrozenDictionary(option => option.Weight, option => option.Value);

    public static FontFamily Resolve(string family)
    {
        return string.IsNullOrWhiteSpace(family)
            ? new FontFamily(DefaultFamily)
            : new FontFamily(family);
    }

    public static FontFamily ResolveMono(string family)
    {
        return string.IsNullOrWhiteSpace(family)
            ? new FontFamily(MonoFamily)
            : new FontFamily(family);
    }

    public static FontWeight ResolveWeight(TypographyWeight weight)
    {
        return WeightValues.TryGetValue(weight, out FontWeight value) ? value : FontWeights.Normal;
    }

    public static ResourceDictionary CreateResources(TypographyOptions options)
    {
        ResourceDictionary created = [];

        foreach (TypographyStep step in Steps)
        {
            created[step.Key] = options.Size + step.Offset;
        }

        created[FamilyKey] = Resolve(options.Family);
        created[MonoFamilyKey] = ResolveMono(options.MonoFamily);
        created[WeightKey] = ResolveWeight(options.Weight);
        created[ScaleKey] = options.Scale;
        created[LineHeightKey] = Math.Round(options.Size * LineHeightRatio, 1);

        return created;
    }
}
