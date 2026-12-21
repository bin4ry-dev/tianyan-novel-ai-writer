using Microsoft.Extensions.DependencyInjection;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Data.Cleanup;

public static class CleanupRegistration
{
    public static IServiceCollection AddCleanup(this IServiceCollection services)
    {
        services.AddSingleton<CleanupViewModel>();
        services.AddSingleton<CleanupPage>();

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Data,
            CleanupText.NavigationTitle,
            IconKeys.Cleanup,
            200,
            () => provider.GetRequiredService<CleanupPage>(),
            () => CleanupGuides.Page));

        return services;
    }
}
