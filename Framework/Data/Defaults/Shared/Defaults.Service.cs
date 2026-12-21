using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using TY.Framework.Common.Contracts;

namespace TY.Framework.Data.Defaults;

public sealed record DefaultsResult(int Reset, int Failed)
{
    public string Describe()
    {
        return Failed == 0
            ? DefaultsText.StatusReset(Reset)
            : DefaultsText.StatusResetWithFailures(Reset, Failed);
    }
}

public sealed class DefaultsService
{
    private readonly IReadOnlyList<DefaultsScope> _scopes;

    private readonly ILogger<DefaultsService> _logger;

    public DefaultsService(IEnumerable<DefaultsScope> scopes, ILogger<DefaultsService> logger)
    {
        _scopes = [.. scopes];
        _logger = logger;
    }

    public IReadOnlyList<DefaultsScope> Scopes => _scopes;

    public async Task<DefaultsResult> ResetAsync(IReadOnlySet<string> keys, CancellationToken token)
    {
        int reset = 0;
        int failed = 0;

        foreach (DefaultsScope scope in _scopes)
        {
            token.ThrowIfCancellationRequested();

            if (!keys.Contains(scope.Key))
            {
                continue;
            }

            if (await ResetAsync(scope))
            {
                reset++;
            }
            else
            {
                failed++;
            }
        }

        _logger.LogInformation("重置完成，成功 {Reset} 项，失败 {Failed} 项", reset, failed);

        return new DefaultsResult(reset, failed);
    }

    private async Task<bool> ResetAsync(DefaultsScope scope)
    {
        try
        {
            await scope.ResetAsync();

            _logger.LogInformation("已重置 {Scope} 的设置", scope.Key);

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.LogError(failure, "重置 {Scope} 的设置失败，其余项继续", scope.Key);

            return false;
        }
    }
}
