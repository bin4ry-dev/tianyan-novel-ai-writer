using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace TY.Framework.Appearance.Themes;

public sealed class ThemeService
{
    private const string PersonalizeKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string LightThemeValue = "AppsUseLightTheme";

    private static readonly Uri FluentLight = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Light.xaml");

    private static readonly Uri FluentDark = new("pack://application:,,,/PresentationFramework.Fluent;component/Themes/Fluent.Dark.xaml");

    private readonly ThemeOptionsStore _store;

    private readonly ILogger<ThemeService> _logger;

    private ResourceDictionary? _lightBase;

    private ResourceDictionary? _darkBase;

    private List<ThemePalette> _available;

    private ResourceDictionary? _palette;

    private ResourceDictionary? _base;

    private bool _watchingSystem;

    public ThemeService(ThemeOptionsStore store, ILogger<ThemeService> logger)
    {
        _store = store;
        _logger = logger;

        _available = BuildAvailable(store.Current.Custom);
    }

    public IReadOnlyList<ThemePalette> Available => _available;

    public IReadOnlyList<CustomPalette> Custom => _store.Current.Custom;

    public string Stored => _store.Current.ThemeId;

    public string Selected { get; private set; } = ThemeOptions.DefaultThemeId;

    public ThemePalette Effective { get; private set; } = ThemePalettes.Find(ThemePalettes.LightId);

    public event EventHandler? Applied;

    public static bool IsSystemDark()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);

        return key?.GetValue(LightThemeValue) is int useLight && useLight == 0;
    }

    public ThemePalette Resolve(string themeId)
    {
        if (themeId != ThemePalettes.FollowSystemId)
        {
            return FindAvailable(themeId);
        }

        return FindAvailable(IsSystemDark() ? ThemePalettes.DarkId : ThemePalettes.LightId);
    }

    public void ApplyStored()
    {
        Apply(Stored);
    }

    public void Apply(string themeId)
    {
        string resolved = Normalize(themeId);

        if (resolved != themeId)
        {
            _logger.LogWarning("色板 {Requested} 已不存在，回退到 {Fallback}", themeId, resolved);
        }

        Selected = resolved;
        Effective = Resolve(resolved);

        SwapPalette(Effective);
        WatchSystemIfNeeded();

        _logger.LogInformation("应用色板 {Palette}，选择项 {Selected}", Effective.Name, resolved);

        Applied?.Invoke(this, EventArgs.Empty);
    }

    private string Normalize(string themeId)
    {
        if (themeId == ThemePalettes.FollowSystemId || _available.Any(palette => palette.Id == themeId))
        {
            return themeId;
        }

        return ThemeOptions.DefaultThemeId;
    }

    public async Task SaveAsync(string themeId)
    {
        await PersistAsync(themeId, Custom);
    }

    public async Task ResetAsync()
    {
        await PersistAsync(ThemeOptions.DefaultThemeId, Custom);

        Apply(ThemeOptions.DefaultThemeId);
    }

    public async Task<CustomPalette> AddCustomAsync(string name, string baseId, string accent)
    {
        CustomPalette created = CustomPalette.Create(name, baseId, accent);

        await PersistAsync(Stored, [.. Custom, created]);

        _available = BuildAvailable(Custom);

        _logger.LogInformation("新增自定义色板 {Name}，基底 {BaseId}，强调色 {Accent}", name, baseId, accent);

        return created;
    }

    public async Task RemoveCustomAsync(string id)
    {
        string stored = Stored == id ? ThemeOptions.DefaultThemeId : Stored;

        await PersistAsync(stored, [.. Custom.Where(item => item.Id != id)]);

        _available = BuildAvailable(Custom);

        if (Selected == id)
        {
            Apply(ThemeOptions.DefaultThemeId);
        }
    }

    private Task PersistAsync(string themeId, IReadOnlyList<CustomPalette> custom)
    {
        return _store.SaveAsync(new ThemeOptions
        {
            ThemeId = themeId,
            Custom = [.. custom]
        });
    }

    private static List<ThemePalette> BuildAvailable(IReadOnlyList<CustomPalette> custom)
    {
        return [.. ThemePalettes.BuiltIn, .. custom.Select(item => item.ToPalette())];
    }

    private ThemePalette FindAvailable(string id)
    {
        return _available.FirstOrDefault(palette => palette.Id == id) ?? _available[0];
    }

    private void WatchSystemIfNeeded()
    {
        bool wanted = Selected == ThemePalettes.FollowSystemId;

        if (wanted == _watchingSystem)
        {
            return;
        }

        if (wanted)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }
        else
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        _watchingSystem = wanted;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General || Selected != ThemePalettes.FollowSystemId)
        {
            return;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;

        if (dispatcher is null || dispatcher.CheckAccess())
        {
            ReactToSystemTheme();

            return;
        }

        dispatcher.BeginInvoke(ReactToSystemTheme);
    }

    private void ReactToSystemTheme()
    {
        if (Selected != ThemePalettes.FollowSystemId)
        {
            return;
        }

        ThemePalette current = Resolve(ThemePalettes.FollowSystemId);

        if (current.Id == Effective.Id)
        {
            return;
        }

        Effective = current;
        SwapPalette(Effective);

        Applied?.Invoke(this, EventArgs.Empty);
    }

    private void SwapPalette(ThemePalette palette)
    {
        Application? application = Application.Current;

        if (application is null)
        {
            return;
        }

        Merge(application.Resources.MergedDictionaries, palette);
    }

    public void Merge(Collection<ResourceDictionary> merged, ThemePalette palette)
    {
        ResourceDictionary wanted = palette.IsDark ? DarkBase() : LightBase();

        if (!ReferenceEquals(_base, wanted))
        {
            int seat = Seat(merged, _base);

            if (seat < 0)
            {
                merged.Insert(0, wanted);
            }
            else
            {
                merged[seat] = wanted;
            }

            _base = wanted;
        }

        ResourceDictionary built = palette.CreateResources();
        DropInvisibleOverrides(built, wanted);

        int taken = Seat(merged, _palette);

        if (taken < 0)
        {
            merged.Insert(Seat(merged, _base) + 1, built);
        }
        else
        {
            merged[taken] = built;
        }

        _palette = built;
    }

    private static int Seat(Collection<ResourceDictionary> merged, ResourceDictionary? wanted)
    {
        if (wanted is null)
        {
            return -1;
        }

        int direct = merged.IndexOf(wanted);

        if (direct >= 0 || wanted.Source is null)
        {
            return direct;
        }

        for (int index = 0; index < merged.Count; index++)
        {
            if (merged[index].Source == wanted.Source)
            {
                return index;
            }
        }

        return -1;
    }

    public static void DropInvisibleOverrides(ResourceDictionary built, ResourceDictionary fluent)
    {
        List<string> invisible = [];

        foreach (string key in built.Keys.OfType<string>())
        {
            if (fluent[key] is SolidColorBrush original && original.Color.A == 0)
            {
                invisible.Add(key);
            }
        }

        foreach (string key in invisible)
        {
            built.Remove(key);
        }
    }

    private ResourceDictionary LightBase()
    {
        return _lightBase ??= new ResourceDictionary { Source = FluentLight };
    }

    private ResourceDictionary DarkBase()
    {
        return _darkBase ??= new ResourceDictionary { Source = FluentDark };
    }
}
