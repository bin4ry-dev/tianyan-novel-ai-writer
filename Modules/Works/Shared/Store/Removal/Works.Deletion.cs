using System;
using System.Threading;
using System.Threading.Tasks;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkDeletion
{
    private readonly WorkLibrary _library;

    private readonly WorkActivation _activation;

    private readonly WorkScope _scope;

    private readonly IGenerationRunner _runner;

    public WorkDeletion(
        WorkLibrary library,
        WorkActivation activation,
        WorkScope scope,
        IGenerationRunner runner)
    {
        _library = library;
        _activation = activation;
        _scope = scope;
        _runner = runner;
    }

    public async Task<bool> RemoveAsync(string workId, CancellationToken token = default)
    {
        string? title = _scope.ActiveWorkId == workId ? _scope.ActiveTitle : null;

        if (!_scope.TryRetire(workId))
        {
            return false;
        }

        bool removed;

        try
        {
            removed = await _library.RemoveAsync(workId, token);
        }
        catch (Exception)
        {
            Restore(workId, title);

            throw;
        }

        if (!removed)
        {
            Restore(workId, title);

            return false;
        }

        try
        {
            await _runner.ClearAsync(workId, CancellationToken.None);
        }
        finally
        {
            _activation.Forget(workId);
        }

        return true;
    }

    private void Restore(string workId, string? title)
    {
        _scope.Reinstate(workId);

        if (title is not null && !_library.IsOrphaned(workId))
        {
            _scope.Activate(workId, title);
        }
    }
}
