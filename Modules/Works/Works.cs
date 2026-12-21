using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Storage;
using TY.Framework.UI.Icons;
using TY.Framework.UI.Navigation;
using TY.Framework.UI.Shell;

namespace TY.Modules.Works;

public static class WorksRegistration
{
    public const int NavigationOrder = 100;

    public static IServiceCollection AddWorks(this IServiceCollection services)
    {
        services.AddSingleton(provider => new WorkLayout(
            () => provider.GetRequiredService<IStoragePathHelper>().ProjectsRoot,
            () => provider.GetRequiredService<IStoragePathHelper>().GetFeaturePath(
                StorageLayer.Modules,
                WorkLayout.FeaturePath,
                StorageZone.Cache)));

        services.AddSingleton<WorkWordGateStore>();
        services.AddSingleton<WorkScaleStore>();
        services.AddSingleton<WorkPositions>();
        services.AddSingleton<WorkStorage>();
        services.AddSingleton<WorkActivation>();
        services.AddSingleton<WorkSessions>();
        services.AddSingleton<WorkReciprocity>();
        services.AddSingleton<WorkEntries>();
        services.AddSingleton<WorkWatermarks>();
        services.AddSingleton<WorkSeal>();
        services.AddSingleton<WorkEntities>();
        services.AddSingleton<WorkLedgerStore>();
        services.AddSingleton<WorkAuditStore>();
        services.AddSingleton<WorkIssues>();
        services.AddSingleton<WorkVectors>();
        services.AddSingleton<WorkEntityVectors>();
        services.AddSingleton<WorkIndexNotice>();
        services.AddSingleton<WorkMemory>();
        services.AddSingleton<WorkPackages>();
        services.AddSingleton<WorkPackager>();
        services.AddSingleton<WorkManuscript>();
        services.AddSingleton<WorkSource>();
        services.AddSingleton<IAgentTool, WorkLocateTool>();
        services.AddSingleton<IAgentTool, WorkFetchTool>();
        services.AddSingleton<WorkPlanning>();
        services.AddSingleton<IAgentTool, WorkScaleTool>();
        services.AddSingleton<WorkErasures>();
        services.AddSingleton<WorkRemovals>();
        services.AddSingleton<WorkRevisions>();
        services.AddSingleton<IAgentTool, WorkRemoveTool>();
        services.AddSingleton(provider => new WorkExports(
            provider.GetRequiredService<WorkStorage>(),
            provider.GetRequiredService<WorkEntries>(),
            provider.GetRequiredService<WorkManuscript>(),
            provider.GetRequiredService<WorkLedgerStore>(),
            provider.GetRequiredService<WorkScope>(),
            () => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            provider.GetRequiredService<ILogger<WorkExports>>()));
        services.AddSingleton(provider => new WorkSchemas(
            provider.GetRequiredService<ILogger<WorkSchemas>>(),
            provider.GetRequiredService<WorkWordGateStore>()));
        services.AddSingleton<WorkBudget>();
        services.AddSingleton<WorkBudgetEnvelope>();
        services.AddSingleton<WorkRecall>();
        services.AddSingleton<WorkRetrieval>();
        services.AddSingleton<WorkCanonical>();
        services.AddSingleton<WorkReview>();
        services.AddSingleton<WorkDispatch>();
        services.AddSingleton<WorkAudit>();
        services.AddSingleton<WorkRewrite>();
        services.AddSingleton<WorkPolish>();
        services.AddSingleton<LedgerRuns>();
        services.AddSingleton<WorkGate>();
        services.AddSingleton<WorkInjectionPlan>();
        services.AddSingleton<WorkInjectionTask>();
        services.AddSingleton<WorkComposer>();
        services.AddSingleton<WorkInjection>();
        services.AddSingleton<WorkLibrary>();
        services.AddSingleton<WorkDeletion>();
        services.AddSingleton<WorkStructure>();
        services.AddSingleton<WorkTreeBuilder>();
        services.AddSingleton<WorkScope>();
        services.AddSingleton<ConversationCards>();
        services.AddSingleton<ConversationHandoff>();
        services.AddSingleton<SheetMode>();
        services.AddSingleton<SheetPages>();
        services.AddSingleton<ProsePages>();
        services.AddSingleton<WorkNavigator>();
        services.AddSingleton<ConversationViewModel>();
        services.AddSingleton(provider => new AppShutdownStep(
            100,
            TryStop: token => provider.GetRequiredService<ConversationViewModel>().StopAsync(token)));
        services.AddSingleton<ConversationPage>();
        services.AddSingleton(provider => new ChatSlot(
            () => provider.GetRequiredService<ConversationPage>()));
        services.AddSingleton<IAgentSessionStore, WorkSessionStore>();
        services.AddSingleton<IAgentCheckpointStore, WorkCheckpointStore>();
        services.AddSingleton<WorkApprovalStore>();
        services.AddSingleton<IAgentApprovalStore>(provider => provider.GetRequiredService<WorkApprovalStore>());
        services.AddSingleton<WorkRestoreGuard>();
        services.AddSingleton(provider =>
        {
            WorkRestoreGuard guard = provider.GetRequiredService<WorkRestoreGuard>();

            return new BackupGuard(guard.Refusal, guard.Prepare, guard.Settle);
        });
        services.AddSingleton(provider => new DefaultsScope(
            WorkLayout.FeaturePath,
            WorksText.NavigationTitle,
            () => Task.Run(() =>
            {
                provider.GetRequiredService<WorkApprovalStore>().Forget();
                provider.GetRequiredService<WorkWordGateStore>().Reset();
            })));
        services.AddSingleton<IAgentDirectives, WorkDirectives>();
        services.AddSingleton<IAgentBrief, WorkBrief>();
        services.AddSingleton<IPromptDomainCatalog, WorkPromptDomains>();

        foreach (string domainKey in WorkAgentDomains.Keys)
        {
            string key = domainKey;

            services.AddSingleton<IAgentDomain>(provider => new WorkDomainAgent(
                key,
                provider.GetRequiredService<WorkSchemas>(),
                provider.GetRequiredService<WorkStorage>(),
                provider.GetRequiredService<WorkStructure>(),
                provider.GetRequiredService<WorkEntries>(),
                provider.GetRequiredService<WorkManuscript>(),
                provider.GetRequiredService<WorkInjection>(),
                provider.GetRequiredService<WorkReview>(),
                provider.GetRequiredService<WorkDispatch>(),
                provider.GetRequiredService<WorkRewrite>(),
                provider.GetRequiredService<WorkPolish>(),
                provider.GetRequiredService<WorkEntityVectors>(),
                provider.GetRequiredService<WorkRevisions>(),
                provider.GetRequiredService<WorkSeal>(),
                provider.GetRequiredService<WorkScaleStore>(),
                provider.GetRequiredService<INotifier>(),
                provider.GetRequiredService<IAgentDomainSource>,
                provider.GetRequiredService<WorkScope>(),
                provider.GetRequiredService<IGenerationScope>(),
                provider.GetRequiredService<ILogger<WorkDomainAgent>>()));
        }

        services.AddSingleton<Func<string, bool, CancellationToken, Task>>(provider =>
            (workId, planned, token) => provider.GetRequiredService<ConversationViewModel>().GenerateScaleAsync(workId, planned, token));
        services.AddSingleton<CatalogViewModel>();
        services.AddSingleton<CatalogPage>();
        services.AddSingleton<PackagingViewModel>();
        services.AddSingleton<PackagingPages>();
        services.AddSingleton<LedgerViewModel>();
        services.AddSingleton<LedgerPages>();
        services.AddSingleton<PreviewViewModel>();
        services.AddSingleton<PreviewPages>();
        services.AddSingleton<AuditViewModel>();
        services.AddSingleton<AuditPages>();

        services.AddSingleton(provider => new NavigationItem(
            WorksText.NavigationTitle,
            IconKeys.Library,
            NavigationOrder,
            () => provider.GetRequiredService<CatalogPage>()));

        return services;
    }
}
