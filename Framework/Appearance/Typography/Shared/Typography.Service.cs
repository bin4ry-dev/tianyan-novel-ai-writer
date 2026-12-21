using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Controls;
using TY.Framework.UI.Text;

namespace TY.Framework.Appearance.Typography;

public sealed record FontChoice(string Name, string Value, FontFamily Preview);

public sealed class TypographyService
{
    private static IReadOnlyList<FontChoice>? _systemChoices;

    private readonly TypographyOptionsStore _store;

    private readonly ILogger<TypographyService> _logger;

    private ResourceDictionary? _applied;

    public TypographyService(TypographyOptionsStore store, ILogger<TypographyService> logger)
    {
        _store = store;
        _logger = logger;
    }

    public TypographyOptions Stored => _store.Current;

    public static IReadOnlyList<Choice<double>> Sizes { get; } =
    [
        .. Enumerable
            .Range((int)TypographyOptions.MinimumSize, (int)(TypographyOptions.MaximumSize - TypographyOptions.MinimumSize) + 1)
            .Select(size => new Choice<double>(TypographyText.SizeChoice(size), size))
    ];

    public static IReadOnlyList<Choice<double>> Scales { get; } =
    [
        .. Enumerable
            .Range(0, (int)Math.Round((TypographyOptions.MaximumScale - TypographyOptions.MinimumScale) * 20) + 1)
            .Select(step => TypographyOptions.MinimumScale + (step * 0.05))
            .Select(scale => new Choice<double>(TypographyText.ScaleChoice(scale), scale))
    ];

    public static IReadOnlyList<Choice<TypographyWeight>> AvailableWeights { get; } =
    [
        .. TypographyScale.Weights.Select(option => new Choice<TypographyWeight>(WeightName(option.Weight), option.Weight))
    ];

    private static string WeightName(TypographyWeight weight)
    {
        return weight switch
        {
            TypographyWeight.Medium => TypographyText.WeightMedium,
            TypographyWeight.SemiBold => TypographyText.WeightSemiBold,
            _ => TypographyText.WeightNormal
        };
    }

    public void ApplyStored()
    {
        Apply(_store.Current);
    }

    public void Apply(TypographyOptions options)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            return;
        }

        TypographyOptions normalized = options.Normalized();

        Merge(application.Resources.MergedDictionaries, normalized);

        _logger.LogInformation(
            "应用字体 {Family}，等宽 {Mono}，基准字号 {Size}，字重 {Weight}，缩放 {Scale}",
            string.IsNullOrWhiteSpace(normalized.Family) ? "系统默认" : normalized.Family,
            string.IsNullOrWhiteSpace(normalized.MonoFamily) ? "内置" : normalized.MonoFamily,
            normalized.Size,
            normalized.Weight,
            normalized.Scale);
    }

    public async Task SaveAsync(TypographyOptions options)
    {
        await _store.SaveAsync(options);

        Apply(_store.Current);
    }

    public Task ResetAsync()
    {
        return SaveAsync(new TypographyOptions());
    }

    public void Merge(Collection<ResourceDictionary> merged, TypographyOptions options)
    {
        ResourceDictionary built = TypographyScale.CreateResources(options);

        if (_applied is null)
        {
            merged.Add(built);
        }
        else
        {
            merged[merged.IndexOf(_applied)] = built;
        }

        _applied = built;
    }

    public static IReadOnlyList<FontChoice> AvailableFamilies()
    {
        return
        [
            new FontChoice(FormText.FollowSystem, TypographyOptions.SystemFamily, TypographyScale.Resolve(TypographyOptions.SystemFamily)),
            .. SystemChoices()
        ];
    }

    public static IReadOnlyList<FontChoice> AvailableMonoFamilies()
    {
        return
        [
            new FontChoice(TypographyText.MonoBuiltIn, TypographyOptions.BuiltInMonoFamily, TypographyScale.ResolveMono(TypographyOptions.BuiltInMonoFamily)),
            .. SystemChoices()
        ];
    }

    private static IReadOnlyList<FontChoice> SystemChoices()
    {
        return _systemChoices ??= EnumerateSystemChoices();
    }

    private static IReadOnlyList<FontChoice> EnumerateSystemChoices()
    {
        XmlLanguage language = XmlLanguage.GetLanguage(CultureInfo.CurrentUICulture.IetfLanguageTag);

        return
        [
            .. Fonts.SystemFontFamilies
                .Select(family => DisplayName(family, language))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.CurrentCulture)
                .Select(name => new FontChoice(name, name, new FontFamily(name)))
        ];
    }

    private static string DisplayName(FontFamily family, XmlLanguage language)
    {
        return family.FamilyNames.TryGetValue(language, out string? localized)
            ? localized
            : family.Source;
    }
}
