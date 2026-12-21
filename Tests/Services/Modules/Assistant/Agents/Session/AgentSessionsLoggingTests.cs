using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using global::TY.Framework.Common.Contracts;
using global::TY.Services.Modules.Assistant.Agents;
using Xunit;

namespace TY.Tests.Services.Modules.Assistant.Agents;

public class AgentSessionsLoggingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 正常摘除空思考片段只记录调试并保留正文(bool reopening)
    {
        using AgentsFixture fixture = new(new SampleDomain());
        GenerationRequest request = new("Work-0001", "Conversation-0001", new GenerationTurn.Message("样例请求"))
        {
            OperationId = GenerationOperation.Create()
        };
        AgentHandle handle = (await fixture.Group.MainAsync(request, TestContext.Current.CancellationToken))!;
        handle.Session.SetInMemoryChatHistory(
        [
            new ChatMessage(ChatRole.Assistant,
            [
                new TextReasoningContent(string.Empty),
                new TextContent("应当保留的正文")
            ])
        ]);

        AgentLog<AgentSessions> logger = new();
        AgentSessions sessions = new(fixture.Sessions, fixture.Domains, fixture.Directives, TimeProvider.System, logger);
        AgentSession session = handle.Session;

        if (reopening)
        {
            JsonElement state = await handle.Agent.SerializeSessionAsync(session, cancellationToken: TestContext.Current.CancellationToken);
            session = await sessions.OpenAsync(
                handle.Agent,
                state,
                handle.WorkId,
                handle.SessionKey,
                handle.ScopeId,
                AgentRepairMode.Keep,
                TestContext.Current.CancellationToken);
        }
        else
        {
            await sessions.SaveAsync(
                handle.Agent,
                session,
                handle.WorkId,
                handle.SessionKey,
                handle.ScopeId,
                TestContext.Current.CancellationToken);
        }

        Assert.True(session.TryGetInMemoryChatHistory(out List<ChatMessage>? history));
        Assert.NotNull(history);
        Assert.Equal("应当保留的正文", Assert.Single(history).Text);
        Assert.DoesNotContain(history.SelectMany(message => message.Contents), content => content is TextReasoningContent);

        AgentLogEntry entry = Assert.Single(logger.Entries, entry => entry.Message.Contains("空的思考片段", StringComparison.Ordinal));

        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Null(entry.Failure);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level >= LogLevel.Warning);
    }
}
