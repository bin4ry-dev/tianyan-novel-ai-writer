using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkSessionStore : IAgentSessionStore
{
    private readonly WorkSessions _sessions;

    public WorkSessionStore(WorkSessions sessions)
    {
        _sessions = sessions;
    }

    public async ValueTask<JsonElement?> ReadAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        return await _sessions.ReadAsync(workId, sessionKey, scopeId, token);
    }

    public async ValueTask WriteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        JsonElement state,
        CancellationToken token)
    {
        await _sessions.WriteAsync(workId, sessionKey, scopeId, state, token);
    }

    public async ValueTask DeleteAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        await _sessions.DeleteAsync(workId, sessionKey, scopeId, token);
    }

    public async ValueTask<IReadOnlyList<GenerationMessage>> BrokeAsync(
        string workId,
        string sessionKey,
        string? scopeId,
        CancellationToken token)
    {
        await _sessions.SetAsideAsync(workId, sessionKey, scopeId, token);

        _sessions.Lost(sessionKey);

        ConversationSnapshot snapshot = await _sessions.SnapshotAsync(workId, sessionKey, scopeId, token);

        return snapshot.Format == ConversationFormat.Ahead
            ? []
            : ConversationOutbound.Replayable(snapshot.Record.Notes);
    }

    public async ValueTask DeleteAllAsync(string workId, CancellationToken token)
    {
        await _sessions.DeleteAllAsync(workId, token);
    }
}

public sealed class WorkCheckpointStore : IAgentCheckpointStore
{
    private readonly WorkLayout _layout;

    private readonly WorkStorage _storage;

    private readonly ILogger<WorkCheckpointStore> _logger;

    public WorkCheckpointStore(WorkLayout layout, WorkStorage storage, ILogger<WorkCheckpointStore> logger)
    {
        _layout = layout;
        _storage = storage;
        _logger = logger;
    }

    public string Directory(string workId)
    {
        string path = _layout.CheckpointDirectory(workId);
        bool created = _storage.TryWrite(workId, () => System.IO.Directory.CreateDirectory(path));

        if (!created)
        {
            throw new InvalidOperationException("作品已进入删除或还原状态，不能新建检查点");
        }

        return path;
    }

    public void Clear(string workId)
    {
        string path = _layout.CheckpointDirectory(workId);

        if (!System.IO.Directory.Exists(path))
        {
            return;
        }

        try
        {
            System.IO.Directory.Delete(path, true);
        }
        catch (IOException failure)
        {
            _logger.LogWarning(failure, "检查点目录没能清掉：{WorkId}", workId);
        }
    }
}
