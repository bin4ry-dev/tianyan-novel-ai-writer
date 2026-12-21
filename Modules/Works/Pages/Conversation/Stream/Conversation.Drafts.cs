using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace TY.Modules.Works;

public sealed class ConversationDrafts : IDisposable
{
    private readonly WorkSessions _sessions;

    private readonly WorkScope _scope;

    private readonly ILogger _logger;

    private readonly object _gate = new();

    private readonly ConcurrentDictionary<(string Work, string Session), Draft> _failed = new();

    private readonly IDisposable _retirement;

    private Task _pending = Task.CompletedTask;

    public ConversationDrafts(WorkSessions sessions, WorkScope scope, ILogger logger)
    {
        _sessions = sessions;
        _scope = scope;
        _logger = logger;

        _retirement = scope.OnRetired(workId =>
        {
            foreach ((string Work, string Session) key in _failed.Keys)
            {
                if (key.Work == workId)
                {
                    _failed.TryRemove(key, out _);
                }
            }
        });
    }

    public bool HasFailures => !_failed.IsEmpty;

    public void Queue(
        string workId,
        string sessionKey,
        string text,
        IReadOnlyList<ConversationDraftReference> references)
    {
        Draft draft = new(workId, sessionKey, text, [.. references.Select(Copy)]);
        IDisposable? hold = _scope.TryHold(workId);

        lock (_gate)
        {
            Task before = _pending;

            _pending = Task.Run(async () =>
            {
                using (hold)
                {
                    await before.ConfigureAwait(false);

                    try
                    {
                        if (hold is null || _scope.IsRetiring(workId) || _scope.IsSealed)
                        {
                            _failed.TryRemove((workId, sessionKey), out _);
                            _logger.LogInformation("作品已进入删除或还原，放弃旧会话草稿：{WorkId} {SessionKey}", workId, sessionKey);

                            return;
                        }

                        if (!_sessions.TrySaveTranscriptDraft(workId, sessionKey, text, draft.References))
                        {
                            _failed[(workId, sessionKey)] = draft;
                            _logger.LogWarning("草稿尚未保存，作品或会话暂不可写：{WorkId} {SessionKey}", workId, sessionKey);

                            return;
                        }

                        _failed.TryRemove((workId, sessionKey), out _);
                    }
                    catch (Exception failure)
                    {
                        _failed[(workId, sessionKey)] = draft;
                        _logger.LogWarning(failure, "对话草稿保存失败，保留内存中的草稿：{WorkId} {SessionKey}", workId, sessionKey);
                    }
                }
            });
        }
    }

    public async Task WaitAsync(CancellationToken token)
    {
        Task pending;

        lock (_gate)
        {
            pending = _pending;
        }

        await pending.WaitAsync(token).ConfigureAwait(false);
    }

    public void Overlay(string workId, string sessionKey, ConversationRecord record)
    {
        if (_failed.TryGetValue((workId, sessionKey), out Draft? draft))
        {
            record.Draft = draft.Text;
            record.DraftReferences = [.. draft.References.Select(Copy)];
        }
    }

    public bool TryFlush()
    {
        WaitAsync(CancellationToken.None).GetAwaiter().GetResult();

        foreach (Draft draft in _failed.Values)
        {
            Queue(draft.WorkId, draft.SessionKey, draft.Text, draft.References);
        }

        WaitAsync(CancellationToken.None).GetAwaiter().GetResult();

        return !HasFailures;
    }

    public void Dispose()
    {
        TryFlush();
        _retirement.Dispose();
    }

    private static ConversationDraftReference Copy(ConversationDraftReference reference)
    {
        return new ConversationDraftReference
        {
            DomainKey = reference.DomainKey,
            EntryId = reference.EntryId,
            Title = reference.Title
        };
    }

    private sealed record Draft(
        string WorkId,
        string SessionKey,
        string Text,
        IReadOnlyList<ConversationDraftReference> References);
}
