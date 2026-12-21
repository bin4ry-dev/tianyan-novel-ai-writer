using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notification.Core;
using Serilog.Core;
using Serilog.Events;
using global::TY.Bootstrap;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.Common.Contracts;
using global::TY.Framework.Common.Helpers.Secrets;
using global::TY.Framework.Common.Helpers.Storage;
using global::TY.Framework.Data.Backup;
using global::TY.Framework.General.Language;
using global::TY.Framework.General.Notifications;
using global::TY.Framework.General.Windowing;
using global::TY.Framework.Platform.Logging;
using global::TY.Framework.Platform.Network;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using global::TY.Tests.Framework.Common;
using global::TY.Tests.Framework.Common.Contracts;
using global::TY.Tests.Framework.General.Notifications;
using global::TY.Tests.Framework.General.Windowing;
using Xunit;

namespace TY.Tests.Framework.Data.Defaults;

public class SettingsDefaultsTests : IDisposable
{
    private readonly string _root;

    private readonly StoragePathHelper _paths;

    public SettingsDefaultsTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "天衍测试-" + Guid.NewGuid().ToString("N"));
        _paths = new StoragePathHelper(_root, true);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }

        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task ThemeSelectionGoesBackToLightAndCustomPalettesSurvive()
    {
        ThemeOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new ThemeOptions
        {
            ThemeId = "Sepia",
            Custom = [CustomPalette.Create("我的板", ThemePalettes.LightId, "#FF3366")]
        });

        ThemeService service = new(store, NullLogger<ThemeService>.Instance);

        await service.ResetAsync();

        ThemeOptions stored = new ThemeOptionsStore(_paths, new JsonStore()).Current;

        Assert.Equal(ThemeOptions.DefaultThemeId, stored.ThemeId);
        Assert.Single(stored.Custom);
    }

    [Fact]
    public async Task TypographyGoesBackToDefaults()
    {
        TypographyOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new TypographyOptions
        {
            Family = "Consolas",
            MonoFamily = "Courier New",
            Size = 20,
            Weight = TypographyWeight.SemiBold,
            Scale = 1.5
        });

        await new TypographyService(store, NullLogger<TypographyService>.Instance).ResetAsync();

        TypographyOptions stored = new TypographyOptionsStore(_paths, new JsonStore()).Current;
        TypographyOptions defaults = new();

        Assert.Equal(defaults.Family, stored.Family);
        Assert.Equal(defaults.MonoFamily, stored.MonoFamily);
        Assert.Equal(defaults.Size, stored.Size);
        Assert.Equal(defaults.Weight, stored.Weight);
        Assert.Equal(defaults.Scale, stored.Scale);
    }

    [Fact]
    public async Task WindowingGoesBackToDefaultsAndTurnsOffLaunchAtLogin()
    {
        WindowingOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new WindowingOptions
        {
            ShowTrayIcon = false,
            HideOnMinimize = true,
            RememberPlacement = false
        });

        RecordingStartupEntry startup = new() { IsEnabled = true };

        WindowingService service = new(store, startup, new RecordingTray(), NullLogger<WindowingService>.Instance);

        await service.ResetAsync();

        WindowingOptions stored = new WindowingOptionsStore(_paths, new JsonStore()).Current;
        WindowingOptions defaults = new();

        Assert.Equal(defaults.ShowTrayIcon, stored.ShowTrayIcon);
        Assert.Equal(defaults.HideOnMinimize, stored.HideOnMinimize);
        Assert.Equal(defaults.RememberPlacement, stored.RememberPlacement);
        Assert.Equal(defaults.StartupState, stored.StartupState);
        Assert.Equal(defaults.CloseAction, stored.CloseAction);

        Assert.Equal([false], startup.Requested);
        Assert.False(startup.IsEnabled);
    }

    [Fact]
    public async Task LanguageGoesBackToFollowSystem()
    {
        LanguageOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new LanguageOptions { Tag = "en", RegionFormat = RegionFormatSource.FollowSystem });

        await new LanguageService(store, NullLogger<LanguageService>.Instance).ResetAsync();

        LanguageOptions stored = new LanguageOptionsStore(_paths, new JsonStore()).Current;

        Assert.Equal(LanguageCatalog.FollowSystemTag, stored.Tag);
        Assert.Equal(RegionFormatSource.FollowLanguage, stored.RegionFormat);
    }

    [Fact]
    public async Task NotificationsGoBackToDefaults()
    {
        NotificationOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new NotificationOptions
        {
            Enabled = false,
            Sound = false,
            DurationSeconds = 30,
            VisibleCount = 7,
            QuietHours = true
        });

        NotificationHistory history = new(_paths, new JsonStore(), NullLogger<NotificationHistory>.Instance);
        NotificationConfiguration configuration = new();

        NotificationService service = new(
            new RecordingNotifications(),
            configuration,
            store,
            history,
            new RecordingTray(),
            new FixedClock());

        await service.ResetAsync();

        NotificationOptions stored = new NotificationOptionsStore(_paths, new JsonStore()).Current;
        NotificationOptions defaults = new();

        Assert.Equal(defaults.Enabled, stored.Enabled);
        Assert.Equal(defaults.Sound, stored.Sound);
        Assert.Equal(defaults.DurationSeconds, stored.DurationSeconds);
        Assert.Equal(defaults.VisibleCount, stored.VisibleCount);
        Assert.Equal(defaults.QuietHours, stored.QuietHours);
    }

    [Fact]
    public async Task BackupRetentionGoesBackToDefault()
    {
        BackupOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new BackupOptions { RetainedCount = 50 });

        await store.ResetAsync();

        Assert.Equal(
            BackupOptions.DefaultRetainedCount,
            new BackupOptionsStore(_paths, new JsonStore()).Current.RetainedCount);
    }

    [Fact]
    public async Task LoggingGoesBackToDefaultsAndMovesTheRunningLevel()
    {
        LogOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new LogOptions
        {
            Level = "Error",
            RetainedDays = 30,
            CrashPrompt = false,
            ModuleLevels = [new ModuleLevel { Prefix = "TY.Services", Level = "Debug" }]
        });

        LoggingLevelSwitch levelSwitch = new() { MinimumLevel = LogEventLevel.Fatal };

        await LogBootstrapper.ResetAsync(store, levelSwitch);

        LogOptions stored = new LogOptionsStore(_paths, new JsonStore()).Current;

        Assert.Equal(LogOptions.DefaultLevel, stored.Level);
        Assert.Equal(LogOptions.DefaultRetainedDays, stored.RetainedDays);
        Assert.True(stored.CrashPrompt);
        Assert.Empty(stored.ModuleLevels);
        Assert.Equal(LogBootstrapper.ResolveLevel(LogOptions.DefaultLevel), levelSwitch.MinimumLevel);
    }

    [Fact]
    public async Task NetworkGoesBackToDefaultsAndClearsTheStoredPassword()
    {
        NetworkOptionsStore store = new(_paths, new JsonStore());

        await store.SaveAsync(new NetworkOptions
        {
            ProxyMode = ProxyMode.Manual,
            ProxyHost = "10.0.0.1",
            ProxyAuthentication = ProxyAuthentication.UserName,
            ProxyUserName = "我",
            ProxyPasswordCipher = "假的密文",
            AllowUntrustedCertificates = true
        });

        SecretProtector protector = new(NullLogger<SecretProtector>.Instance);

        using NetworkClient client = new(store, protector, NullLogger<NetworkClient>.Instance);

        NetworkService service = new(store, client, protector, NullLogger<NetworkService>.Instance);

        await service.ResetAsync();

        NetworkOptions stored = new NetworkOptionsStore(_paths, new JsonStore()).Current;
        NetworkOptions defaults = new();

        Assert.Equal(defaults.ProxyMode, stored.ProxyMode);
        Assert.Equal(defaults.ProxyHost, stored.ProxyHost);
        Assert.Equal(defaults.ProxyAuthentication, stored.ProxyAuthentication);
        Assert.Equal(defaults.AllowUntrustedCertificates, stored.AllowUntrustedCertificates);
        Assert.Equal(string.Empty, stored.ProxyPasswordCipher);
    }
}

