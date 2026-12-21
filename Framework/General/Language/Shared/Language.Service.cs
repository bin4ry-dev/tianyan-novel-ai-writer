using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Markup;
using Microsoft.Extensions.Logging;

namespace TY.Framework.General.Language;

public sealed class LanguageService
{
    private static bool _elementLanguageOverridden;

    private readonly LanguageOptionsStore _store;

    private readonly ILogger<LanguageService> _logger;

    public LanguageService(LanguageOptionsStore store, ILogger<LanguageService> logger)
    {
        _store = store;
        _logger = logger;
    }

    public string Stored => _store.Current.Tag;

    public RegionFormatSource StoredRegionFormat => _store.Current.RegionFormat;

    public LanguageEntry Effective { get; private set; } = LanguageCatalog.Fallback;

    public CultureInfo EffectiveFormats { get; private set; } = CultureInfo.CurrentCulture;

    public void ApplyStored()
    {
        CultureInfo systemFormats = CultureInfo.CurrentCulture;
        LanguageEntry entry = LanguageCatalog.Resolve(Stored);
        CultureInfo formats = StoredRegionFormat == RegionFormatSource.FollowSystem ? systemFormats : entry.Formats;

        CultureInfo.DefaultThreadCurrentCulture = formats;
        CultureInfo.DefaultThreadCurrentUICulture = entry.Culture;

        ApplyCulture(entry, formats);
        ApplyElementLanguage(entry);

        _logger.LogInformation(
            "应用界面语言 {Tag}，存储值 {Stored}，区域格式 {Formats}，系统显示语言 {Installed}",
            entry.Tag,
            string.IsNullOrEmpty(Stored) ? "跟随系统" : Stored,
            formats.Name,
            CultureInfo.InstalledUICulture.Name);
    }

    public void ApplyCulture(LanguageEntry entry)
    {
        ApplyCulture(entry, entry.Formats);
    }

    public void ApplyCulture(LanguageEntry entry, CultureInfo formats)
    {
        CultureInfo.CurrentCulture = formats;
        CultureInfo.CurrentUICulture = entry.Culture;

        Effective = entry;
        EffectiveFormats = formats;
    }

    public static void ApplyElementLanguage(LanguageEntry entry)
    {
        if (_elementLanguageOverridden)
        {
            return;
        }

        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(entry.Tag)));

        _elementLanguageOverridden = true;
    }

    public async Task SaveAsync(string tag, RegionFormatSource regionFormat)
    {
        await _store.SaveAsync(new LanguageOptions { Tag = tag, RegionFormat = regionFormat });

        _logger.LogInformation(
            "保存界面语言 {Tag}，区域格式 {RegionFormat}，重启后生效",
            string.IsNullOrEmpty(Stored) ? "跟随系统" : Stored,
            StoredRegionFormat);
    }

    public Task ResetAsync()
    {
        LanguageOptions defaults = new();

        return SaveAsync(defaults.Tag, defaults.RegionFormat);
    }
}
