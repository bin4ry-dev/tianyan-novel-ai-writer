using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Modules.Assistant.Prompts;

public static class PromptsRegistration
{
    public const int NavigationOrder = 200;

    public const int ListingOrder = 100;

    public const int EditorOrder = 200;

    public const string BackupSourceKey = "Prompts";

    public static IServiceCollection AddPrompts(this IServiceCollection services)
    {
        services.AddSingleton<PromptBuiltIns>();
        services.AddSingleton<PromptsOptionsStore>();
        services.AddSingleton<PromptLibrary>();
        services.AddSingleton<IPromptCatalog, PromptCatalog>();
        services.AddSingleton<IManuscriptGenreLink, ManuscriptGenreLink>();
        services.AddSingleton<PromptsSession>();
        services.AddSingleton<ListingViewModel>();
        services.AddSingleton<ListingPage>();
        services.AddSingleton<EditorViewModel>();
        services.AddSingleton<EditorPage>();

        services.AddSingleton(provider => new BackupSource(
            BackupSourceKey,
            PromptsText.NavigationTitle,
            () => provider.GetRequiredService<PromptLibrary>().RootPath));

        services.AddSingleton(provider => new DefaultsScope(
            PromptsOptionsStore.FeaturePath,
            PromptsText.NavigationTitle,
            provider.GetRequiredService<PromptsOptionsStore>().ResetAsync));

        services.AddSingleton(provider => NavigationGroups.ForBusiness(
            "Prompts",
            PromptsText.NavigationTitle,
            IconKeys.Config,
            NavigationOrder,
            NavigationGroups.Assistant,
            [
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    PromptsText.PageListing,
                    IconKeys.Library,
                    ListingOrder,
                    () => provider.GetRequiredService<ListingPage>(),
                    () => PromptsGuides.Listing),
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    PromptsText.PageEditor,
                    IconKeys.Config,
                    EditorOrder,
                    () => provider.GetRequiredService<EditorPage>(),
                    () => PromptsGuides.Editor)
            ]));

        return services;
    }
}
