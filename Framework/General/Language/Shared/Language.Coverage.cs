using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Resources;
using TY.Framework.UI.Text;

namespace TY.Framework.General.Language;

public sealed record LanguageCoverage(string Tag, int Translated, int Total)
{
    public int Percent => Total == 0 ? 100 : (int)Math.Round(Translated * 100d / Total, MidpointRounding.AwayFromZero);

    public bool IsComplete => Translated >= Total;
}

public static class LanguageCoverages
{
    private static readonly ConcurrentDictionary<string, LanguageCoverage> Measured = new(StringComparer.OrdinalIgnoreCase);

    private static readonly object MeasureGate = new();

    public static string NeutralTag { get; } =
        typeof(LanguageCoverage).Assembly.GetCustomAttribute<NeutralResourcesLanguageAttribute>()?.CultureName
        ?? LanguageCatalog.ChineseSimplified;

    public static LanguageCoverage Of(LanguageEntry entry)
    {
        if (Measured.TryGetValue(entry.Tag, out LanguageCoverage? known))
        {
            return known;
        }

        lock (MeasureGate)
        {
            if (Measured.TryGetValue(entry.Tag, out LanguageCoverage? cached))
            {
                return cached;
            }

            LanguageCoverage measured = Measure(entry);
            Measured[entry.Tag] = measured;

            return measured;
        }
    }

    public static LanguageCoverage? Known(LanguageEntry entry)
    {
        return Measured.TryGetValue(entry.Tag, out LanguageCoverage? measured) ? measured : null;
    }

    private static LanguageCoverage Measure(LanguageEntry entry)
    {
        CultureInfo culture = string.Equals(entry.Tag, NeutralTag, StringComparison.OrdinalIgnoreCase)
            ? CultureInfo.InvariantCulture
            : entry.Culture;

        int total = 0;
        int translated = 0;

        foreach (ResourceManager manager in TextResources.Tables())
        {
            IReadOnlyCollection<string> neutral = Keys(manager, CultureInfo.InvariantCulture);
            IReadOnlyCollection<string> target = Keys(manager, culture);

            total += neutral.Count;
            translated += neutral.Count(key => target.Contains(key));
        }

        return new LanguageCoverage(entry.Tag, translated, total);
    }

    private static IReadOnlyCollection<string> Keys(ResourceManager manager, CultureInfo culture)
    {
        ResourceSet? set = manager.GetResourceSet(culture, true, false);

        if (set is null)
        {
            return [];
        }

        return new HashSet<string>(
            set.Cast<DictionaryEntry>().Select(entry => (string)entry.Key),
            StringComparer.Ordinal);
    }
}
