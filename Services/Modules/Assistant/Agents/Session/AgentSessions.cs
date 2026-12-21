using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.Common.Helpers.Text;
using TY.Modules.Assistant.Models;

namespace TY.Services.Modules.Assistant.Agents;

public sealed class AgentSessions
{
    private readonly IAgentSessionStore _store;

    private readonly IAgentDirectives _directives;

    private readonly TimeProvider _clock;

    private readonly ILogger<AgentSessions> _logger;

    private readonly AgentRebuild _salvage;

    private readonly AgentHistory _history;

    private readonly AIAgent _archive = new ChatClientAgent(
        new ArchiveClient(),
        new ChatClientAgentOptions
        {
            Name = "Archive",
            UseProvidedChatClientAsIs = true,
            ChatHistoryProvider = new InMemoryChatHistoryProvider()
        });

    private const string ThoughtKey = AgentHistory.ThoughtKey;

    public AgentSessions(
        IAgentSessionStore store,
        IAgentDomainSource domains,
        IAgentDirectives directives,
        TimeProvider clock,
        ILogger<AgentSessions> logger)
    {
        _store = store;
        _directives = directives;
        _clock = clock;
        _logger = logger;
        _salvage = new AgentRebuild(new AgentInbound(domains, directives, logger));
        _history = new AgentHistory(directives);
    }

