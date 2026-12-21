using System;
using Microsoft.Extensions.DependencyInjection;
using Notification.Wpf.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.General.Notifications;

public static class NotificationsRegistration
{
    public static IServiceCollection AddNotifications(this IServiceCollection services)
    {
        services.AddWpfNotifications(configuration =>
        {
            configuration.MinWidth = 340;
            configuration.MaxWidth = 460;
            configuration.TitleSize = 14;
            configuration.MessageSize = 12.5;
        });

        services.AddSingleton<NotificationOptionsStore>();
        services.AddSingleton<NotificationHistory>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<INotifier>(provider => provider.GetRequiredService<NotificationService>());
        services.AddSingleton<NotificationsViewModel>();
        services.AddSingleton<NotificationsPage>();

        services.AddSingleton(provider => new DefaultsScope(
            NotificationOptionsStore.FeaturePath,
            NotificationsText.NavigationTitle,
            provider.GetRequiredService<NotificationService>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.General,
            NotificationsText.NavigationTitle,
            IconKeys.Notification,
            300,
            () => provider.GetRequiredService<NotificationsPage>(),
            () => NotificationsGuides.Page));

        return services;
    }
}
