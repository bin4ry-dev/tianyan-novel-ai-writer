using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;
using TY.Modules.Assistant.Models;
using TY.Modules.Assistant.Prompts;
using TY.Modules.Assistant.Skills;
using TY.Modules.Works;

namespace TY.Bootstrap;

public static class ModulesRegistration
{
    public const int AssistantOrder = 500;

    public static IServiceCollection AddModules(this IServiceCollection services)
    {
        services.AddWorks();

        services.AddModels();
        services.AddPrompts();
        services.AddSkills();

        services.AddSingleton(provider => new NavigationItem(
            NavigationText.AssistantEntry,
            IconKeys.Assistant,
            AssistantOrder,
            () => provider.GetRequiredService<NavigationPanelFactory>().Create(
                NavigationText.AssistantEntry,
                [NavigationGroups.Assistant],
                true)));

        return services;
    }
}
