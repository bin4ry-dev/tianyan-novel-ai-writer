using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;
using TY.Framework.UI.Shell;

namespace TY.Modules.Works;

public sealed record LedgerRunResult(bool Ran, bool Cancelled)
{
    public static LedgerRunResult None { get; } = new(false, false);

    public IReadOnlyList<AgentIssue> Issues { get; init; } = [];

    public IReadOnlyList<AgentEntryRef> Entries { get; init; } = [];

    public string Notice { get; init; } = string.Empty;
}

public sealed class LedgerRuns
{
    private readonly IGenerationRunner _runner;

    private readonly IBusyRegistry _busy;

    private readonly WorkScope _scope;

    public LedgerRuns(IGenerationRunner runner, IBusyRegistry busy, WorkScope scope)
    {
        _runner = runner;
        _busy = busy;
        _scope = scope;
    }

    public async Task<LedgerRunResult> OneAsync(
        string workId,
        string targetKey,
        string entryId,
        string label,
        CancellationToken token)
    {
        if (workId.Length == 0 || targetKey.Length == 0 || entryId.Length == 0)
        {
            return LedgerRunResult.None;
        }

        GenerationRequest request = new(workId, targetKey, new GenerationTurn.Message(string.Empty))
        {
            ModeKey = GenerationModes.Plan,
            TargetKey = targetKey,
            EntryIds = [entryId],
            OperationId = GenerationOperation.Create()
        };

        List<AgentIssue> issues = [];
        List<AgentEntryRef> entries = [];
        List<string> notices = [];
        bool cancelled = false;

        using IDisposable? hold = _scope.TryHold(workId);

        if (hold is null)
        {
            return LedgerRunResult.None;
        }

        using IDisposable ticket = _busy.Enter(label);

        try
        {
            await foreach (GenerationUpdate update in _runner.RunAsync(request, token))
            {
                switch (update)
                {
                    case GenerationUpdate.Issue reported:
                        issues.Add(reported.Detail);

                        break;

                    case GenerationUpdate.Domain written:
                        entries.AddRange(written.Entries);

                        break;

                    case GenerationUpdate.Text spoken when spoken.Delta.Length > 0:
                        notices.Add(spoken.Delta);

                        break;

                    case GenerationUpdate.Completion closing:
                        cancelled = closing.Cancelled;

                        break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            await _runner.ConcludeAsync(request, entries.Count > 0, CancellationToken.None);
        }

        return new LedgerRunResult(entries.Count > 0, cancelled)
        {
            Issues = issues,
            Entries = entries,
            Notice = string.Join(Environment.NewLine, notices)
        };
    }
}
