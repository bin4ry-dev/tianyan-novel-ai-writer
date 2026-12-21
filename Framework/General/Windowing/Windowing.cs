using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;
using TY.Framework.UI.Shell;

namespace TY.Framework.General.Windowing;

public static class WindowingRegistration
{
    public static IServiceCollection AddWindowing(this IServiceCollection services)
    {
        services.AddSingleton<WindowingOptionsStore>();
        services.AddSingleton<IStartupEntry, RegistryStartupEntry>();
        services.AddSingleton<WindowTray>();
        services.AddSingleton<IWindowTray>(provider => provider.GetRequiredService<WindowTray>());
        services.AddSingleton<ITray>(provider => provider.GetRequiredService<WindowTray>());
        services.AddSingleton<WindowingService>();
        services.AddSingleton<ICloseGuard, WindowCloseGuard>();
        services.AddSingleton<WindowingViewModel>();
        services.AddSingleton<WindowingPage>();

        services.AddSingleton(provider => new DefaultsScope(
            WindowingOptionsStore.FeaturePath,
            WindowingText.NavigationTitle,
            provider.GetRequiredService<WindowingService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.General,
            WindowingText.NavigationTitle,
            IconKeys.Window,
            100,
            () => provider.GetRequiredService<WindowingPage>(),
            () => WindowingGuides.Page));

        return services;
    }
}
