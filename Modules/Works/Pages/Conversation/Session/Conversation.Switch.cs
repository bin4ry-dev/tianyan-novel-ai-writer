using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Chat;
using TY.Framework.UI.Trees;

namespace TY.Modules.Works;

public sealed class ConversationSwitch
{
    private readonly WorkScope _scope;

    private readonly IGenerationRunner _runner;

    private readonly ConversationTree _tree;

    private readonly ConversationTurns _turns;

    private readonly ConversationTranscript _transcript;

    private readonly ConversationModels _models;

    private readonly ConversationComposer _composer;

    private readonly ConversationEndpoint _endpoint;

    private readonly ConversationRebuild _rebuild;

    private readonly Action<ITreeNode?, ConversationChoice?> _show;

    private readonly ConversationPlanBar _planBar;

    private readonly UsageMeter _usage;

    private readonly SynchronizationContext? _context;

    private readonly Action<string> _status;

    private readonly Action<string> _draft;

    private readonly Action _composable;

    private readonly ILogger _logger;

    private long _restoring;

    private long _scopeVersion;

    public ConversationSwitch(
        WorkScope scope,
        IGenerationRunner runner,
        ConversationTree tree,
        ConversationTurns turns,
        ConversationTranscript transcript,
        ConversationModels models,
        ConversationComposer composer,
        ConversationEndpoint endpoint,
        ConversationRebuild rebuild,
        Action<ITreeNode?, ConversationChoice?> show,
        ConversationPlanBar planBar,
        UsageMeter usage,
        SynchronizationContext? context,
        Action<string> status,
        Action<string> draft,
        Action composable,
        ILogger logger)
    {
        _logger = logger;
        _scope = scope;
        _runner = runner;
        _tree = tree;
        _turns = turns;
        _transcript = transcript;
        _models = models;
        _composer = composer;
        _endpoint = endpoint;
        _rebuild = rebuild;
        _show = show;
        _planBar = planBar;
        _usage = usage;
        _context = context;
        _status = status;
        _draft = draft;
        _composable = composable;
        scope.OnChanged(_ => Interlocked.Increment(ref _scopeVersion));
    }

    public void Show(ITreeNode? node, ConversationChoice? choice)
    {
        _show(node, choice);
    }

    public async Task<ConversationChoice?> MainAsync(ConversationChoice? aimed, CancellationToken token)
    {
        if (_scope.ActiveWorkId is not { } workId)
        {
            Show(null, null);

            await RestoreAsync(null, token);

            return null;
        }

        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null || !Current(workId, version))
        {
            return null;
        }

        if (aimed is not null && aimed.WorkId == workId && _tree.Holds(aimed))
        {
            ITreeNode? located = await _tree.LocateAsync(aimed, token);

            if (!Current(workId, version))
            {
                return null;
            }

            Show(located, aimed);

            await RestoreAsync(aimed, token);

            return aimed;
        }

        ConversationChoice? main = await _tree.MainAsync(workId, string.Empty, string.Empty, token);

        if (!Current(workId, version))
        {
            return null;
        }

        Show(_tree.FindWork(workId), main);

        await RestoreAsync(main, token);

        return main;
    }

    public async Task RestoreAsync(ConversationChoice? current, CancellationToken token)
    {
        string? workId = _scope.ActiveWorkId;
        long version = Interlocked.Read(ref _scopeVersion);
        using IDisposable? hold = workId is null ? null : _scope.TryHold(workId);

        if (workId is not null && (hold is null || !Current(workId, version)))
        {
            return;
        }

        long ticket = ++_restoring;

        _turns.Abandon();

        _transcript.Clear();

        _usage.Reset();

        if (workId is null || current is null)
        {
            _status(WorksText.StatusNoWork);

            return;
        }

        if (current.WorkId != workId)
        {
            _logger.LogWarning(
                "要打开的对话属于作品 {Owner}，当前激活的是 {WorkId}，改开当前作品的主对话",
                current.WorkId,
                workId);

            await MainAsync(null, token);

            return;
        }

        GenerationHistory history = await _runner.HistoryAsync(
            workId,
            current.SessionKey,
            current.ScopeId,
            token);

        token.ThrowIfCancellationRequested();

        if (!Live(ticket, workId, version))
        {
            return;
        }

        _endpoint.Remember(history.ModeKey);

        await _models.RestoreAsync(workId, current, token);

        if (!Live(ticket, workId, version))
        {
            return;
        }

        ConversationSnapshot snapshot = await _composer.ReadDraftAsync(workId, current, token);

        if (!Live(ticket, workId, version))
        {
            return;
        }

        _draft(_composer.RestoreDraft(workId, current, snapshot.Record));

        _endpoint.Refill();

        _transcript.Actionable = current is { IsDomain: false };

        string notice = await _rebuild.ShowAsync(
            workId,
            current,
            history,
            () => Live(ticket, workId, version),
            token,
            snapshot);

        if (!Live(ticket, workId, version))
        {
            return;
        }

        _planBar.Show(_transcript.Plan);

        _composable();

        _status(_composer.Drafts.HasFailures
            ? WorksText.StatusDraftSaveFailed
            : notice.Length > 0
                ? notice
                : _models.Situation(history.Ready, current.IsDomain));
    }

    private bool Live(long ticket, string workId, long version)
    {
        return ticket == _restoring && Current(workId, version);
    }

    private bool Current(string workId, long version)
    {
        return version == Interlocked.Read(ref _scopeVersion)
            && _scope.ActiveWorkId == workId;
    }

    public string Clear()
    {
        _restoring++;

        _turns.Abandon();

        _transcript.Clear();

        _composer.Clear();

        _usage.Reset();

        Show(null, null);

        _planBar.Show(_transcript.Plan);

        return _scope.ActiveWorkId is null ? WorksText.StatusNoWork : string.Empty;
    }

    public void ReportLost(string sessionKey)
    {
        Marshalled(() => _transcript.ReportSessionLost(sessionKey));
    }

    public void Marshalled(Action work)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            work();

            return;
        }

        _context.Post(state => ((Action)state!)(), work);
    }
}
