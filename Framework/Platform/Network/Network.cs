using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Platform.Network;

public static class NetworkRegistration
{
    public static IServiceCollection AddNetwork(this IServiceCollection services)
    {
        services.AddSingleton<NetworkOptionsStore>();
        services.AddSingleton<NetworkClient>();
        services.AddSingleton<IHttpAccess>(provider => provider.GetRequiredService<NetworkClient>());
        services.AddSingleton<INetworkProbe, NetworkProbe>();
        services.AddSingleton<NetworkService>();
        services.AddSingleton<NetworkViewModel>();
        services.AddSingleton<NetworkPage>();

        services.AddSingleton(provider => new DefaultsScope(
            NetworkOptionsStore.FeaturePath,
            NetworkText.NavigationTitle,
            provider.GetRequiredService<NetworkService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Platform,
            NetworkText.NavigationTitle,
            IconKeys.Network,
            200,
            () => provider.GetRequiredService<NetworkPage>(),
            () => NetworkGuides.Page));

        return services;
    }
}