public class DefaultsRegistrationTests
{
    private static readonly string[] Expected =
    [
        ThemeOptionsStore.FeaturePath,
        TypographyOptionsStore.FeaturePath,
        WindowingOptionsStore.FeaturePath,
        LanguageOptionsStore.FeaturePath,
        NotificationOptionsStore.FeaturePath,
        BackupOptionsStore.FeaturePath,
        LogOptionsStore.FeaturePath,
        NetworkOptionsStore.FeaturePath,
        ModelsOptionsStore.FeaturePath,
        PromptsOptionsStore.FeaturePath,
        SkillsOptionsStore.FeaturePath,
        global::TY.Modules.Works.WorkLayout.FeaturePath
    ];

    [Fact]
    public void EverySettingsBusinessRegistersExactlyOneScopeUnderItsOwnStoragePath()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            DefaultsScope[] scopes = [.. DependencyInjection.Build().GetServices<DefaultsScope>()];
            string[] keys = [.. scopes.Select(scope => scope.Key)];

            Assert.Equal(Expected.Length, scopes.Length);
            Assert.Equal(Expected.Length, keys.Distinct().Count());

            foreach (string expected in Expected)
            {
                Assert.Contains(expected, keys);
            }

            Assert.All(scopes, scope => Assert.False(string.IsNullOrWhiteSpace(scope.DisplayName)));
        });
    }

    [Fact]
    public void TheScopeKeysAreTheStoragePathsSoTheyCannotDriftFromTheMirror()
    {
        foreach (string key in Expected)
        {
            Assert.False(Path.IsPathRooted(key));

            string[] segments = key.Split('\\', '/');

            Assert.All(segments, segment => Assert.True(
                segment.Length > 0
                    && char.IsAsciiLetterUpper(segment[0])
                    && segment.All(char.IsAsciiLetterOrDigit),
                $"重置范围的键 {key} 里有一段 {segment} 不像存储路径，像是被换成了显示名"));
        }
    }
}
