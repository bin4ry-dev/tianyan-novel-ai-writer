using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Appearance.Themes;

public static class ThemesRegistration
{
    public static IServiceCollection AddThemes(this IServiceCollection services)
    {
        services.AddSingleton<ThemeOptionsStore>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<ThemesViewModel>();
        services.AddSingleton<ThemesPage>();

        services.AddSingleton(provider => new DefaultsScope(
            ThemeOptionsStore.FeaturePath,
            ThemesText.NavigationTitle,
            provider.GetRequiredService<ThemeService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Appearance,
            ThemesText.NavigationTitle,
            IconKeys.Appearance,
            200,
            () => provider.GetRequiredService<ThemesPage>()));

        return services;
    }
}
