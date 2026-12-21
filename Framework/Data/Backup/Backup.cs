using System;
using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Data.Backup;

public static class BackupRegistration
{
    public const string ProjectsSourceKey = "Projects";

    public static IServiceCollection AddBackup(this IServiceCollection services)
    {
        services.AddSingleton<BackupOptionsStore>();
        services.AddSingleton<IBackupArchive, BackupArchive>();
        services.AddSingleton<BackupPointStore>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<BackupViewModel>();
        services.AddSingleton<BackupPage>();

        services.AddSingleton(provider => new BackupSource(
            ProjectsSourceKey,
            BackupText.SourceProjects,
            () => provider.GetRequiredService<IStoragePathHelper>().ProjectsRoot));

        services.AddSingleton(provider => new DefaultsScope(
            BackupOptionsStore.FeaturePath,
            BackupText.NavigationTitle,
            provider.GetRequiredService<BackupOptionsStore>().ResetAsync));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Data,
            BackupText.NavigationTitle,
            IconKeys.Backup,
            100,
            () => provider.GetRequiredService<BackupPage>(),
            () => BackupGuides.Page));

        return services;
    }
}
