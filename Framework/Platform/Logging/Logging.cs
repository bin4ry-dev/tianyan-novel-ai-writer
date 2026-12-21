using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;

namespace TY.Framework.Platform.Logging;

public static class LoggingRegistration
{
    public static IServiceCollection AddLoggingFeature(this IServiceCollection services)
    {
        services.AddSingleton<LogOptionsStore>();
        services.AddSingleton<LogFileManager>();
        services.AddSingleton<ILogFiles>(provider => provider.GetRequiredService<LogFileManager>());
        services.AddSingleton<CrashReportStore>();
        services.AddSingleton<ICrashReports>(provider => provider.GetRequiredService<CrashReportStore>());
        services.AddSingleton(_ => new LoggingLevelSwitch());

        services.AddSingleton(provider =>
        {
            IStoragePathHelper paths = provider.GetRequiredService<IStoragePathHelper>();
            LogOptions options = provider.GetRequiredService<LogOptionsStore>().Current;
            LoggingLevelSwitch levelSwitch = provider.GetRequiredService<LoggingLevelSwitch>();

            return LogBootstrapper.Create(paths, options, levelSwitch);
        });

        services.AddSingleton<ILoggerFactory>(provider =>
            new SerilogLoggerFactory(provider.GetRequiredService<Logger>(), true));

        services.AddSingleton(typeof(ILogger<>), typeof(Microsoft.Extensions.Logging.Logger<>));

        services.AddSingleton<GlobalExceptionLogger>();
        services.AddSingleton<LogMaintenance>();
        services.AddSingleton<LoggingViewModel>();
        services.AddSingleton<LoggingPage>();

        services.AddSingleton(provider => new DefaultsScope(
            LogOptionsStore.FeaturePath,
            LoggingText.NavigationTitle,
            () => LogBootstrapper.ResetAsync(
                provider.GetRequiredService<LogOptionsStore>(),
                provider.GetRequiredService<LoggingLevelSwitch>())));

        services.AddSingleton(provider => new NavigationLeaf(
            NavigationGroups.Platform,
            LoggingText.NavigationTitle,
            IconKeys.File,
            100,
            () => provider.GetRequiredService<LoggingPage>(),
            () => LoggingGuides.Page));

        return services;
    }
}
