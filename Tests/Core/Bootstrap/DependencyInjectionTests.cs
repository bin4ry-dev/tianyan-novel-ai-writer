using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using global::TY.Bootstrap;
using global::TY.Framework.Appearance.Themes;
using global::TY.Framework.Appearance.Typography;
using global::TY.Framework.Data.Backup;
using global::TY.Framework.Data.Defaults;
using global::TY.Framework.General.Language;
using global::TY.Framework.General.Notifications;
using global::TY.Framework.General.Windowing;
using global::TY.Framework.Platform.About;
using global::TY.Framework.Platform.Logging;
using global::TY.Framework.Platform.Network;
using global::TY.Modules.Assistant.Models;
using global::TY.Modules.Assistant.Prompts;
using global::TY.Modules.Assistant.Skills;
using Xunit;

namespace TY.Tests.Core.Bootstrap;

public class DependencyInjectionTests
{
    [Fact]
    public void MainWindowIsRegisteredAsSingleton()
    {
        ServiceCollection services = new();

        DependencyInjection.Configure(services);

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(global::TY.MainWindow)
            && descriptor.Lifetime == ServiceLifetime.Singleton);
    }

    [Fact]
    public void 新建容器可验证主窗口依赖并恢复本地工作区()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            using global::TY.Tests.Modules.Works.WorksFixture fixture = new();
            IServiceCollection services = DependencyInjection.Configure(new ServiceCollection());
            services.AddSingleton<global::TY.Framework.Common.Helpers.Storage.IStoragePathHelper>(fixture.Paths);
            using ServiceProvider provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

            Assert.True(provider.GetRequiredService<IServiceProviderIsService>().IsService(typeof(global::TY.MainWindow)));
            provider.GetRequiredService<global::TY.Modules.Works.WorkActivation>().ApplyStored();
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkIndexNotice>());
        });
    }

    [Fact]
    public void BuildReturnsUsableProvider()
    {
        Assert.NotNull(DependencyInjection.Build());
    }

    [Fact]
    public void EveryLayerContributesNavigationItems()
    {
        ServiceCollection services = new();

        DependencyInjection.Configure(services);

        int navigationItems = services.Count(descriptor =>
            descriptor.ServiceType == typeof(global::TY.Framework.UI.Navigation.NavigationItem));

        Assert.Equal(3, navigationItems);
    }

    [Fact]
    public void BusinessesRegisterTheirOwnLeaves()
    {
        IServiceProvider provider = DependencyInjection.Build();

        string[] titles = provider
            .GetServices<global::TY.Framework.UI.Navigation.NavigationLeaf>()
            .Select(leaf => leaf.Title)
            .ToArray();

        Assert.Contains(LoggingText.NavigationTitle, titles);
        Assert.Contains(ThemesText.NavigationTitle, titles);
        Assert.Contains(TypographyText.NavigationTitle, titles);
        Assert.Contains(LanguageText.NavigationTitle, titles);
        Assert.Contains(WindowingText.NavigationTitle, titles);
        Assert.Contains(NotificationsText.NavigationTitle, titles);
        Assert.Contains(BackupText.NavigationTitle, titles);
        Assert.Contains(NetworkText.NavigationTitle, titles);
        Assert.Contains(DefaultsText.NavigationTitle, titles);
        Assert.Contains(AboutText.NavigationTitle, titles);
    }

    [Fact]
    public void AMultiPageBusinessRegistersAGroupThatOwnsItsPages()
    {
        IServiceProvider provider = DependencyInjection.Build();

        global::TY.Framework.UI.Navigation.NavigationGroup[] businesses =
            [.. provider.GetServices<global::TY.Framework.UI.Navigation.NavigationGroup>()];

        Assert.Equal(3, businesses.Length);

        global::TY.Framework.UI.Navigation.NavigationGroup models =
            businesses.Single(business => business.Title == ModelsText.NavigationTitle);

        Assert.Equal(
            [ModelsText.PageConfig, ModelsText.PageParameters],
            models.Pages.Select(page => page.Title).ToArray());

        Assert.Equal(
            [PromptsText.PageListing, PromptsText.PageEditor],
            businesses.Single(business => business.Title == PromptsText.NavigationTitle)
                .Pages.Select(page => page.Title).ToArray());

        Assert.Equal(
            [SkillsText.PageListing, SkillsText.PageAssembly],
            businesses.Single(business => business.Title == SkillsText.NavigationTitle)
                .Pages.Select(page => page.Title).ToArray());
    }

    [Fact]
    public async Task EveryBusinessPageResolvesOnTheUIThread()
    {
        await global::TY.Tests.Framework.UI.UIThread.RunAsync(async () =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            foreach (global::TY.Framework.UI.Navigation.NavigationLeaf leaf in
                provider.GetServices<global::TY.Framework.UI.Navigation.NavigationLeaf>())
            {
                Assert.NotNull(leaf.Page);
            }

            foreach (global::TY.Framework.UI.Navigation.NavigationGroup business in
                provider.GetServices<global::TY.Framework.UI.Navigation.NavigationGroup>())
            {
                Assert.NotEmpty(business.Pages);

                foreach (global::TY.Framework.UI.Navigation.NavigationLeaf page in business.Pages)
                {
                    Assert.NotNull(page.Page);
                }
            }

            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        });
    }

    [Fact]
    public void EveryLeafBelongsToAKnownGroup()
    {
        IServiceProvider provider = DependencyInjection.Build();

        foreach (global::TY.Framework.UI.Navigation.NavigationLeaf leaf in
            provider.GetServices<global::TY.Framework.UI.Navigation.NavigationLeaf>())
        {
            Assert.NotNull(global::TY.Framework.UI.Navigation.NavigationGroups.Find(leaf.GroupKey));
        }

        foreach (global::TY.Framework.UI.Navigation.NavigationGroup business in
            provider.GetServices<global::TY.Framework.UI.Navigation.NavigationGroup>())
        {
            Assert.NotNull(global::TY.Framework.UI.Navigation.NavigationGroups.Find(business.ParentKey));

            Assert.All(business.Pages, page => Assert.Equal(business.ParentKey, page.GroupKey));
        }
    }

    [Fact]
    public void NotifierAndItsServiceAreTheSameSingleton()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            global::TY.Framework.General.Notifications.NotificationService service =
                provider.GetRequiredService<global::TY.Framework.General.Notifications.NotificationService>();

            Assert.Same(service, provider.GetRequiredService<global::TY.Framework.Common.Contracts.INotifier>());
            Assert.NotNull(provider.GetRequiredService<TimeProvider>());
        });
    }

    [Fact]
    public void NotifierResolvesFromContainerOnTheUIThread()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.INotifier>());
        });
    }

    [Fact]
    public void TheWorkLifecycleSeamsResolveAndTheBackupRestoreIsGuardedByTheWorks()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkLibrary>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkActivation>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkDeletion>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.LedgerRuns>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkRestoreGuard>());
            Assert.Single(provider.GetServices<global::TY.Framework.Common.Contracts.BackupGuard>());
            Assert.Null(provider.GetRequiredService<BackupService>().Refusal());
        });
    }

    [Fact]
    public void StorageServicesResolveFromContainer()
    {
        IServiceProvider provider = DependencyInjection.Build();

        Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Helpers.Storage.IStoragePathHelper>());
        Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Helpers.Storage.IJsonStore>());
        Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Helpers.Storage.ICacheCleaner>());
    }

    [Fact]
    public void TheAgentSeamsResolveAndTheWorksSideFillsThemWithThirteenDomains()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Helpers.Tokens.ITokenCounter>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.IGenerationRunner>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.IModelChoices>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.IAgentSessionStore>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.IAgentCheckpointStore>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Framework.Common.Contracts.IAgentDirectives>());

            global::TY.Framework.Common.Contracts.IAgentDomainSource domains =
                provider.GetRequiredService<global::TY.Framework.Common.Contracts.IAgentDomainSource>();

            Assert.Equal(13, domains.All.Count);
            Assert.NotNull(domains.Find("Character"));
            Assert.NotNull(domains.Find("Manuscript"));
            Assert.NotNull(domains.Find("Polish"));
            Assert.Null(domains.Find("Conversation"));
            Assert.Null(domains.Find("Nope"));
        });
    }

    [Fact]
    public void TheVectorRouteResolvesToTheRouterAndTheBundledModelIsHeldOnlyOnce()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            global::TY.Modules.Works.IWorkEmbeddings embeddings =
                provider.GetRequiredService<global::TY.Modules.Works.IWorkEmbeddings>();

            global::TY.Services.Modules.Works.WorkEmbeddingRouter router =
                Assert.IsType<global::TY.Services.Modules.Works.WorkEmbeddingRouter>(embeddings);

            Assert.Same(embeddings, provider.GetRequiredService<global::TY.Modules.Works.IWorkEmbeddings>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Services.Modules.Works.OnnxEmbeddings>());
            Assert.NotNull(provider.GetRequiredService<global::TY.Modules.Works.WorkVectors>());

            Assert.True(router.UsesBuiltin);
            Assert.Equal(
                provider.GetRequiredService<global::TY.Services.Modules.Works.OnnxEmbeddings>().Stamp,
                router.Stamp);
        });
    }

    [Fact]
    public void TheOrchestratorIsTheOneGenerationRunner()
    {
        global::TY.Tests.Framework.UI.UIThread.Run(() =>
        {
            IServiceProvider provider = DependencyInjection.Build();

            Assert.Same(
                provider.GetRequiredService<global::TY.Services.Modules.Assistant.Agents.AgentOrchestrator>(),
                provider.GetRequiredService<global::TY.Framework.Common.Contracts.IGenerationRunner>());
        });
    }
}
