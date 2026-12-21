using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TY.Framework.Appearance.Themes;
using TY.Framework.Appearance.Typography;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Launching;
using TY.Framework.Common.Helpers.Secrets;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.Common.Helpers.Tokens;
using TY.Framework.Data.Backup;
using TY.Framework.Data.Cleanup;
using TY.Framework.Data.Defaults;
using TY.Framework.General.Language;
using TY.Framework.General.Notifications;
using TY.Framework.General.Windowing;
using TY.Framework.Platform.About;
using TY.Framework.Platform.Logging;
using TY.Framework.Platform.Network;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Dialogs;
using TY.Framework.UI.Documents;
using TY.Framework.UI.Guides;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;
using TY.Framework.UI.Shell;

namespace TY.Bootstrap;

public static class FrameworkRegistration
{
    public static IServiceCollection AddFramework(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IStoragePathHelper>(_ => StoragePathHelper.CreateDefault());
        services.AddSingleton<IJsonStore, JsonStore>();
        services.AddSingleton<IStorageShell, StorageShell>();
        services.AddSingleton<ICacheCleaner, CacheCleaner>();
        services.AddSingleton<ISecretProtector, SecretProtector>();
        services.AddSingleton<ILinkLauncher, LinkLauncher>();
        services.AddSingleton<ITokenCounter, TokenCounter>();
        services.AddSingleton<IGenerationScope, GenerationScope>();

        services.AddSingleton<HomeDocument>();
        services.AddSingleton(provider => new DocumentTabHost(
            provider.GetRequiredService<ILogger<DocumentTabHost>>(),
            provider.GetRequiredService<HomeDocument>));

        services.AddSingleton<IClipboard, ShellClipboard>();
        services.AddSingleton<IDocumentPicker, ShellDocumentPicker>();
        services.AddSingleton<ShellShutdown>();
        services.AddSingleton<IAppShutdown>(provider => provider.GetRequiredService<ShellShutdown>());
        services.AddSingleton<IAppRestart, ShellRestart>();
        services.AddSingleton<IConfirm, DialogConfirm>();
        services.AddSingleton<IInput, DialogInput>();
        services.AddSingleton<IGuide, DialogGuide>();
        services.AddSingleton<IPlanner, DialogPlanner>();
        services.AddSingleton<IProgressDialog, DialogProgress>();
        services.AddSingleton<IBusyRegistry, BusyRegistry>();
        services.AddSingleton<ShellStateStore>();
        services.AddSingleton<ShellViewModel>();
        services.AddSingleton<ShellView>();

        services.AddThemes();
        services.AddTypography();
        services.AddWindowing();
        services.AddLanguage();
        services.AddNotifications();
        services.AddBackup();
        services.AddCleanup();
        services.AddLoggingFeature();
        services.AddNetwork();
        services.AddDefaults();
        services.AddAbout();

        services.AddSingleton<NavigationPanelFactory>();

        services.AddSingleton(provider => new NavigationItem(
            NavigationText.SettingsEntry,
            IconKeys.Settings,
            900,
            () => provider.GetRequiredService<NavigationPanelFactory>().Create(
                NavigationText.SettingsEntry,
                [
                    NavigationGroups.Appearance,
                    NavigationGroups.General,
                    NavigationGroups.Data,
                    NavigationGroups.Platform
                ],
                false)));

        return services;
    }
}
