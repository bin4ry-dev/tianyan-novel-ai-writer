using Microsoft.Extensions.DependencyInjection;
using TY.Framework.Common.Contracts;
using TY.Modules.Assistant.Models;
using TY.Modules.Works;
using TY.Services.Framework.Search;
using TY.Services.Modules.Assistant.Agents;
using TY.Services.Modules.Assistant.Models;
using TY.Services.Modules.Works;

namespace TY.Bootstrap;

public static class ServicesRegistration
{
    public static IServiceCollection AddServices(this IServiceCollection services)
    {
        services.AddSingleton<IChatClientSource, OpenAIChatSource>();
        services.AddSingleton<IChatClientSource, ResponsesChatSource>();
        services.AddSingleton<IChatClientSource, AnthropicChatSource>();
        services.AddSingleton<IChatClientSource, GeminiChatSource>();

        services.AddSingleton<IEmbeddingSource, OpenAIChatSource>();
        services.AddSingleton<IEmbeddingSource, ResponsesChatSource>();
        services.AddSingleton<IEmbeddingSource, GeminiChatSource>();

        services.AddSingleton<OnnxEmbeddings>();
        services.AddSingleton<IWorkEmbeddings, WorkEmbeddingRouter>();
        services.AddSingleton<INovelSource, HtmlNovelSource>();

        services.AddSingleton<IWebSearch, HtmlWebSearch>();
        services.AddSingleton<IWebFetch, WebFetch>();
        services.AddSingleton<IAgentTool, WebSearchTool>();
        services.AddSingleton<IAgentTool, WebFetchTool>();

        services.AddSingleton<IImageSource, OpenAIChatSource>();
        services.AddSingleton<IImageSource, ResponsesChatSource>();

        services.AddSingleton<IRerankSource, OpenAIChatSource>();
        services.AddSingleton<IRerankSource, ResponsesChatSource>();

        services.AddSingleton<IAgentDomainSource, AgentDomains>();
        services.AddSingleton<AgentContext>();
        services.AddSingleton<IAgentBudgets>(provider => provider.GetRequiredService<AgentContext>());
        services.AddSingleton<AgentSkills>();
        services.AddSingleton<AgentSessions>();
        services.AddSingleton<AgentTools>();
        services.AddSingleton<AgentGroup>();
        services.AddSingleton(provider => new AppShutdownStep(200,
            token => provider.GetRequiredService<AgentGroup>().CloseAsync(token)));
        services.AddSingleton<AgentOrchestrator>();
        services.AddSingleton<IGenerationRunner>(provider => provider.GetRequiredService<AgentOrchestrator>());

        return services;
    }
}
