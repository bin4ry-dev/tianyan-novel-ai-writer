using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Modules.Assistant.Models;

public static class ModelsRegistration
{
    public const int NavigationOrder = 100;

    public const int EndpointsOrder = 100;

    public const int ParametersOrder = 200;

    public static IServiceCollection AddModels(this IServiceCollection services)
    {
        services.AddSingleton<ModelsOptionsStore>();
        services.AddSingleton<ModelCatalog>();
        services.AddSingleton<ModelResolver>();
        services.AddSingleton<ModelDiscovery>();
        services.AddSingleton<ModelProbe>();
        services.AddSingleton<ModelSources>();
        services.AddSingleton<ModelUsageStore>();
        services.AddSingleton<ModelLearningStore>();
        services.AddSingleton<ModelFailover>();
        services.AddSingleton<ModelClientFactory>();
        services.AddSingleton(provider => new AppShutdownStep(150,
            token => provider.GetRequiredService<ModelClientFactory>().DrainAsync(token)));
        services.AddSingleton<IChatClientFactory>(provider => provider.GetRequiredService<ModelClientFactory>());
        services.AddSingleton<IEmbeddingFactory>(provider => provider.GetRequiredService<ModelClientFactory>());
        services.AddSingleton<IImageFactory>(provider => provider.GetRequiredService<ModelClientFactory>());
        services.AddSingleton<IRerankFactory>(provider => provider.GetRequiredService<ModelClientFactory>());
        services.AddSingleton<IModelChoices, ModelChoices>();
        services.AddSingleton<ModelsSession>();
        services.AddSingleton<EndpointsViewModel>();
        services.AddSingleton<EndpointsPage>();
        services.AddSingleton<ParametersViewModel>();
        services.AddSingleton<ParametersPage>();

        services.AddSingleton(provider => new DefaultsScope(
            ModelsOptionsStore.FeaturePath,
            ModelsText.NavigationTitle,
            provider.GetRequiredService<ModelsOptionsStore>().ResetAsync));

        services.AddSingleton(provider => NavigationGroups.ForBusiness(
            "Models",
            ModelsText.NavigationTitle,
            IconKeys.Assistant,
            NavigationOrder,
            NavigationGroups.Assistant,
            [
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    ModelsText.PageConfig,
                    IconKeys.Config,
                    EndpointsOrder,
                    () => provider.GetRequiredService<EndpointsPage>(),
                    () => ModelsGuides.Endpoints),
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    ModelsText.PageParameters,
                    IconKeys.File,
                    ParametersOrder,
                    () => provider.GetRequiredService<ParametersPage>(),
                    () => ModelsGuides.Parameters)
            ]));

        return services;
    }
}
