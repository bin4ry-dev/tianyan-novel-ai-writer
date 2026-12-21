using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Modules.Assistant.Skills;

public static class SkillsRegistration
{
    public const int NavigationOrder = 300;

    public const int PacksOrder = 100;

    public const int AssemblyOrder = 200;

    public const string BackupSourceKey = "Skills";

    public static IServiceCollection AddSkills(this IServiceCollection services)
    {
        services.AddSingleton<SkillBuiltIns>();
        services.AddSingleton<SkillsOptionsStore>();
        services.AddSingleton<SkillLibrary>();
        services.AddSingleton<SkillsSession>();
        services.AddSingleton<WorkbenchViewModel>();
        services.AddSingleton<WorkbenchPage>();
        services.AddSingleton<PacksViewModel>();
        services.AddSingleton<PacksPage>();

        services.AddSingleton(provider => new BackupSource(
            BackupSourceKey,
            SkillsText.NavigationTitle,
            () => provider.GetRequiredService<SkillLibrary>().RootPath));

        services.AddSingleton(provider => new DefaultsScope(
            SkillsOptionsStore.FeaturePath,
            SkillsText.NavigationTitle,
            provider.GetRequiredService<SkillsOptionsStore>().ResetAsync));

        services.AddSingleton(provider => NavigationGroups.ForBusiness(
            "Skills",
            SkillsText.NavigationTitle,
            IconKeys.Library,
            NavigationOrder,
            NavigationGroups.Assistant,
            [
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    SkillsText.PageListing,
                    IconKeys.Library,
                    PacksOrder,
                    () => provider.GetRequiredService<PacksPage>(),
                    () => SkillsGuides.Packs),
                new NavigationLeaf(
                    NavigationGroups.Assistant,
                    SkillsText.PageAssembly,
                    IconKeys.Config,
                    AssemblyOrder,
                    () => provider.GetRequiredService<WorkbenchPage>(),
                    () => SkillsGuides.Workbench)
            ]));

        return services;
    }
}
