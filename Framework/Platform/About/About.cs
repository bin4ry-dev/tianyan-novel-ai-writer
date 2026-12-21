using Microsoft.Extensions.DependencyInjection;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Platform.About;

public static class AboutRegistration
{
    public static IServiceCollection AddAbout(this IServiceCollection services)
    {
        services.AddSingleton<AboutInfo>();
        services.AddSingleton<AboutViewModel>();
        services.AddSingleton<AboutPage>();

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Platform,
            AboutText.NavigationTitle,
            IconKeys.About,
            900,
            () => provider.GetRequiredService<AboutPage>(),
            () => AboutGuides.Page));

        return services;
    }
}
