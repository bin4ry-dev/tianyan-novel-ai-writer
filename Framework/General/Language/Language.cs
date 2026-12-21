using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.General.Language;

public static class LanguageRegistration
{
    public static IServiceCollection AddLanguage(this IServiceCollection services)
    {
        services.AddSingleton<LanguageOptionsStore>();
        services.AddSingleton<LanguageService>();
        services.AddSingleton<LanguageViewModel>();
        services.AddSingleton<LanguagePage>();

        services.AddSingleton(provider => new DefaultsScope(
            LanguageOptionsStore.FeaturePath,
            LanguageText.NavigationTitle,
            provider.GetRequiredService<LanguageService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.General,
            LanguageText.NavigationTitle,
            IconKeys.Language,
            200,
            () => provider.GetRequiredService<LanguagePage>(),
            () => LanguageGuides.Page));

        return services;
    }
}
