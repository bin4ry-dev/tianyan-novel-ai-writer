using System;
using Microsoft.Extensions.DependencyInjection;

namespace TY.Bootstrap;

public static class DependencyInjection
{
    public static IServiceCollection Configure(IServiceCollection services)
    {
        services.AddFramework();
        services.AddServices();
        services.AddModules();

        services.AddSingleton<MainWindow>();

        return services;
    }

    public static IServiceProvider Build()
    {
        return Configure(new ServiceCollection()).BuildServiceProvider();
    }
}
