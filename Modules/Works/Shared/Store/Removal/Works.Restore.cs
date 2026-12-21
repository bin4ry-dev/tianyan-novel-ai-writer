using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Modules.Works;

public sealed class WorkRestoreGuard
{
    private readonly WorkScope _scope;

    private readonly WorkStorage _storage;

    private readonly IGenerationRunner _runner;

    private readonly ILogger<WorkRestoreGuard> _logger;

    private readonly object _gate = new();

    private IReadOnlyList<string> _retired = [];

    public WorkRestoreGuard(
        WorkScope scope,
        WorkStorage storage,
        IGenerationRunner runner,
        ILogger<WorkRestoreGuard> logger)
    {
        _scope = scope;
        _storage = storage;
        _runner = runner;
        _logger = logger;
    }

    public string? Refusal()
    {
        return _scope.HoldsAny() || _scope.RetiringAny() ? WorksText.StatusRestoreBusy : null;
    }

    public void Prepare()
    {
        IReadOnlyList<string> works = _storage.WorkIds();

        if (!_scope.TrySeal(works, () =>
        {
            foreach (string workId in works)
            {
                _storage.Retire(workId);
            }
        }))
        {
            throw new InvalidOperationException(WorksText.StatusRestoreBusy);
        }

        lock (_gate)
        {
            _retired = works;
        }
    }

    public void Settle()
    {
        IReadOnlyList<string> retired;

        lock (_gate)
        {
            retired = _retired;
            _retired = [];
        }

        IReadOnlyList<string> works =
        [.. retired.Concat(_storage.WorkIds()).Distinct(StringComparer.Ordinal)];

        try
        {
            foreach (string workId in works)
            {
                foreach (string directory in _storage.Layout.CachedDirectories(workId))
                {
                    try
                    {
                        Directory.Delete(directory, true);
                    }
                    catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
                    {
                        _logger.LogWarning(failure, "还原后作品缓存没能清掉：{WorkId} {Directory}", workId, directory);
                    }
                }
            }
        }
        finally
        {
            try
            {
                foreach (string workId in retired)
                {
                    _storage.Reinstate(workId);
                }

                _storage.Forget();
            }
            finally
            {
                try
                {
                    _runner.Forget();
                }
                finally
                {
                    _scope.Unseal();
                }
            }
        }
    }
}