    public async ValueTask<JsonElement?> ReadAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return await Task.Run(
            async () => await _store.ReadAsync(workId, sessionKey, scopeId, token),
            token);
    }

    public async ValueTask<AgentSession> OpenAsync(
        AIAgent agent,
        JsonElement? state,
        string workId,
        string sessionKey,
        string? scopeId,
        AgentRepairMode repair,
        CancellationToken token)
    {
        if (state is null)
        {
            return await agent.CreateSessionAsync(token);
        }

        AgentSession opened;

        try
        {
            opened = Swept(
                await agent.DeserializeSessionAsync(state.Value, cancellationToken: token),
                sessionKey,
                repair);
        }
        catch (JsonException failure)
        {
            _logger.LogWarning(failure, "会话读不回来，改从显示记录捞：{SessionKey}", sessionKey);

            return await SalvagedAsync(agent, workId, sessionKey, scopeId, token);
        }
        catch (ArgumentException failure)
        {
            _logger.LogWarning(failure, "会话格式对不上，改从显示记录捞：{SessionKey}", sessionKey);

            return await SalvagedAsync(agent, workId, sessionKey, scopeId, token);
        }

        if (Marked(opened) > 0)
        {
            await SaveAsync(agent, opened, workId, sessionKey, scopeId, token);

            _logger.LogInformation("会话里的旧提示补上了标记，换界面语言后也认得出：{SessionKey}", sessionKey);
        }

        return opened;
    }

    public ValueTask<AgentSession> OpenDetachedAsync(
        JsonElement? state,
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return OpenAsync(_archive, state, workId, sessionKey, scopeId, AgentRepairMode.Keep, token);
    }

    private int Marked(AgentSession session)
    {
        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages) || messages is null)
        {
            return 0;
        }

        int marked = _history.Mark(messages);

        if (marked > 0)
        {
            session.SetInMemoryChatHistory(messages);
        }

        return marked;
    }

    private async ValueTask<AgentSession> SalvagedAsync(
        AIAgent agent,
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        IReadOnlyList<GenerationMessage> spoken = await _store.BrokeAsync(workId, sessionKey, scopeId, token);

        AgentSession session = await agent.CreateSessionAsync(token);

        if (spoken.Count == 0)
        {
            return session;
        }

        IReadOnlyList<ChatMessage> composed = _salvage.Composed(spoken);

        if (composed.Count == 0)
        {
            _logger.LogWarning("显示记录里没有能捞回来的消息，只能从空会话开始：{SessionKey}", sessionKey);

            return session;
        }

        session.SetInMemoryChatHistory([.. composed]);

        await SaveAsync(agent, session, workId, sessionKey, scopeId, token);

        _logger.LogInformation(
            "会话坏掉了，从显示记录当场捞回 {Count} 条消息：{SessionKey}",
            composed.Count,
            sessionKey);

        return session;
    }

    public async ValueTask SaveAsync(
        AIAgent agent,
        AgentSession session,
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        JsonElement state = await Task.Run(
            async () =>
            {
                Stamp(session);

                return await agent.SerializeSessionAsync(session, cancellationToken: token);
            },
            token);

        await _store.WriteAsync(workId, sessionKey, scopeId, state, token);
    }

    internal async ValueTask<GenerationRebuild> RebuildAsync(
        AIAgent agent,
        AgentSession session,
        AgentRebuild rebuild,
        IReadOnlyList<GenerationMessage> messages,
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        if (messages.Count == 0)
        {
            return GenerationRebuild.Skipped;
        }

        if (session.TryGetInMemoryChatHistory(out List<ChatMessage>? standing) && standing is { Count: > 0 })
        {
            _logger.LogWarning("会话里本来就有历史，不做重建：{SessionKey}", sessionKey);

            return GenerationRebuild.Skipped;
        }

        IReadOnlyList<ChatMessage> composed = rebuild.Composed(messages);

        if (composed.Count == 0)
        {
            _logger.LogWarning("显示记录里没有能重建成消息的内容：{SessionKey}", sessionKey);

            return GenerationRebuild.Failed;
        }

        session.SetInMemoryChatHistory([.. composed]);

        await SaveAsync(agent, session, workId, sessionKey, scopeId, token);

        _logger.LogInformation(
            "会话从显示记录重建了 {Count} 条消息：{SessionKey}",
            composed.Count,
            sessionKey);

        return new GenerationRebuild(GenerationRebuildState.Rebuilt, composed.Count);
    }

    internal async ValueTask<GenerationRebuild> MendAsync(
        AIAgent agent,
        AgentSession session,
        AgentRebuild rebuild,
        IReadOnlyList<GenerationGap> gaps,
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        if (gaps.Count == 0)
        {
            return GenerationRebuild.Skipped;
        }

        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? standing) || standing is null)
        {
            _logger.LogWarning("会话读不出历史，缺口补不了：{SessionKey}", sessionKey);

            return GenerationRebuild.Skipped;
        }

        int mended = 0;
        int skipped = 0;

        foreach (GenerationGap gap in gaps)
        {
            IReadOnlyList<ChatMessage> composed = rebuild.Composed(gap.Messages);

            if (composed.Count == 0)
            {
                continue;
            }

            int slot = gap.BeforeId.Length == 0
                ? standing.Count
                : standing.FindIndex(message => message.MessageId == gap.BeforeId);

            if (slot < 0)
            {
                skipped++;

                continue;
            }

            standing.InsertRange(slot, composed);

            mended += composed.Count;
        }

        if (skipped > 0)
        {
            _logger.LogWarning("有 {Count} 处缺口找不到插入位置，没有补：{SessionKey}", skipped, sessionKey);
        }

        if (mended == 0 && skipped > 0)
        {
            return GenerationRebuild.Skipped;
        }

        if (mended == 0)
        {
            _logger.LogWarning("显示记录里没有能补成消息的内容：{SessionKey}", sessionKey);

            return GenerationRebuild.Failed;
        }

        session.SetInMemoryChatHistory(standing);

        await SaveAsync(agent, session, workId, sessionKey, scopeId, token);

        _logger.LogWarning(
            "模型记得的历史少了 {Count} 条，已按位置从显示记录补回：{SessionKey}",
            mended,
            sessionKey);

        return new GenerationRebuild(GenerationRebuildState.Mended, mended);
    }

    public bool Retain(AgentSession session, ChatMessage spoken, string sessionKey)
    {
        if (spoken.MessageId is not { Length: > 0 } id)
        {
            return false;
        }

        List<ChatMessage> history =
            session.TryGetInMemoryChatHistory(out List<ChatMessage>? standing) && standing is not null
                ? standing
                : [];

        if (history.Exists(message => message.MessageId == id))
        {
            return false;
        }

        spoken.CreatedAt ??= _clock.GetUtcNow();

        history.Add(spoken);

        session.SetInMemoryChatHistory(history);

        _logger.LogWarning(
            "这一轮没走完，模型侧没记下作者这句话，已补进历史再存盘：{SessionKey}",
            sessionKey);

        return true;
    }

    public async ValueTask DropAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        await _store.DeleteAsync(workId, sessionKey, scopeId, token);
    }

    public async ValueTask DropAllAsync(string workId, CancellationToken token)
    {
        await _store.DeleteAllAsync(workId, token);
    }

    public IReadOnlyList<GenerationMessage> History(AgentSession session)
    {
        return _history.Project(session);
    }

    public static void Remember(AgentSession session, IReadOnlyDictionary<string, int> thought)
    {
        if (thought.Count == 0
            || !session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages)
            || messages is null)
        {
            return;
        }

        foreach (ChatMessage message in messages)
        {
            if (message.MessageId is { Length: > 0 } id && thought.TryGetValue(id, out int seconds))
            {
                message.AdditionalProperties ??= new AdditionalPropertiesDictionary();
                message.AdditionalProperties[ThoughtKey] = seconds;
            }
        }
    }

    public async ValueTask<bool> RemoveAsync(
        AIAgent agent,
        AgentSession session,
        string workId,
        string sessionKey,
        string? scopeId,
        string messageId,
        bool includeReply,
        CancellationToken token)
    {
        if (messageId.Length == 0
            || !session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages)
            || messages is null)
        {
            return false;
        }

        int start = messages.FindIndex(message => message.MessageId == messageId);

        if (start < 0)
        {
            return false;
        }

        int count = 1;

        if (includeReply && messages[start].Role == ChatRole.User)
        {
            while (start + count < messages.Count && !_history.Boundary(messages[start + count]))
            {
                count++;
            }
        }

        messages.RemoveRange(start, count);

        session.SetInMemoryChatHistory(messages);

        await SaveAsync(agent, session, workId, sessionKey, scopeId, token);

        return true;
    }

    private AgentSession Swept(AgentSession session, string sessionKey, AgentRepairMode repair)
    {
        if (Prune(session) > 0)
        {
            _logger.LogDebug("读回来的会话里有空的思考片段，已摘掉再用：{SessionKey}", sessionKey);
        }

        Mended(session, sessionKey, repair);

        return session;
    }

    private void Mended(AgentSession session, string sessionKey, AgentRepairMode repair)
    {
        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages) || messages is null)
        {
            return;
        }

        AgentRepairReport report = AgentRepair.Mend(messages, repair);

        if (!report.Mended)
        {
            return;
        }

        session.SetInMemoryChatHistory(messages);

        _logger.LogWarning(
            "读回来的会话里有不配对的工具调用，已修到合法再用（孤立结果 {Orphaned} 个，缺结果 {Dangling} 个，悬着的确认 {Closed} 个）：{SessionKey}",
            report.Orphaned,
            report.Dangling,
            report.Closed,
            sessionKey);
    }

    private static int Prune(AgentSession session)
    {
        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages) || messages is null)
        {
            return 0;
        }

        int pruned = ReasoningContents.Prune(messages);

        if (pruned > 0)
        {
            session.SetInMemoryChatHistory(messages);
        }

        return pruned;
    }

    private void Stamp(AgentSession session)
    {
        if (Prune(session) > 0)
        {
            _logger.LogDebug("会话历史里有空的思考片段，存盘前已摘掉");
        }

        if (!session.TryGetInMemoryChatHistory(out List<ChatMessage>? messages) || messages is null)
        {
            return;
        }

        foreach (ChatMessage message in messages)
        {
            if (string.IsNullOrEmpty(message.MessageId))
            {
                message.MessageId = Guid.NewGuid().ToString("N");
            }

            message.CreatedAt ??= _clock.GetUtcNow();
        }
    }

    private sealed class ArchiveClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("历史读取器不能调用模型");
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("历史读取器不能调用模型");
        }

        public object? GetService(Type serviceType, object? serviceKey = null)
        {
            return null;
        }

        public void Dispose()
        {
        }
    }
}
