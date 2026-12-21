using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Appearance.Typography;

public static class TypographyRegistration
{
    public static IServiceCollection AddTypography(this IServiceCollection services)
    {
        services.AddSingleton<TypographyOptionsStore>();
        services.AddSingleton<TypographyService>();
        services.AddSingleton<TypographyViewModel>();
        services.AddSingleton<TypographyPage>();

        services.AddSingleton(provider => new DefaultsScope(
            TypographyOptionsStore.FeaturePath,
            TypographyText.NavigationTitle,
            provider.GetRequiredService<TypographyService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Appearance,
            TypographyText.NavigationTitle,
            IconKeys.Font,
            300,
            () => provider.GetRequiredService<TypographyPage>(),
            () => TypographyGuides.Page));

        return services;
    }
}
