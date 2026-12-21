using Microsoft.Extensions.DependencyInjection;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Data.Defaults;

public static class DefaultsRegistration
{
    public static IServiceCollection AddDefaults(this IServiceCollection services)
    {
        services.AddSingleton<DefaultsService>();
        services.AddSingleton<IDefaultsPurge, DefaultsPurge>();
        services.AddSingleton<DefaultsViewModel>();
        services.AddSingleton<DefaultsPage>();

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Data,
            DefaultsText.NavigationTitle,
            IconKeys.Reset,
            800,
            () => provider.GetRequiredService<DefaultsPage>(),
            () => DefaultsGuides.Page));

        return services;
    }
}
