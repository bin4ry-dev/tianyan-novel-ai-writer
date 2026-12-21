using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentPassLoggingTests
{
    [Fact]
    public async Task 同一批更新里的多个工具循环阈值只发出一次警告并保持拦截()
    {
        SampleDomain domain = new();
        using AgentsFixture fixture = new(domain);
        fixture.Clients.Wrap = client => new BundledChatClient(client);

        Dictionary<string, object?> arguments = new() { [AgentTools.DomainArgument] = domain.Key };

        for (int index = 0; index < 4; index++)
        {
            fixture.Scripted.Calling($"call-{index}", GenerationTools.List, arguments);
        }

        AgentLog<AgentOrchestrator> logger = new();
        AgentSessions sessions = new(
            fixture.Sessions,
            fixture.Domains,
            fixture.Directives,
            TimeProvider.System,
            new AgentLog<AgentSessions>());
        AgentOrchestrator runner = new(
            fixture.Group,
            sessions,
            fixture.Domains,
            fixture.Directives,
            [],
            fixture.Checkpoints,
            fixture.Scope,
            TimeProvider.System,
            logger);
        GenerationRequest request = new("Work-0001", "Conversation-0001", new GenerationTurn.Message("反复列出条目"))
        {
            OperationId = GenerationOperation.Create()
        };
        List<GenerationUpdate> updates = [];

        await foreach (GenerationUpdate update in runner.RunAsync(request, TestContext.Current.CancellationToken))
        {
            updates.Add(update);
        }

        Assert.True(Assert.IsType<GenerationUpdate.Completion>(updates[^1]).Exhausted);
        Assert.Equal(4, updates.OfType<GenerationUpdate.Tool>().Count(tool => tool.Name == GenerationTools.List));

        AgentLogEntry entry = Assert.Single(logger.Entries, entry => entry.Message.Contains("工具调用达到保护阈值", StringComparison.Ordinal));

        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Null(entry.Failure);
    }

    private sealed class BundledChatClient(IChatClient inner) : DelegatingChatClient(inner)
    {
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            List<AIContent> contents = [];

            await foreach (ChatResponseUpdate update in InnerClient.GetStreamingResponseAsync(messages, options, cancellationToken))
            {
                contents.AddRange(update.Contents);
            }

            yield return new ChatResponseUpdate(ChatRole.Assistant, contents)
            {
                MessageId = "batched-reply",
                FinishReason = ChatFinishReason.Stop
            };
        }
    }
}
