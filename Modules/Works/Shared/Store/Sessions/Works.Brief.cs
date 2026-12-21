using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkBrief : IAgentBrief
{
    public const int Ceiling = 20;

    private readonly WorkSessions _sessions;

    public WorkBrief(WorkSessions sessions)
    {
        _sessions = sessions;
    }

    public async ValueTask<IReadOnlyList<string>> RecentAsync(string workId, int limit, CancellationToken token)
    {
        if (workId.Length == 0)
        {
            return [];
        }

        IReadOnlyList<ConversationRow> rows = await _sessions.RowsAsync(workId, token);
        ConversationRow? latest = null;

        foreach (ConversationRow row in rows)
        {
            if (latest is null || row.SpokeAt > latest.SpokeAt)
            {
                latest = row;
            }
        }

        if (latest is null)
        {
            return [];
        }

        ConversationSnapshot snapshot = await _sessions.SnapshotAsync(workId, latest.Id, null, token);

        List<string> said = [];

        foreach (ConversationNote note in snapshot.Record.Notes)
        {
            if (string.Equals(note.Kind, ConversationNoteKinds.User, StringComparison.Ordinal)
                && note.Body is { Length: > 0 } body)
            {
                said.Add(body);
            }
        }

        int capped = limit <= 0 ? Ceiling : Math.Min(limit, Ceiling);

        return said.Count <= capped ? said : [.. said.Skip(said.Count - capped)];
    }
}
